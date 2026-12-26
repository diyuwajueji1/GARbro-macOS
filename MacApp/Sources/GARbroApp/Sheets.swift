// GARbro-macOS - Native SwiftUI Sheets (Dynamic Encryption Parameters, Extract, Convert, Create Archive, Formats & Settings)
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import AppKit
import SwiftUI

// MARK: - Dynamic Format Parameters / Encryption Scheme Sheet

// Filtering is not a selection. Track the exact row as multiple labels may
// legitimately carry the same value.
private struct ParameterChoices {
    var filters: [String: String] = [:]
    var selected: [String: ParameterOption] = [:]

    private func query(_ key: String) -> String {
        (filters[key] ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
    }

    func shown(_ field: ParameterField) -> [ParameterOption] {
        let options = field.options ?? []
        let term = query(field.key)
        guard !term.isEmpty else { return options }
        return options.filter {
            $0.label.localizedCaseInsensitiveContains(term) || $0.value.localizedCaseInsensitiveContains(term)
                || ($0.label == "no encryption" && localized($0.label).localizedCaseInsensitiveContains(term))
        }
    }

    func needsSelection(_ fields: [ParameterField], values: [String: String]) -> Bool {
        fields.contains { field in
            guard field.isEnabled(in: values), !query(field.key).isEmpty else { return false }
            guard let choice = selected[field.key] else { return true }
            return !shown(field).contains(choice)
        }
    }
}

struct ParameterPromptSheet: View {
    let prompt: ActiveParameterPrompt
    let onSubmit: (Bool, [String: String]) -> Void

    @ViewState private var values: [String: String] = [:]
    @ViewState private var choices = ParameterChoices()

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
                        ParameterFieldEditor(field: field, values: $values, choices: $choices)
                            .disabled(!field.isEnabled(in: values))
                    }
                }
                .padding(.vertical, 4)
            }
            .frame(minHeight: 100, maxHeight: 360)

            Divider()

            HStack {
                if choices.needsSelection(prompt.form.fields, values: values) {
                    Text("Choose a result or clear the filter.").font(.callout)
                }
                Spacer()
                Button("Cancel", role: .cancel) {
                    onSubmit(false, [:])
                }
                .keyboardShortcut(.cancelAction)

                Button("Continue") {
                    guard !choices.needsSelection(prompt.form.fields, values: values) else { return }
                    onSubmit(true, prompt.form.submission(values))
                }
                .disabled(choices.needsSelection(prompt.form.fields, values: values))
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

private struct ParameterFieldEditor: View {
    let field: ParameterField
    @Binding var values: [String: String]
    @Binding var choices: ParameterChoices

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            switch field.kind {
            case "choice":
                let allOptions = field.options ?? []
                let shown = choices.shown(field)
                HStack {
                    Text(localized(field.label)).font(.subheadline.weight(.medium))
                    Spacer()
                    if allOptions.count > 12 {
                        Text("\(shown.count)/\(allOptions.count)").font(.caption2).foregroundStyle(.secondary)
                    }
                }
                if allOptions.count > 12 {
                    HStack {
                        TextField("Filter by title or scheme", text: Binding(
                            get: { choices.filters[field.key] ?? "" },
                            set: { choices.filters[field.key] = $0 }
                        ))
                            .textFieldStyle(.roundedBorder)
                            .onSubmit {
                                let current = choices.shown(field)
                                if current.count == 1 { select(current[0]) }
                            }
                        if choices.filters[field.key]?.isEmpty == false {
                            Button("Clear") { choices.filters[field.key] = nil }
                        }
                    }
                    List(shown, id: \.self, selection: selection(in: shown)) { option in
                        VStack(alignment: .leading, spacing: 1) {
                            Text(option.label == "no encryption" ? localized(option.label) : option.label)
                            if let detail = option.detail, !detail.isEmpty, detail != option.label {
                                Text(detail).font(.caption2).foregroundStyle(.secondary)
                            }
                        }.tag(option)
                    }
                    .listStyle(.bordered)
                    .frame(height: 170)
                    .overlay {
                        if shown.isEmpty { Text("No matching options").foregroundStyle(.secondary) }
                    }
                } else {
                    Picker(localized(field.label), selection: Binding(
                        get: { values[field.key] ?? field.defaultValue ?? "" },
                        set: { newValue in
                            if let option = allOptions.first(where: { $0.value == newValue }) { select(option) }
                        }
                    )) {
                        ForEach(allOptions) { opt in Text(localized(opt.label)).tag(opt.value) }
                    }
                    .labelsHidden()
                }

            case "boolean":
                Toggle(localized(field.label), isOn: Binding(
                    get: { (values[field.key] ?? field.defaultValue ?? "false").lowercased() == "true" },
                    set: { values[field.key] = $0 ? "true" : "false" }
                ))

            case "filePath":
                Text(localized(field.label)).font(.subheadline.weight(.medium))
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
                        panel.title = localized(field.label)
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
                Text(localized(field.label)).font(.subheadline.weight(.medium))
                SecureField(localized(field.label), text: Binding(
                    get: { values[field.key] ?? "" },
                    set: { values[field.key] = $0 }
                ))
                .textFieldStyle(.roundedBorder)

            default:
                Text(localized(field.label)).font(.subheadline.weight(.medium))
                TextField(localized(field.label), text: Binding(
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

    private func select(_ option: ParameterOption) {
        choices.selected[field.key] = option
        values[field.key] = option.value
        if let linked = field.linkedTargetKey, !linked.isEmpty { values[linked] = option.value }
    }

    private func selection(in shown: [ParameterOption]) -> Binding<ParameterOption?> {
        Binding(get: {
            if let option = choices.selected[field.key] {
                return shown.contains(option) ? option : nil
            }
            guard !choices.needsSelection([field], values: values) else { return nil }
            let value = values[field.key] ?? field.defaultValue ?? ""
            return shown.first { $0.value == value }
                ?? (value.isEmpty ? shown.first { $0.value == "no encryption" } : nil)
        }, set: { option in
            if let option, shown.contains(option) { select(option) }
        })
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
    @ViewState private var chosenTarget: String?
    private var target: String { chosenTarget ?? vm.suggestedConversion }
    @ViewState private var running = false
    @ViewState private var result: OperationResult?

    var body: some View {
        let isAudio = ["WAV", "OGG"].contains(target)
        let files = vm.selectedEntries.filter { $0.supportsConversion(audio: isAudio) }
        let images = vm.selectedEntries.contains { $0.supportsConversion(audio: false) }
        let audio = vm.selectedEntries.contains { $0.supportsConversion(audio: true) }
        VStack(alignment: .leading, spacing: 14) {
            Text("Convert Media").font(.title3.weight(.semibold))
            if files.count == 1 {
                Text(files[0].displayName).lineLimit(1).truncationMode(.middle)
            } else {
                Text("\(files.count) files selected")
            }
            VStack(alignment: .leading, spacing: 12) {
                Picker("Output format", selection: Binding(get: { target }, set: { chosenTarget = $0 })) {
                    if images {
                        ForEach(["PNG", "BMP", "TGA", "JPEG", "TIFF"], id: \.self) { Text($0).tag($0) }
                    }
                    if images && audio { Divider() }
                    if audio {
                        Text("WAV").tag("WAV")
                        Text("Ogg Vorbis").tag("OGG")
                    }
                }.fixedSize()
                DestinationField(path: $output)
                if files.count < vm.selectedEntries.count {
                    Text("Only matching media will be converted. Existing files are skipped.")
                        .foregroundStyle(.secondary)
                } else {
                    Text("Folders and existing files are skipped.").foregroundStyle(.secondary)
                }
            }.disabled(running || result != nil)
            OperationFooter(vm: vm, title: "Convert", running: running,
                            enabled: destination(output).hasPrefix("/") && !files.isEmpty,
                            result: $result, start: convert)
        }
        .padding(20).frame(width: 490).interactiveDismissDisabled(running)
        .onAppear {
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
    @ViewState private var choices = ParameterChoices()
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
            if choices.needsSelection(creationForm?.fields ?? [], values: optionValues) {
                Text("Choose a result or clear the filter in Format Options.").font(.callout)
            }
            OperationFooter(vm: vm, title: "Create Archive", running: running,
                            enabled: destination(outputArchivePath).hasPrefix("/") && !inputPaths.isEmpty
                                && creationForm?.formatTag == selectedFormatTag
                                && !choices.needsSelection(creationForm?.fields ?? [], values: optionValues),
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
            choices = ParameterChoices()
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
                        ParameterFieldEditor(field: field, values: $optionValues, choices: $choices)
                            .disabled(!field.isEnabled(in: optionValues))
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
        guard !running, result == nil, path.hasPrefix("/"), !inputPaths.isEmpty,
              let form = creationForm, form.formatTag == selectedFormatTag,
              !choices.needsSelection(form.fields, values: optionValues) else { return }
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
                                                       inputs: inputPaths, options: form.submission(optionValues)) {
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
    @ViewState private var edits: [String: String] = [:]
    @ViewState private var settingsError: String?
    @ViewState private var loading = true
    @ViewState private var saving = false

    private var invalidSetting: SettingInfo? {
        vm.engineSettings.first { setting in
            guard let value = edits[setting.name], let min = setting.min, let max = setting.max else { return false }
            guard let number = Int(value) else { return true }
            return !(min...max).contains(number)
        }
    }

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
                    Text("\(s.totalFormats) handlers · \(s.databaseLabel)")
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
                .frame(minHeight: 224, idealHeight: 324, maxHeight: 360)
            } else {
                List(vm.engineSettings) { setting in
                    let value = Binding<String>(
                        get: { edits[setting.name] ?? setting.value },
                        set: { newValue in
                            settingsError = nil
                            edits[setting.name] = newValue == setting.value ? nil : newValue
                        })
                    settingRow(setting, value: value)
                }
                .frame(minHeight: 240, idealHeight: 360, maxHeight: 396)
                .disabled(loading || saving)
                .overlay { if loading { ProgressView() } }
            }

            HStack {
                if let setting = invalidSetting, let min = setting.min, let max = setting.max {
                    Text(String(format: localized("Enter a whole number from %d to %d for %@."),
                                min, max, localized(setting.text ?? setting.name)))
                        .foregroundStyle(.red)
                } else if let settingsError {
                    Text(settingsError).foregroundStyle(.red).textSelection(.enabled)
                }
                Spacer()
                if saving { ProgressView().controlSize(.small) }
                if edits.isEmpty {
                    Button("Done") { dismiss() }.keyboardShortcut(.defaultAction)
                } else {
                    Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                    Button("Save") { saveChanges() }.keyboardShortcut(.defaultAction)
                        .disabled(invalidSetting != nil)
                }
            }.disabled(saving)
        }
        .padding(20)
        .frame(width: 720)
        .interactiveDismissDisabled(saving)
        .task {
            defer { loading = false }
            if vm.allFormats.isEmpty { await vm.refreshFormats() }
            do { try await vm.refreshSettings() }
            catch { settingsError = error.localizedDescription }
        }
    }

    private func settingRow(_ setting: SettingInfo, value: Binding<String>) -> some View {
        let label = localized(setting.text ?? setting.name)
        return HStack {
            VStack(alignment: .leading, spacing: 2) {
                Text(label)
                Text("\(setting.formatTag) · \(setting.name)").font(.caption2).foregroundStyle(.secondary)
            }
            Spacer()
            if setting.valueType == "Boolean" {
                Toggle(label, isOn: Binding(
                    get: { value.wrappedValue.lowercased() == "true" },
                    set: { value.wrappedValue = $0 ? "True" : "False" }
                )).labelsHidden()
            } else if setting.valueType == "Encoding" {
                Picker(label, selection: value) {
                    ForEach(Self.codePages, id: \.0) { code, title in Text(title).tag(code) }
                    if !Self.codePages.contains(where: { $0.0 == setting.value }) {
                        Text("CP\(setting.value)").tag(setting.value)
                    }
                }.labelsHidden().frame(width: 200)
            } else if let choices = setting.choices, !choices.isEmpty {
                Picker(label, selection: value) {
                    ForEach(choices, id: \.self) { choice in Text(choice).tag(choice) }
                }.labelsHidden().frame(width: 140)
            } else {
                if let min = setting.min, let max = setting.max {
                    Text("\(min)–\(max)").foregroundStyle(.secondary)
                }
                TextField(label, text: value).labelsHidden().textFieldStyle(.roundedBorder).frame(width: 85)
            }
        }
    }

    private static let codePages = [
        ("932", "Shift JIS (CP932)"), ("936", "GBK (CP936)"), ("950", "Big5 (CP950)"),
        ("949", "UHC (CP949)"), ("65001", "UTF-8"), ("437", "OEM (CP437)"),
        ("1251", "Windows-1251"), ("1252", "Windows-1252")
    ]

    private func saveChanges() {
        guard !saving, invalidSetting == nil else { return }
        saving = true
        settingsError = nil
        Task {
            defer { saving = false }
            for setting in vm.engineSettings {
                guard let value = edits[setting.name] else { continue }
                do {
                    try await vm.updateSetting(name: setting.name, value: value)
                    edits.removeValue(forKey: setting.name)
                } catch {
                    selectedTab = 1
                    settingsError = "\(setting.formatTag) · \(localized(setting.text ?? setting.name)) — \(error.localizedDescription)"
                    return
                }
            }
            vm.statusMessage = localized("Format settings saved.")
            dismiss()
        }
    }
}
