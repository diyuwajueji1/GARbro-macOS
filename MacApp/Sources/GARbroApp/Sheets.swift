// GARbro-macOS - Native SwiftUI Sheets (Dynamic Encryption Parameters, Extract, Convert, Create Archive, Formats & Settings)
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import AppKit
import SwiftUI

// MARK: - Dynamic Format Parameters / Encryption Scheme Sheet

struct ParameterPromptSheet: View {
    let prompt: ActiveParameterPrompt
    let onSubmit: (Bool, [String: String]) -> Void

    @ViewState private var values: [String: String] = [:]
    @ViewState private var searchFilters: [String: String] = [:]

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Image(systemName: "key.fill")
                    .font(.title2)
                    .foregroundStyle(.tint)
                VStack(alignment: .leading, spacing: 2) {
                    Text(prompt.form.title ?? "\(prompt.form.formatTag) Parameters")
                        .font(.headline)
                    if let notice = prompt.form.notice, !notice.isEmpty {
                        Text(notice.replacingOccurrences(of: "\r\n", with: " "))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
            }

            Divider()

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    ForEach(prompt.form.fields) { field in
                        ParameterFieldEditor(
                            field: field,
                            values: $values,
                            searchFilter: Binding(
                                get: { searchFilters[field.key] ?? "" },
                                set: { searchFilters[field.key] = $0 }
                            )
                        )
                    }
                }
                .padding(.vertical, 4)
            }
            .frame(minHeight: 100, maxHeight: 360)

            Divider()

            HStack {
                Spacer()
                Button("Cancel", role: .cancel) {
                    onSubmit(false, [:])
                }
                .keyboardShortcut(.cancelAction)

                Button("Continue") {
                    onSubmit(true, values)
                }
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
            }
        }
        .padding(20)
        .frame(width: 480)
        .onAppear {
            for f in prompt.form.fields {
                values[f.key] = f.defaultValue ?? ""
            }
        }
    }
}

struct ParameterFieldEditor: View {
    let field: ParameterField
    @Binding var values: [String: String]
    @Binding var searchFilter: String

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            switch field.kind {
            case "choice":
                let allOptions = field.options ?? []
                HStack {
                    Text(field.label).font(.subheadline.weight(.medium))
                    Spacer()
                    if allOptions.count > 12 {
                        Text("\(filteredOptions(allOptions).count)/\(allOptions.count)")
                            .font(.caption2)
                            .foregroundStyle(.secondary)
                    }
                }
                if allOptions.count > 12 {
                    TextField("Filter by title or scheme", text: $searchFilter)
                        .textFieldStyle(.roundedBorder)
                    let shown = filteredOptions(allOptions)
                    List(shown, id: \.self) { opt in
                        let isSelected = (values[field.key] ?? "") == opt.value
                        HStack {
                            VStack(alignment: .leading, spacing: 1) {
                                Text(opt.label)
                                    .font(.body)
                                if let detail = opt.detail, !detail.isEmpty, detail != opt.label {
                                    Text(detail)
                                        .font(.caption2)
                                        .foregroundStyle(.secondary)
                                }
                            }
                            Spacer()
                            if isSelected {
                                Image(systemName: "checkmark")
                                    .foregroundStyle(.tint)
                            }
                        }
                        .contentShape(Rectangle())
                        .onTapGesture {
                            values[field.key] = opt.value
                            if let linked = field.linkedTargetKey, !linked.isEmpty {
                                values[linked] = opt.value
                            }
                        }
                    }
                    .listStyle(.bordered)
                    .frame(height: 170)
                } else {
                    Picker(field.label, selection: Binding(
                        get: { values[field.key] ?? field.defaultValue ?? "" },
                        set: { newVal in
                            values[field.key] = newVal
                            if let linked = field.linkedTargetKey, !linked.isEmpty {
                                values[linked] = newVal
                            }
                        }
                    )) {
                        ForEach(allOptions) { opt in
                            Text(opt.label).tag(opt.value)
                        }
                    }
                    .labelsHidden()
                }

            case "boolean":
                Toggle(field.label, isOn: Binding(
                    get: { (values[field.key] ?? field.defaultValue ?? "false").lowercased() == "true" },
                    set: { values[field.key] = $0 ? "true" : "false" }
                ))

            case "filePath":
                Text(field.label).font(.subheadline.weight(.medium))
                HStack {
                    TextField("Select file…", text: Binding(
                        get: { values[field.key] ?? "" },
                        set: { values[field.key] = $0 }
                    ))
                    .textFieldStyle(.roundedBorder)
                    Button("Browse…") {
                        let panel = NSOpenPanel()
                        panel.canChooseFiles = true
                        panel.canChooseDirectories = false
                        panel.title = field.label
                        if panel.runModal() == .OK, let url = panel.url {
                            values[field.key] = url.path
                        }
                    }
                }

            case "info":
                Text(field.defaultValue ?? field.label)
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .padding(8)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(.quaternary, in: RoundedRectangle(cornerRadius: 6))

            case "password":
                SecureField(field.label, text: Binding(
                    get: { values[field.key] ?? "" },
                    set: { values[field.key] = $0 }
                ))

            default:
                Text(field.label).font(.subheadline.weight(.medium))
                TextField(field.label, text: Binding(
                    get: { values[field.key] ?? "" },
                    set: { values[field.key] = $0 }
                ))
                .textFieldStyle(.roundedBorder)
            }

            if let desc = field.description, !desc.isEmpty {
                Text(desc)
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
    }

    private func filteredOptions(_ options: [ParameterOption]) -> [ParameterOption] {
        let q = searchFilter.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if q.isEmpty { return options }
        return options.filter {
            $0.label.lowercased().contains(q) || $0.value.lowercased().contains(q)
        }
    }
}

// MARK: - File operations

private struct DestinationField: View {
    @Binding var path: String

    var body: some View {
        HStack {
            TextField("Destination", text: $path).textFieldStyle(.roundedBorder).help(path)
            Button("Choose…") {
                let panel = NSOpenPanel()
                panel.canChooseDirectories = true
                panel.canChooseFiles = false
                panel.canCreateDirectories = true
                panel.directoryURL = URL(fileURLWithPath: path).deletingLastPathComponent()
                if panel.runModal() == .OK, let url = panel.url { path = url.path }
            }
        }
    }
}

private struct OperationResult {
    let message: String
    let output: String?
    var errors: [String] = []
    var canceled = false
}

private struct OperationFooter: View {
    let vm: AppViewModel
    let title: LocalizedStringKey
    let running: Bool
    let enabled: Bool
    @Binding var result: OperationResult?
    let start: () -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Divider()
            if running {
                if let progress = vm.activeProgress {
                    HStack {
                        Text(progress.item.isEmpty ? progress.message : progress.item)
                            .lineLimit(1).truncationMode(.middle)
                        Spacer()
                        Text("\(progress.current) / \(progress.total)").monospacedDigit()
                    }
                    ProgressView(value: progress.fraction)
                } else {
                    ProgressView().controlSize(.small)
                }
            } else if let result {
                Label(result.message, systemImage: result.canceled ? "stop.circle" :
                        (result.errors.isEmpty ? "checkmark.circle" : "exclamationmark.triangle"))
                if !result.errors.isEmpty {
                    ScrollView {
                        Text(result.errors.joined(separator: "\n"))
                            .frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
                    }.frame(height: 60)
                }
            }
            HStack {
                if let result {
                    if let path = result.output {
                        Button("Show in Finder") {
                            let url = URL(fileURLWithPath: path)
                            if url.hasDirectoryPath { NSWorkspace.shared.open(url) }
                            else { NSWorkspace.shared.activateFileViewerSelecting([url]) }
                        }
                    }
                    Spacer()
                    Button("Back") { self.result = nil }
                    Button("Done") { dismiss() }.keyboardShortcut(.defaultAction)
                } else {
                    Spacer()
                    Button("Cancel") {
                        if running { vm.cancelActiveOperation() } else { dismiss() }
                    }.keyboardShortcut(.cancelAction)
                    if !running {
                        Button(title, action: start).disabled(!enabled).keyboardShortcut(.defaultAction)
                    }
                }
            }
        }.font(.body)
    }
}

private func destination(_ raw: String) -> String {
    (raw.trimmingCharacters(in: .whitespacesAndNewlines) as NSString).expandingTildeInPath
}

struct ExtractSheet: View {
    @Bindable var vm: AppViewModel
    @ViewState private var output = ""
    @ViewState private var scope: ExtractionScope = .selected
    @ViewState private var image = "original"
    @ViewState private var audio = "original"
    @ViewState private var preserve = true
    @ViewState private var overwrite = false
    @ViewState private var running = false
    @ViewState private var result: OperationResult?

    var body: some View {
        VStack(alignment: .leading, spacing: 15) {
            Text("Extract Files").font(.title3.weight(.semibold))
            Text(vm.listing?.currentPath ?? "").lineLimit(1).truncationMode(.middle)
                .foregroundStyle(.secondary).help(vm.listing?.currentPath ?? "")
            VStack(alignment: .leading, spacing: 14) {
                Picker("Extract", selection: $scope) {
                    if !vm.selectedEntries.isEmpty {
                        Text("Selected items (\(vm.selectedEntries.count)), including folder contents").tag(ExtractionScope.selected)
                    }
                    if vm.isFiltering {
                        Text("Filtered files (\(vm.visibleFileIDs.count)), excluding subfolders").tag(ExtractionScope.filtered)
                    }
                    Text("Entire current folder, including subfolders").tag(ExtractionScope.directory)
                }.pickerStyle(.radioGroup)
                DestinationField(path: $output)
                Toggle("Keep folder structure", isOn: $preserve)
                Toggle("Replace existing files", isOn: $overwrite)
                Divider()
                HStack {
                    formatPicker("Images", $image, ["PNG", "BMP", "TGA", "JPEG", "TIFF"])
                    Spacer()
                    formatPicker("Audio", $audio, ["WAV", "OGG"])
                }
            }.disabled(running || result != nil)
            OperationFooter(vm: vm, title: "Extract", running: running,
                            enabled: destination(output).hasPrefix("/") && validScope,
                            result: $result, start: extract)
        }
        .padding(20).frame(width: 550).interactiveDismissDisabled(running)
        .onAppear {
            scope = vm.defaultScope
            if let archive = vm.listing?.location.first {
                output = URL(fileURLWithPath: archive).deletingPathExtension().path + "_extracted"
            }
        }
    }

    private var validScope: Bool {
        switch scope {
        case .selected: return !vm.selectedEntries.isEmpty
        case .filtered: return !vm.visibleFileIDs.isEmpty
        case .directory: return vm.listing?.entries.isEmpty == false
        }
    }

    private func formatPicker(_ title: LocalizedStringKey, _ selection: Binding<String>,
                              _ formats: [String]) -> some View {
        Picker(title, selection: selection) {
            Text("Original Format").tag("original")
            ForEach(formats, id: \.self) { Text($0).tag($0) }
        }.fixedSize()
    }

    private func extract() {
        running = true
        Task {
            if let summary = await vm.runExtract(outputDirectory: destination(output), scope: scope,
                                                convertImage: image, convertAudio: audio,
                                                preserveStructure: preserve, overwrite: overwrite) {
                let message = String(format: localized("%d written, %d converted, %d skipped, %d failed"),
                                     summary.extracted, summary.converted, summary.skipped, summary.failed)
                result = OperationResult(message: (summary.canceled ? localized("Canceled. ") : "") + message,
                                         output: summary.extracted > 0 ? summary.outputDirectory : nil,
                                         errors: summary.errors, canceled: summary.canceled)
            } else {
                result = OperationResult(message: localized("Extraction stopped"), output: nil,
                                         errors: [vm.errorBanner].compactMap { $0 })
            }
            running = false
        }
    }
}

struct ConvertMediaSheet: View {
    @Bindable var vm: AppViewModel
    @ViewState private var output = ""
    @ViewState private var target = "PNG"
    @ViewState private var running = false
    @ViewState private var result: OperationResult?

    var body: some View {
        let files = vm.selectedEntries.filter { !$0.isDirectory }
        VStack(alignment: .leading, spacing: 14) {
            Text("Convert Media").font(.title3.weight(.semibold))
            if files.count == 1 {
                Text(files[0].displayName).lineLimit(1).truncationMode(.middle)
            } else {
                Text("\(files.count) files selected")
            }
            VStack(alignment: .leading, spacing: 12) {
                Picker("Output format", selection: $target) {
                    ForEach(["PNG", "BMP", "TGA", "JPEG", "TIFF"], id: \.self) { Text($0).tag($0) }
                    Divider()
                    Text("WAV").tag("WAV")
                    Text("Ogg Vorbis").tag("OGG")
                }.fixedSize()
                DestinationField(path: $output)
                Text("Folders and existing files are skipped.").foregroundStyle(.secondary)
            }.disabled(running || result != nil)
            OperationFooter(vm: vm, title: "Convert", running: running,
                            enabled: destination(output).hasPrefix("/") && !files.isEmpty,
                            result: $result, start: convert)
        }
        .padding(20).frame(width: 490).interactiveDismissDisabled(running)
        .onAppear {
            target = vm.suggestedConversion
            if let listing = vm.listing, !listing.isVirtual {
                output = URL(fileURLWithPath: listing.currentPath).appendingPathComponent("converted").path
            } else {
                output = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Desktop/GARbro_converted").path
            }
        }
    }

    private func convert() {
        running = true
        Task {
            let directory = destination(output)
            let summary = await vm.runConvertSelected(outputDirectory: directory, targetFormat: target)
            result = OperationResult(message: summary.message, output: summary.converted > 0 ? directory : nil,
                                     errors: [summary.firstError].compactMap { $0 }, canceled: summary.canceled)
            running = false
        }
    }
}

struct CreateArchiveSheet: View {
    @Bindable var vm: AppViewModel
    @ViewState private var selectedFormatTag = "XP3"
    @ViewState private var inputPaths: [String] = []
    @ViewState private var selection: Set<String> = []
    @ViewState private var outputArchivePath = ""
    @ViewState private var creationForm: ParameterFormDescriptor?
    @ViewState private var optionValues: [String: String] = [:]
    @ViewState private var searchFilters: [String: String] = [:]
    @ViewState private var running = false
    @ViewState private var result: OperationResult?
    @ViewState private var tab = 0
    @ViewState private var loadError: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Create Archive").font(.title3.weight(.semibold))
            VStack(alignment: .leading, spacing: 12) {
                Picker("Archive format", selection: $selectedFormatTag) {
                    ForEach(vm.writableArchiveFormats) { format in
                        Text("\(format.tag) — \(format.description)").tag(format.tag)
                    }
                }.onChange(of: selectedFormatTag) { _, tag in
                    creationForm = nil
                    updateOutputExtension(for: tag)
                }
                HStack {
                    TextField("Save as", text: $outputArchivePath).help(outputArchivePath)
                    Button("Save As…") { chooseOutputFile() }
                }
                Picker("Contents", selection: $tab) {
                    Text("Files (\(inputPaths.count))").tag(0)
                    Text("Format Options").tag(1)
                }.pickerStyle(.segmented).labelsHidden()
                Group {
                    if tab == 0 { inputs }
                    else { options }
                }.frame(height: 230)
            }.disabled(running || result != nil)
            if let error = loadError {
                Text(error).lineLimit(3).textSelection(.enabled)
            }
            OperationFooter(vm: vm, title: "Create Archive", running: running,
                            enabled: destination(outputArchivePath).hasPrefix("/") && !inputPaths.isEmpty
                                && creationForm?.formatTag == selectedFormatTag,
                            result: $result, start: create)
        }
        .padding(20).frame(width: 570).interactiveDismissDisabled(running)
        .onAppear {
            if let listing = vm.listing, !listing.isVirtual {
                inputPaths = vm.selectedEntries.map(\.name)
                outputArchivePath = URL(fileURLWithPath: listing.currentPath).appendingPathComponent("output.xp3").path
            }
            if !vm.writableArchiveFormats.contains(where: { $0.tag == selectedFormatTag }),
               let first = vm.writableArchiveFormats.first {
                selectedFormatTag = first.tag
            }
        }
        .task(id: selectedFormatTag) {
            let tag = selectedFormatTag
            loadError = nil
            let form = await vm.fetchCreationForm(formatTag: tag)
            guard !Task.isCancelled, tag == selectedFormatTag else { return }
            creationForm = form
            searchFilters.removeAll()
            optionValues.removeAll()
            for field in form?.fields ?? [] { optionValues[field.key] = field.defaultValue ?? "" }
            if form == nil { loadError = vm.errorBanner }
        }
    }

    private var inputs: some View {
        VStack(alignment: .leading, spacing: 8) {
            List(inputPaths, id: \.self, selection: $selection) { path in
                Text(path).lineLimit(1).truncationMode(.middle).help(path)
            }
            .listStyle(.bordered)
            .overlay {
                if inputPaths.isEmpty { Text("Add files or folders to the archive.").foregroundStyle(.secondary) }
            }
            .onDeleteCommand { remove() }
            HStack {
                Button("Add Files or Folders…") { addInputs() }
                Button("Remove") { remove() }.disabled(selection.isEmpty)
                Spacer()
                Button("Clear") { inputPaths.removeAll(); selection.removeAll() }.disabled(inputPaths.isEmpty)
            }
        }
    }

    private func remove() {
        inputPaths.removeAll { selection.contains($0) }
        selection.removeAll()
    }

    @ViewBuilder private var options: some View {
        if let form = creationForm, !form.fields.isEmpty {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    ForEach(form.fields) { field in
                        ParameterFieldEditor(field: field, values: $optionValues, searchFilter: Binding(
                            get: { searchFilters[field.key] ?? "" },
                            set: { searchFilters[field.key] = $0 }
                        ))
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).padding(6)
            }
        } else if creationForm == nil && loadError == nil {
            ProgressView().controlSize(.small).frame(maxWidth: .infinity)
        } else {
            Text("No options for this format.").foregroundStyle(.secondary).frame(maxWidth: .infinity)
        }
    }

    private func create() {
        let path = destination(outputArchivePath)
        if FileManager.default.fileExists(atPath: path) {
            let alert = NSAlert()
            alert.messageText = localized("Replace the existing archive?")
            alert.informativeText = path
            alert.addButton(withTitle: localized("Cancel"))
            alert.addButton(withTitle: localized("Replace")).hasDestructiveAction = true
            guard alert.runModal() == .alertSecondButtonReturn else { return }
        }
        running = true
        Task {
            if let summary = await vm.runCreateArchive(outputPath: path, formatTag: selectedFormatTag,
                                                       inputs: inputPaths, options: optionValues) {
                result = OperationResult(message: summary.count == 1 ? localized("Created archive with 1 file") :
                                         String(format: localized("Created archive with %d files"), summary.count),
                                         output: summary.outputPath)
            } else {
                result = OperationResult(message: localized("Archive creation stopped"), output: nil,
                                         errors: [vm.errorBanner].compactMap { $0 })
            }
            running = false
        }
    }

    private func updateOutputExtension(for tag: String) {
        guard !outputArchivePath.isEmpty,
              let fmt = vm.writableArchiveFormats.first(where: { $0.tag == tag }),
              let ext = fmt.extensions.first, !ext.isEmpty else { return }
        let url = URL(fileURLWithPath: outputArchivePath)
        outputArchivePath = url.deletingPathExtension().appendingPathExtension(ext).path
    }

    private func addInputs() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = true
        panel.title = localized("Select Files or Folder to Pack")
        if panel.runModal() == .OK {
            for u in panel.urls where !inputPaths.contains(u.path) {
                inputPaths.append(u.path)
            }
        }
    }

    private func chooseOutputFile() {
        let panel = NSSavePanel()
        panel.title = localized("Save Archive As")
        let ext = vm.writableArchiveFormats.first(where: { $0.tag == selectedFormatTag })?.extensions.first ?? "arc"
        panel.nameFieldStringValue = outputArchivePath.isEmpty ? "archive.\(ext)" : (outputArchivePath as NSString).lastPathComponent
        if !outputArchivePath.isEmpty {
            panel.directoryURL = URL(fileURLWithPath: outputArchivePath).deletingLastPathComponent()
        }
        if panel.runModal() == .OK, let url = panel.url {
            outputArchivePath = url.path
        }
    }
}

// MARK: - Format Catalog & Engine Settings Sheet

struct FormatCatalogSheet: View {
    @Bindable var vm: AppViewModel
    @Environment(\.dismiss) private var dismiss

    @ViewState private var selectedTab = 0
    @ViewState private var search = ""
    @ViewState private var typeFilter = "all"

    var filteredFormats: [FormatInfo] {
        let q = search.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return vm.allFormats.filter { f in
            if typeFilter != "all" && f.type != typeFilter { return false }
            if q.isEmpty { return true }
            return f.tag.lowercased().contains(q)
                || f.description.lowercased().contains(q)
                || f.extensionsText.lowercased().contains(q)
        }
    }

    var body: some View {
        VStack(spacing: 12) {
            HStack {
                Text("Formats & Engine Settings").font(.title3.weight(.semibold))
                Spacer()
                if let s = vm.engineStatus {
                    Text("\(s.totalFormats) handlers · Formats.dat v\(s.schemeVersion)")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }

            Picker("", selection: $selectedTab) {
                Text("Supported Formats (\(vm.allFormats.count))").tag(0)
                Text("Format Settings (\(vm.engineSettings.count))").tag(1)
            }
            .pickerStyle(.segmented)
            .labelsHidden()

            if selectedTab == 0 {
                HStack {
                    TextField("Search tag, description, or extension…", text: $search)
                        .textFieldStyle(.roundedBorder)
                    Picker("Type", selection: $typeFilter) {
                        Text("All").tag("all")
                        Text("Archive").tag("archive")
                        Text("Image").tag("image")
                        Text("Audio").tag("audio")
                        Text("Script").tag("script")
                    }
                    .labelsHidden()
                    .frame(width: 110)
                }

                Table(filteredFormats) {
                    TableColumn("Tag", value: \.tag).width(min: 90, max: 140)
                    TableColumn("Type") { Text(localized($0.type.capitalized)) }.width(65)
                    TableColumn("Mode") { Text(localized($0.canWrite ? "R/W" : "Read")) }.width(48)
                    TableColumn("Extensions", value: \.extensionsText).width(min: 70, max: 140)
                    TableColumn("Description", value: \.description)
                }
                .frame(height: 360)
            } else {
                List {
                    ForEach(vm.engineSettings) { setting in
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(setting.text ?? setting.name).font(.body)
                                Text("\(setting.formatTag) · \(setting.name)")
                                    .font(.caption2)
                                    .foregroundStyle(.secondary)
                            }
                            Spacer()
                            if setting.valueType == "Boolean" {
                                Toggle("", isOn: Binding(
                                    get: { setting.value.lowercased() == "true" },
                                    set: { val in Task { await vm.updateSetting(name: setting.name, value: val ? "True" : "False") } }
                                ))
                                .labelsHidden()
                            } else if let choices = setting.choices, !choices.isEmpty {
                                Picker("", selection: Binding(
                                    get: { setting.value },
                                    set: { val in Task { await vm.updateSetting(name: setting.name, value: val) } }
                                )) {
                                    ForEach(choices, id: \.self) { c in Text(c).tag(c) }
                                }
                                .labelsHidden()
                                .frame(width: 140)
                            } else {
                                TextField("", text: Binding(
                                    get: { setting.value },
                                    set: { val in Task { await vm.updateSetting(name: setting.name, value: val) } }
                                ))
                                .textFieldStyle(.roundedBorder)
                                .frame(width: 120)
                            }
                        }
                    }
                }
                .frame(height: 396)
            }

            HStack {
                Spacer()
                Button("Done") { dismiss() }.keyboardShortcut(.defaultAction)
            }
        }
        .padding(20)
        .frame(width: 720)
        .onAppear {
            Task {
                if vm.allFormats.isEmpty { await vm.refreshFormats() }
                await vm.refreshSettings()
            }
        }
    }
}
