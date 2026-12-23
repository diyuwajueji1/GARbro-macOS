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
            .frame(maxHeight: 380)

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
                    TextField("Filter game / scheme…", text: $searchFilter)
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

// MARK: - Extract Archive / Entries Sheet

struct ExtractSheet: View {
    @Bindable var vm: AppViewModel
    @Environment(\.dismiss) private var dismiss

    @ViewState private var outputDir: String = ""
    @ViewState private var onlySelected: Bool = false
    @ViewState private var convertImage: String = "original"
    @ViewState private var convertAudio: String = "original"
    @ViewState private var preserveStructure: Bool = true
    @ViewState private var overwrite: Bool = false
    @ViewState private var isRunning: Bool = false
    @ViewState private var resultSummary: ExtractSummary?

    private let imageTargets = ["original", "PNG", "BMP", "TGA", "JPEG", "TIFF"]
    private let audioTargets = ["original", "WAV", "OGG"]

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Extract Files").font(.title3.weight(.semibold))

            Form {
                HStack {
                    TextField("Destination Folder", text: $outputDir)
                    Button("Choose…") { chooseFolder() }
                }

                if !vm.selectedEntryIDs.isEmpty {
                    Toggle("Extract only selected (\(vm.selectedEntryIDs.count) items)", isOn: $onlySelected)
                }

                Picker("Image Conversion", selection: $convertImage) {
                    ForEach(imageTargets, id: \.self) { fmt in
                        Text(fmt == "original" ? "Keep Original Format" : "Convert to \(fmt)").tag(fmt)
                    }
                }

                Picker("Audio Conversion", selection: $convertAudio) {
                    ForEach(audioTargets, id: \.self) { fmt in
                        Text(fmt == "original" ? "Keep Original Format" : "Convert to \(fmt)").tag(fmt)
                    }
                }

                Toggle("Preserve folder hierarchy", isOn: $preserveStructure)
                Toggle("Overwrite existing files", isOn: $overwrite)
            }
            .formStyle(.grouped)

            if let summary = resultSummary {
                HStack(spacing: 8) {
                    Image(systemName: summary.canceled ? "stop.circle" :
                          (summary.failed == 0 ? "checkmark.circle.fill" : "exclamationmark.triangle.fill"))
                        .foregroundStyle(summary.failed == 0 && !summary.canceled ? .green : .orange)
                    Text((summary.canceled ? "Canceled. " : "") +
                         "\(summary.extracted) written (\(summary.converted) converted), \(summary.skipped) skipped, \(summary.failed) failed.")
                        .font(.callout)
                    Spacer()
                    Button("Reveal in Finder") {
                        NSWorkspace.shared.open(URL(fileURLWithPath: summary.outputDirectory))
                    }
                }
                .padding(.horizontal, 4)
                if let error = summary.errors.first { Text(error).font(.callout).foregroundStyle(.red) }
            } else if let error = vm.errorBanner, !isRunning {
                Text(error).font(.callout).foregroundStyle(.red)
            }

            HStack {
                Spacer()
                Button(isRunning ? "Cancel" : "Close") {
                    if isRunning { vm.cancelActiveOperation() } else { dismiss() }
                }.keyboardShortcut(.cancelAction)

                Button(isRunning ? "Extracting…" : "Extract") {
                    isRunning = true
                    resultSummary = nil
                    Task {
                        let summary = await vm.runExtract(
                            outputDirectory: outputDir,
                            onlySelected: onlySelected,
                            convertImage: convertImage,
                            convertAudio: convertAudio,
                            preserveStructure: preserveStructure,
                            overwrite: overwrite
                        )
                        resultSummary = summary
                        isRunning = false
                    }
                }
                .disabled(outputDir.isEmpty || isRunning)
                .buttonStyle(.borderedProminent)
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(20)
        .frame(width: 500)
        .interactiveDismissDisabled(isRunning)
        .onAppear {
            onlySelected = !vm.selectedEntryIDs.isEmpty
            if let firstVirtual = vm.listing?.breadcrumbs.first(where: { $0.isVirtual }) {
                let url = URL(fileURLWithPath: firstVirtual.path)
                outputDir = url.deletingLastPathComponent()
                    .appendingPathComponent(url.deletingPathExtension().lastPathComponent + "_extracted").path
            } else if let cur = vm.listing?.currentPath {
                outputDir = URL(fileURLWithPath: cur).appendingPathComponent("extracted").path
            }
        }
    }

    private func chooseFolder() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.canCreateDirectories = true
        panel.title = "Choose Extraction Folder"
        if panel.runModal() == .OK, let url = panel.url {
            outputDir = url.path
        }
    }
}

// MARK: - Convert Media Sheet

struct ConvertMediaSheet: View {
    @Bindable var vm: AppViewModel
    @Environment(\.dismiss) private var dismiss

    @ViewState private var outputDir: String = ""
    @ViewState private var targetFormat: String = "PNG"
    @ViewState private var isRunning = false
    @ViewState private var statusText: String?

    private let formats = ["PNG", "BMP", "TGA", "JPEG", "TIFF", "WAV", "OGG"]

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Convert Selected Media (\(vm.selectedEntries.filter { !$0.isDirectory }.count) file(s))")
                .font(.title3.weight(.semibold))

            Form {
                Picker("Target Format", selection: $targetFormat) {
                    ForEach(formats, id: \.self) { fmt in
                        Text(fmt).tag(fmt)
                    }
                }
                HStack {
                    TextField("Output Folder", text: $outputDir)
                    Button("Choose…") {
                        let panel = NSOpenPanel()
                        panel.canChooseFiles = false
                        panel.canChooseDirectories = true
                        panel.canCreateDirectories = true
                        if panel.runModal() == .OK, let url = panel.url {
                            outputDir = url.path
                        }
                    }
                }
            }
            .formStyle(.grouped)

            if let statusText {
                Text(statusText).font(.callout).foregroundStyle(.secondary)
            }

            HStack {
                Spacer()
                Button(isRunning ? "Cancel" : "Close") {
                    if isRunning { vm.cancelActiveOperation() } else { dismiss() }
                }.keyboardShortcut(.cancelAction)
                Button(isRunning ? "Converting…" : "Convert") {
                    isRunning = true
                    Task {
                        statusText = nil
                        let result = await vm.runConvertSelected(outputDirectory: outputDir, targetFormat: targetFormat)
                        statusText = result.message + (result.firstError.map { "\n" + $0 } ?? "")
                        isRunning = false
                    }
                }
                .disabled(outputDir.isEmpty || isRunning || vm.selectedEntries.filter { !$0.isDirectory }.isEmpty)
                .buttonStyle(.borderedProminent)
            }
        }
        .padding(20)
        .frame(width: 460)
        .interactiveDismissDisabled(isRunning)
        .onAppear {
            if let cur = vm.listing?.currentPath, !(vm.listing?.isVirtual ?? false) {
                outputDir = URL(fileURLWithPath: cur).appendingPathComponent("converted").path
            } else {
                outputDir = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Desktop/GARbro_converted").path
            }
        }
    }
}

// MARK: - Create / Repack Archive Sheet

struct CreateArchiveSheet: View {
    @Bindable var vm: AppViewModel
    @Environment(\.dismiss) private var dismiss

    @ViewState private var selectedFormatTag: String = "XP3"
    @ViewState private var inputPaths: [String] = []
    @ViewState private var outputArchivePath: String = ""
    @ViewState private var creationForm: ParameterFormDescriptor?
    @ViewState private var optionValues: [String: String] = [:]
    @ViewState private var searchFilters: [String: String] = [:]
    @ViewState private var isCreating = false
    @ViewState private var statusText: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Create / Repack Archive").font(.title3.weight(.semibold))

            Form {
                Picker("Archive Format", selection: $selectedFormatTag) {
                    ForEach(vm.writableArchiveFormats) { fmt in
                        Text("\(fmt.tag) — \(fmt.description)").tag(fmt.tag)
                    }
                }
                .onChange(of: selectedFormatTag) { _, newTag in
                    Task { await loadForm(for: newTag) }
                    updateOutputExtension(for: newTag)
                }

                HStack {
                    TextField("Output Archive File", text: $outputArchivePath)
                    Button("Save As…") { chooseOutputFile() }
                }

                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        Text("Input Files / Folders (\(inputPaths.count))")
                        Spacer()
                        Button("Add Files or Folder…") { addInputs() }
                        if !inputPaths.isEmpty {
                            Button("Clear") { inputPaths.removeAll() }
                        }
                    }
                    if !inputPaths.isEmpty {
                        List(inputPaths, id: \.self) { p in
                            Text(p).font(.caption).lineLimit(1).truncationMode(.middle)
                        }
                        .frame(height: 80)
                    }
                }
            }
            .formStyle(.grouped)

            if let form = creationForm, !form.fields.isEmpty {
                GroupBox("Format Options (\(form.formatTag))") {
                    ScrollView {
                        VStack(alignment: .leading, spacing: 10) {
                            ForEach(form.fields) { field in
                                ParameterFieldEditor(
                                    field: field,
                                    values: $optionValues,
                                    searchFilter: Binding(
                                        get: { searchFilters[field.key] ?? "" },
                                        set: { searchFilters[field.key] = $0 }
                                    )
                                )
                            }
                        }
                        .padding(6)
                    }
                    .frame(minHeight: 220, maxHeight: 320)
                }
            }

            if let statusText {
                Text(statusText).font(.callout).foregroundStyle(.secondary)
            }

            HStack {
                Spacer()
                Button(isCreating ? "Cancel" : "Close") {
                    if isCreating { vm.cancelActiveOperation() } else { dismiss() }
                }.keyboardShortcut(.cancelAction)
                Button(isCreating ? "Creating…" : "Create Archive") {
                    if FileManager.default.fileExists(atPath: outputArchivePath) {
                        let alert = NSAlert()
                        alert.messageText = "Replace the existing archive?"
                        alert.informativeText = outputArchivePath
                        alert.addButton(withTitle: "Cancel")
                        alert.addButton(withTitle: "Replace").hasDestructiveAction = true
                        guard alert.runModal() == .alertSecondButtonReturn else { return }
                    }
                    isCreating = true
                    statusText = nil
                    Task {
                        if let res = await vm.runCreateArchive(
                            outputPath: outputArchivePath,
                            formatTag: selectedFormatTag,
                            inputs: inputPaths,
                            options: optionValues
                        ) {
                            statusText = "Created \(URL(fileURLWithPath: res.outputPath).lastPathComponent) with \(res.count) file(s)."
                        } else {
                            statusText = vm.errorBanner ?? "Archive creation did not finish."
                        }
                        isCreating = false
                    }
                }
                .disabled(outputArchivePath.isEmpty || inputPaths.isEmpty || isCreating)
                .buttonStyle(.borderedProminent)
            }
        }
        .padding(20)
        .frame(width: 560)
        .interactiveDismissDisabled(isCreating)
        .onAppear {
            if vm.listing?.isVirtual == false {
                let selected = vm.selectedEntries.map(\.name)
                if !selected.isEmpty {
                    inputPaths = selected
                }
                if let cur = vm.listing?.currentPath {
                    outputArchivePath = URL(fileURLWithPath: cur).appendingPathComponent("output.xp3").path
                }
            }
            if !vm.writableArchiveFormats.contains(where: { $0.tag == selectedFormatTag }),
               let first = vm.writableArchiveFormats.first {
                selectedFormatTag = first.tag
            }
            Task { await loadForm(for: selectedFormatTag) }
        }
    }

    private func loadForm(for tag: String) async {
        creationForm = await vm.fetchCreationForm(formatTag: tag)
        optionValues.removeAll()
        for f in creationForm?.fields ?? [] {
            optionValues[f.key] = f.defaultValue ?? ""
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
        panel.title = "Select Files or Folder to Pack"
        if panel.runModal() == .OK {
            for u in panel.urls where !inputPaths.contains(u.path) {
                inputPaths.append(u.path)
            }
        }
    }

    private func chooseOutputFile() {
        let panel = NSSavePanel()
        panel.title = "Save Archive As"
        let ext = vm.writableArchiveFormats.first(where: { $0.tag == selectedFormatTag })?.extensions.first ?? "arc"
        panel.nameFieldStringValue = "archive.\(ext)"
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
                    TableColumn("Type") { Text($0.type.capitalized) }.width(65)
                    TableColumn("Mode") { Text($0.canWrite ? "R/W" : "Read") }.width(48)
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
