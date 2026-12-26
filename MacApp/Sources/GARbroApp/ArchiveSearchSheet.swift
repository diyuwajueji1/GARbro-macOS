// SPDX-License-Identifier: GPL-2.0-only
import AppKit
import SwiftUI

struct ArchiveSearchSheet: View {
    @Bindable var vm: AppViewModel
    @ViewState private var folder = ""
    @ViewState private var query = ""
    @ViewState private var mode = "literal"
    @ViewState private var kind = ""
    @ViewState private var selection: String?
    @ViewState private var result: ArchiveSearchResult?
    @ViewState private var error: String?
    @ViewState private var process: Process?
    @FocusState private var focused: Bool

    private var selected: ArchiveSearchHit? {
        result?.matches.first { $0.id == selection }
    }
    private var canSearch: Bool {
        !folder.isEmpty && (!query.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || !kind.isEmpty)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Search Archives").font(.headline)
            HStack {
                Label { Text(folder).lineLimit(1).truncationMode(.middle).help(folder) }
                    icon: { Image(systemName: "folder") }
                Spacer()
                Button("Choose…") { chooseFolder() }
            }.disabled(process != nil)
            HStack {
                TextField("File name or path in archive", text: $query)
                    .textFieldStyle(.roundedBorder).focused($focused)
                    .onSubmit { if canSearch { start() } }
                Picker("Match", selection: $mode) {
                    Text("Contains").tag("literal")
                    Text("Wildcard").tag("glob")
                    Text("Regular Expression").tag("regex")
                }.labelsHidden().fixedSize()
                Picker("File Type", selection: $kind) {
                    Text("All").tag("")
                    Text("Images").tag("image")
                    Text("Audio").tag("audio")
                    Text("Scripts").tag("script")
                    Text("Archives").tag("archive")
                }.labelsHidden().fixedSize()
                Button("Search") { start() }.disabled(!canSearch)
            }.disabled(process != nil)

            Table(result?.matches ?? [], selection: $selection) {
                TableColumn("Path") { hit in
                    Text(hit.name).lineLimit(1).truncationMode(.middle).help(hit.name)
                }.width(min: 190, ideal: 280)
                TableColumn("Archive") { hit in
                    Text(hit.archive).lineLimit(1).truncationMode(.middle).help(hit.archive)
                }.width(min: 140, ideal: 220)
                TableColumn("Format", value: \.format).width(72)
                TableColumn("Size") { hit in
                    Text(ByteCountFormatter.string(fromByteCount: Int64(hit.size), countStyle: .file))
                        .monospacedDigit().frame(maxWidth: .infinity, alignment: .trailing)
                }.width(86)
            }
            .onKeyPress(.return) {
                guard let selected else { return .ignored }
                reveal(selected)
                return .handled
            }
            .contextMenu(forSelectionType: String.self) { ids in
                if let hit = result?.matches.first(where: { ids.contains($0.id) }) {
                    Button("Show in Archive") { reveal(hit) }
                }
            } primaryAction: { ids in
                if let hit = result?.matches.first(where: { ids.contains($0.id) }) { reveal(hit) }
            }
            .overlay {
                if process != nil { ProgressView("Searching archives…").controlSize(.small) }
                else if let error { Text(error).foregroundStyle(.red).textSelection(.enabled).padding() }
                else if result?.matches.isEmpty == true { Text("No matches").foregroundStyle(.secondary) }
                else if result == nil { Text("Search by name or choose a file type.").foregroundStyle(.secondary) }
            }

            HStack {
                if let result {
                    VStack(alignment: .leading, spacing: 2) {
                        Text("\(result.matches.count) matches · \(result.opened) archives · \(result.skipped) skipped")
                            .help(result.skippedExamples.joined(separator: "\n"))
                        if result.truncated { Text("Result limit reached. Narrow your search.") }
                    }.font(.callout).foregroundStyle(.secondary)
                }
                Spacer()
                if process != nil {
                    Button("Stop") { stop() }.keyboardShortcut(.cancelAction)
                } else {
                    Button("Cancel") { vm.showingArchiveSearch = false }.keyboardShortcut(.cancelAction)
                    Button("Show in Archive") { if let selected { reveal(selected) } }
                        .disabled(selected == nil)
                }
            }
        }
        .padding(20)
        .frame(minWidth: 720, idealWidth: 800, minHeight: 420, idealHeight: 510)
        .onAppear {
            if let listing = vm.listing, let path = listing.location.first {
                folder = listing.isVirtual ? (path as NSString).deletingLastPathComponent : path
            }
            focused = true
        }
        .onChange(of: mode) { clear() }
        .onChange(of: kind) { clear() }
        .onChange(of: query) { clear() }
        .onDisappear { stop() }
    }

    private func clear() {
        result = nil
        selection = nil
        error = nil
    }

    private func chooseFolder() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.directoryURL = URL(fileURLWithPath: folder)
        if panel.runModal() == .OK, let url = panel.url {
            folder = url.path
            clear()
        }
    }

    private func reveal(_ hit: ArchiveSearchHit) {
        let archive = URL(fileURLWithPath: folder).appendingPathComponent(hit.archive)
        vm.showingArchiveSearch = false
        Task { await vm.revealSearchHit(hit, in: archive.path) }
    }

    private func stop() {
        if let process, process.isRunning {
            process.interrupt()
            // A synchronous format reader can stay inside plug-in code after cancellation.
            Task { @MainActor in
                try? await Task.sleep(for: .seconds(2))
                if process.isRunning { process.terminate() }
            }
        }
        process = nil
    }

    private func start() {
        guard process == nil, canSearch else { return }
        clear()
        do {
            let (exe, prefix) = try vm.client.locateEngineExecutable()
            let job = Process()
            job.executableURL = exe
            var args = prefix + ["search", folder, "--mode", mode, "--json"]
            if !query.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { args.append("--query=" + query) }
            if !kind.isEmpty { args += ["--type", kind] }
            job.arguments = args
            let stdout = Pipe(), stderr = Pipe()
            job.standardOutput = stdout
            job.standardError = stderr
            job.standardInput = FileHandle.nullDevice
            try job.run()
            process = job
            // Drain both streams off the main thread before waiting for termination.
            let diagnostics = Task.detached { stderr.fileHandleForReading.readDataToEndOfFile() }
            let response = Task.detached {
                let data = stdout.fileHandleForReading.readDataToEndOfFile()
                job.waitUntilExit()
                if job.terminationStatus != 0 {
                    let message = String(decoding: await diagnostics.value, as: UTF8.self)
                    throw EngineError.rpcFailed(code: "search", message: message)
                }
                return try JSONDecoder().decode(ArchiveSearchResult.self, from: data)
            }
            Task { @MainActor in
                let outcome = await response.result
                guard process === job else { return }
                process = nil
                do { result = try outcome.get() }
                catch { self.error = error.localizedDescription }
            }
        } catch { self.error = error.localizedDescription }
    }
}
