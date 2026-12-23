// GARbro-macOS - Main application state, navigation, preview, audio playback & operations
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import AppKit
import AVFoundation
import Foundation
import Observation
import SwiftUI

@MainActor
@Observable
final class AppViewModel: NSObject, AVAudioPlayerDelegate {
    let client = EngineClient()

    // Engine & status
    var engineStatus: EngineStatus?
    var isEngineReady = false
    var statusMessage = localized("Starting GARbro…")
    var errorBanner: String?

    // Browser state
    var listing: DirectoryListing?
    var selectedEntryIDs: Set<String> = []
    var searchText = "" { didSet { if oldValue != searchText { rebuildRows() } } }
    var typeFilter: EntryTypeFilter = .all { didSet { if oldValue != typeFilter { rebuildRows() } } }
    var sortOrder: [KeyPathComparator<EntryItem>] = [
        KeyPathComparator(\.displayName, order: .forward)
    ] { didSet { if oldValue != sortOrder { rebuildRows() } } }
    private(set) var filteredEntries: [EntryItem] = []
    private(set) var tableRows: [EntryItem] = []
    private(set) var visibleFileIDs: [String] = []
    var recentPaths: [String] = []
    private var backHistory: [[String]] = []
    private var forwardHistory: [[String]] = []
    private(set) var navigating = false
    var showingMaskSheet = false
    var editLocation = false
    var focusFilter = false
    private var createdArchive: URL?
    var hasSheet: Bool {
        showingMaskSheet || showingExtractSheet || showingConvertSheet ||
        showingCreateArchiveSheet || showingFormatsSheet || activeParameterPrompt != nil
    }
    var canBrowse: Bool { isEngineReady && !navigating && activeOpId == nil && !hasSheet }
    var canGoUp: Bool { listing.map { $0.isVirtual || $0.currentPath != "/" } ?? false }
    var isFiltering: Bool {
        !searchText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || typeFilter != .all
    }
    var canExtract: Bool {
        guard canBrowse, selectedEntryIDs != [EntryItem.parent.id] else { return false }
        if listing?.isVirtual != true {
            return primarySelectedEntry?.canOpenAsArchive == true
        }
        return !selectedEntries.isEmpty || !(isFiltering ? visibleFileIDs.isEmpty : filteredEntries.isEmpty)
    }

    var defaultScope: ExtractionScope {
        if !selectedEntries.isEmpty { return .selected }
        return isFiltering ? .filtered : .directory
    }
    var canConvert: Bool { canBrowse && selectedEntries.contains { !$0.isDirectory } }
    var canCreate: Bool { canBrowse && !writableArchiveFormats.isEmpty }
    var suggestedConversion: String {
        let files = selectedEntries.filter { !$0.isDirectory }
        return !files.isEmpty && files.allSatisfy { $0.type == "audio" } ? "WAV" : "PNG"
    }
    private enum HistoryChange { case visit, back, forward, none }

    // Preview state
    var showInspector = true
    var currentPreview: PreviewResult?
    var previewImage: NSImage?
    var isPreviewLoading = false
    var selectedEncoding: TextEncodingOption = .auto
    var showHexView = false
    private var activePreviewOpId: String?

    // Native AVFoundation Audio Player state
    private var audioPlayer: AVAudioPlayer?
    private var audioTimer: Timer?
    var isPlayingAudio = false
    var audioCurrentTime: TimeInterval = 0
    var audioDuration: TimeInterval = 0
    var audioVolume: Float = 0.85 {
        didSet { audioPlayer?.volume = audioVolume }
    }

    // Active progress & sheets
    var activeProgress: ProgressUpdate?
    var activeOpId: String?
    var activeParameterPrompt: ActiveParameterPrompt?
    var showingExtractSheet = false
    var showingConvertSheet = false
    var showingCreateArchiveSheet = false
    var showingFormatsSheet = false

    // Cached format catalog & settings
    var allFormats: [FormatInfo] = []
    var writableArchiveFormats: [FormatInfo] = []
    var engineSettings: [SettingInfo] = []

    // Pending URL opened from Finder / Dock before engine finished starting
    private var pendingOpenURL: URL?

    private static let recentKey = "GARbroMacRecentPaths"

    override init() {
        super.init()
        recentPaths = UserDefaults.standard.stringArray(forKey: Self.recentKey) ?? []
        setupClientCallbacks()
    }

    private func setupClientCallbacks() {
        client.onProgress = { [weak self] update in
            Task { @MainActor in
                guard self?.activeOpId == update.opId else { return }
                self?.activeProgress = update
                self?.statusMessage = "\(update.message) (\(update.current)/\(update.total))"
            }
        }
        client.onParameterRequest = { [weak self] prompt in
            Task { @MainActor in
                guard let self else { return }
                if self.hasSheet {
                    // A preview may ask for parameters after an operation sheet has opened.
                    // Never leave the engine waiting for a second, invisible modal.
                    self.client.sendParameterResponse(requestId: prompt.id, accepted: false, values: [:])
                } else {
                    self.activeParameterPrompt = prompt
                }
            }
        }
        client.onEngineExit = { [weak self] code, stderr in
            Task { @MainActor in
                guard let self else { return }
                if self.isEngineReady {
                    self.isEngineReady = false
                    self.activeParameterPrompt = nil
                    self.errorBanner = "GARbro engine stopped unexpectedly (exit \(code)). \(stderr.prefix(200))"
                }
            }
        }
    }

    func bootstrap() async {
        do {
            let status = try await client.start()
            engineStatus = status
            isEngineReady = true
            statusMessage = "Loaded \(status.totalFormats) formats (Formats.dat v\(status.schemeVersion))"

            // Load writable archive list in background for Create Archive sheet
            Task { await refreshFormats() }

            if let pending = pendingOpenURL {
                pendingOpenURL = nil
                await openPath(pending.path)
            } else {
                let startDir = FileManager.default.homeDirectoryForCurrentUser.path
                await openPath(startDir, recordRecent: false)
            }
        } catch {
            errorBanner = error.localizedDescription
            statusMessage = localized("Engine failed to start")
        }
    }

    func shutdown() {
        stopAudio()
        client.stop()
    }

    var canGoBack: Bool { !backHistory.isEmpty }
    var canGoForward: Bool { !forwardHistory.isEmpty }

    private func rebuildRows() {
        let entries = listing?.entries ?? []
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()

        let filtered = entries.filter { entry in
            if !q.isEmpty && !entry.displayName.lowercased().contains(q) {
                return false
            }
            if entry.isDirectory { return typeFilter == .all }
            switch typeFilter {
            case .all: return true
            case .image: return entry.type == "image"
            case .audio: return entry.type == "audio"
            case .script: return entry.type == "script"
            case .archive: return entry.isArchive
            }
        }

        // Always keep directories grouped ahead of files while respecting column sort
        let dirs = filtered.filter(\.isDirectory).sorted(using: sortOrder)
        let files = filtered.filter { !$0.isDirectory }.sorted(using: sortOrder)
        filteredEntries = dirs + files
        visibleFileIDs = files.map(\.id)
        tableRows = canGoUp && !isFiltering ? [.parent] + filteredEntries : filteredEntries
        if !selectedEntryIDs.isEmpty {
            selectedEntryIDs.formIntersection(tableRows.map(\.id))
        }
    }

    var selectedEntries: [EntryItem] {
        guard !selectedEntryIDs.isEmpty else { return [] }
        return filteredEntries.filter { selectedEntryIDs.contains($0.id) }
    }

    var primarySelectedEntry: EntryItem? {
        guard selectedEntryIDs.count == 1, let firstID = selectedEntryIDs.first else { return nil }
        return filteredEntries.first { $0.id == firstID }
    }

    var focusedEntry: EntryItem? {
        selectedEntryIDs == [EntryItem.parent.id] ? .parent : primarySelectedEntry
    }

    func resetFilters() {
        searchText = ""
        typeFilter = .all
    }

    func matches(mask: String) -> [EntryItem] {
        guard !mask.isEmpty else { return [] }
        let pattern = NSPredicate(format: "SELF LIKE[c] %@", mask)
        let stem = mask.hasSuffix(".*") ? NSPredicate(format: "SELF LIKE[c] %@", String(mask.dropLast(2))) : nil
        return filteredEntries.filter {
            pattern.evaluate(with: $0.displayName) || stem?.evaluate(with: $0.displayName) == true
        }
    }

    func copyNames(_ ids: Set<String>) {
        let names = filteredEntries.filter { ids.contains($0.id) }.map(\.displayName)
        guard !names.isEmpty else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(names.joined(separator: "\n"), forType: .string)
    }

    func requestExtract() async {
        guard canExtract else { return }
        if listing?.isVirtual != true, let entry = primarySelectedEntry {
            guard await navigate("enter", ["name": entry.name]), listing?.isVirtual == true else { return }
            addRecent(entry.name)
        }
        showingExtractSheet = true
    }

    func refresh() async {
        guard let location = listing?.location, canBrowse else { return }
        let ids = selectedEntryIDs
        let query = searchText
        let kind = typeFilter
        if await navigate("restore", ["location": location], history: .none) {
            searchText = query
            typeFilter = kind
            selectedEntryIDs = ids.intersection(tableRows.map(\.id))
            selectionDidChange()
        }
    }

    func refreshCreatedArchive() async {
        guard let url = createdArchive else { return }
        createdArchive = nil
        guard let listing, !listing.isVirtual,
              url.deletingLastPathComponent().resolvingSymlinksInPath().path ==
              URL(fileURLWithPath: listing.currentPath).resolvingSymlinksInPath().path else { return }
        let message = statusMessage
        if await navigate("list", history: .none) {
            selectedEntryIDs = Set(filteredEntries.filter { $0.displayName == url.lastPathComponent }.map(\.id))
            statusMessage = message
        }
    }

    func submitLocation(_ input: String) async {
        let value = input.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !value.isEmpty, value != listing?.currentPath else { return }
        let path = (value as NSString).expandingTildeInPath
        if path.hasPrefix("/") {
            await openPath(path)
        } else if value == ".." {
            await goUp()
        } else if let entry = listing?.entries.first(where: { $0.displayName == value }) {
            await enterEntry(entry)
        } else if let listing, !listing.isVirtual {
            await openPath(URL(fileURLWithPath: listing.currentPath).appendingPathComponent(path).standardizedFileURL.path)
        } else {
            errorBanner = localized("Enter an absolute path or a name in this folder.")
        }
    }

    func clearRecent() {
        recentPaths.removeAll()
        UserDefaults.standard.removeObject(forKey: Self.recentKey)
    }

    // MARK: - Navigation

    func handleExternalOpen(url: URL) {
        if !canBrowse {
            pendingOpenURL = url
            return
        }
        Task { await openPath(url.path) }
    }

    func openPendingItem() {
        guard canBrowse, let url = pendingOpenURL else { return }
        pendingOpenURL = nil
        handleExternalOpen(url: url)
    }

    @discardableResult
    private func navigate(_ method: String, _ params: [String: Any] = [:],
                          history: HistoryChange = .visit) async -> Bool {
        guard canBrowse else { return false }
        navigating = true
        defer { navigating = false }
        let old = listing?.location
        errorBanner = nil
        clearPreview()
        do {
            let result: DirectoryListing = try await client.call(method: method, params: params)
            switch history {
            case .visit:
                if let old, old != result.location {
                    backHistory.append(old)
                    forwardHistory.removeAll()
                }
            case .back:
                _ = backHistory.popLast()
                if let old { forwardHistory.append(old) }
            case .forward:
                _ = forwardHistory.popLast()
                if let old { backHistory.append(old) }
            case .none: break
            }
            applyListing(result)
            return true
        } catch {
            // The engine can leave a failed open in the new file's physical folder.
            // Invalidate the old selection before awaiting the authoritative listing.
            listing = nil
            rebuildRows()
            selectedEntryIDs.removeAll()
            if let actual: DirectoryListing = try? await client.call(method: "list") {
                applyListing(actual)
            }
            if case EngineError.canceled = error { statusMessage = localized("Canceled") }
            else { errorBanner = error.localizedDescription }
            return false
        }
    }

    func openPath(_ path: String, recordHistory: Bool = true, recordRecent: Bool = true) async {
        if await navigate("navigate", ["path": path], history: recordHistory ? .visit : .none), recordRecent {
            addRecent(path)
        }
    }

    func enterEntry(_ entry: EntryItem) async {
        guard canBrowse else { return }
        if entry.isParent { await goUp(); return }
        if ["audio", "image", "script"].contains(entry.type) {
            selectedEntryIDs = [entry.id]
            showInspector = true
            if currentPreview == nil && !isPreviewLoading { selectionDidChange() }
            return
        }
        let old = listing?.location
        if await navigate("enter", ["name": entry.name]) {
            if old?.count == 1 { addRecent(entry.name) }
        } else if !entry.isDirectory, !entry.isArchive, listing?.location == old, errorBanner != nil {
            errorBanner = nil
            selectedEntryIDs = [entry.id]
            showInspector = true
            selectionDidChange()
        }
    }

    func goUp() async {
        let previous = listing?.location
        if await navigate("go_up"), let previous, let current = listing?.location {
            // The same folder may be reported as /tmp or /private/tmp by the two runtimes.
            // Resolve the child within this listing instead of rewriting the engine's ID.
            guard let child = previous.count > current.count ? previous.dropLast().last : previous.last else { return }
            let name = (child.replacingOccurrences(of: "\\", with: "/") as NSString).lastPathComponent
            if let item = filteredEntries.first(where: { $0.id == child })
                ?? filteredEntries.first(where: { $0.displayName == name }) {
                selectedEntryIDs = [item.id]
            }
        }
    }

    func goBack() async {
        guard let previous = backHistory.last else { return }
        await navigate("restore", ["location": previous], history: .back)
    }

    func goForward() async {
        guard let next = forwardHistory.last else { return }
        await navigate("restore", ["location": next], history: .forward)
    }

    func jumpToBreadcrumb(_ crumb: BreadcrumbItem) async {
        guard let current = listing else { return }
        if !crumb.isVirtual {
            await openPath(crumb.path, recordRecent: false)
            return
        }
        let chain = current.location.dropLast()
        let target = crumb.depth <= chain.count
            ? Array(chain.prefix(crumb.depth)) + [""]
            : Array(chain) + [crumb.path]
        await navigate("restore", ["location": target])
    }

    private func clearPreview() {
        if let id = activePreviewOpId { client.cancelOperation(id: id) }
        activePreviewOpId = nil
        isPreviewLoading = false
        stopAudio()
        currentPreview = nil
        previewImage = nil
    }

    private func applyListing(_ result: DirectoryListing) {
        listing = result
        selectedEntryIDs.removeAll()
        currentPreview = nil
        previewImage = nil
        resetFilters()
        rebuildRows()
        statusMessage = ""
    }

    private func addRecent(_ path: String) {
        recentPaths.removeAll { $0 == path }
        recentPaths.insert(path, at: 0)
        if recentPaths.count > 12 { recentPaths = Array(recentPaths.prefix(12)) }
        UserDefaults.standard.set(recentPaths, forKey: Self.recentKey)
    }

    // MARK: - Open Panel

    func presentOpenPanel() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = false
        panel.title = localized("Open Game Archive or Folder")
        panel.prompt = localized("Open")
        if panel.runModal() == .OK, let url = panel.url {
            Task { await openPath(url.path) }
        }
    }

    // MARK: - Preview (Cancelable, Zero Base64)

    func selectionDidChange() {
        guard showInspector, let entry = primarySelectedEntry, !entry.isDirectory else {
            clearPreview()
            return
        }
        clearPreview()
        showHexView = false
        Task { await loadPreview(for: entry) }
    }

    func reloadPreviewEncoding() {
        guard let entry = primarySelectedEntry else { return }
        Task { await loadPreview(for: entry, preserveMode: true) }
    }

    func loadPreview(for entry: EntryItem, preserveMode: Bool = false) async {
        guard isEngineReady else { return }
        guard showInspector, !navigating, !entry.isDirectory, primarySelectedEntry?.id == entry.id else { return }
        clearPreview()

        let opId = "preview-" + UUID().uuidString
        activePreviewOpId = opId
        isPreviewLoading = true

        do {
            let result: PreviewResult = try await client.call(
                method: "preview",
                params: ["name": entry.name, "encoding": selectedEncoding.rawValue],
                requestId: opId
            )
            guard activePreviewOpId == opId else { return }
            if !preserveMode { showHexView = result.kind == "binary" }
            currentPreview = result
            isPreviewLoading = false

            if result.kind == "image", let path = result.filePath {
                previewImage = NSImage(contentsOfFile: path)
            } else {
                previewImage = nil
            }

            if result.kind == "audio", let path = result.filePath {
                prepareAudio(url: URL(fileURLWithPath: path))
            }
        } catch EngineError.canceled {
            if activePreviewOpId == opId { isPreviewLoading = false }
        } catch {
            if activePreviewOpId == opId {
                isPreviewLoading = false
                currentPreview = PreviewResult(
                    kind: "error", name: entry.name, formatTag: nil, formatDescription: nil,
                    size: Int64(entry.size), filePath: nil, width: nil, height: nil, bpp: nil,
                    offsetX: nil, offsetY: nil, pixelFormat: nil, sourceFormat: nil, sampleRate: nil,
                    channels: nil, bitsPerSample: nil, bitrate: nil, durationSeconds: nil,
                    encoding: nil, textContent: nil, hexDump: nil, truncated: nil, error: error.localizedDescription
                )
            }
        }
    }

    // MARK: - Native AVFoundation Audio Player

    private func prepareAudio(url: URL) {
        stopAudio()
        do {
            let player = try AVAudioPlayer(contentsOf: url)
            player.delegate = self
            player.volume = audioVolume
            player.prepareToPlay()
            audioPlayer = player
            audioDuration = player.duration
            audioCurrentTime = 0
        } catch {
            errorBanner = "Audio playback error: \(error.localizedDescription)"
        }
    }

    func toggleAudioPlayback() {
        guard let player = audioPlayer else { return }
        if player.isPlaying {
            player.pause()
            isPlayingAudio = false
            audioTimer?.invalidate()
            audioTimer = nil
        } else {
            player.play()
            isPlayingAudio = true
            audioTimer = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { [weak self] _ in
                Task { @MainActor in
                    guard let self, let p = self.audioPlayer else { return }
                    self.audioCurrentTime = p.currentTime
                }
            }
        }
    }

    func seekAudio(to time: TimeInterval) {
        guard let player = audioPlayer else { return }
        player.currentTime = min(max(0, time), player.duration)
        audioCurrentTime = player.currentTime
    }

    func stopAudio() {
        audioTimer?.invalidate()
        audioTimer = nil
        audioPlayer?.stop()
        audioPlayer = nil
        isPlayingAudio = false
        audioCurrentTime = 0
        audioDuration = 0
    }

    nonisolated func audioPlayerDidFinishPlaying(_ player: AVAudioPlayer, successfully flag: Bool) {
        Task { @MainActor in
            self.isPlayingAudio = false
            self.audioCurrentTime = 0
            self.audioTimer?.invalidate()
            self.audioTimer = nil
        }
    }

    // MARK: - Preview Quick Actions

    func copyPreviewImageToClipboard() {
        guard let img = previewImage else { return }
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.writeObjects([img])
        statusMessage = localized("Copied image to clipboard")
    }

    func savePreviewAs() {
        guard let preview = currentPreview, let srcPath = preview.filePath else { return }
        let ext = preview.kind == "image" ? "png" : (preview.kind == "audio" ? "wav" : "bin")
        let baseName = URL(fileURLWithPath: preview.name.replacingOccurrences(of: "\\", with: "/"))
            .deletingPathExtension().lastPathComponent

        let panel = NSSavePanel()
        panel.nameFieldStringValue = "\(baseName).\(ext)"
        panel.title = localized("Save Preview As")
        if panel.runModal() == .OK, let dest = panel.url {
            do {
                let data = try Data(contentsOf: URL(fileURLWithPath: srcPath), options: .mappedIfSafe)
                try data.write(to: dest, options: .atomic)
                statusMessage = String(format: localized("Saved %@"), dest.lastPathComponent)
            } catch {
                errorBanner = error.localizedDescription
            }
        }
    }

    func revealCurrentInFinder() {
        if let listing, !listing.isVirtual {
            if let entry = primarySelectedEntry {
                NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: entry.name)])
            } else {
                NSWorkspace.shared.open(URL(fileURLWithPath: listing.currentPath))
            }
        } else if let firstCrumb = listing?.breadcrumbs.first(where: { $0.isVirtual }) {
            NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: firstCrumb.path)])
        }
    }

    // MARK: - Extract / Convert / Create Archive

    func runExtract(
        outputDirectory: String,
        scope: ExtractionScope,
        convertImage: String,
        convertAudio: String,
        preserveStructure: Bool,
        overwrite: Bool,
        conversionOnly: Bool = false
    ) async -> ExtractSummary? {
        guard let listing, listing.isVirtual, !navigating, activeOpId == nil else {
            errorBanner = localized("Open an archive before extracting.")
            return nil
        }
        errorBanner = nil
        let opId = "extract-" + UUID().uuidString
        activeOpId = opId
        activeProgress = ProgressUpdate(opId: opId, current: 0, total: 1, item: "", message: "Preparing extraction…")
        defer {
            activeOpId = nil
            activeProgress = nil
        }

        var params: [String: Any] = [
            "sessionId": listing.sessionId,
            "conversionOnly": conversionOnly,
            "outputDirectory": outputDirectory,
            "preserveStructure": preserveStructure,
            "overwrite": overwrite
        ]
        switch scope {
        case .selected:
            params["entries"] = selectedEntries.filter { !conversionOnly || !$0.isDirectory }.map(\.id)
        case .filtered:
            params["entries"] = visibleFileIDs
        case .directory:
            break // Only an explicit directory request may omit entries.
        }
        if convertImage != "original" {
            params["convertImageFormat"] = convertImage
        }
        if convertAudio != "original" {
            params["convertAudioFormat"] = convertAudio
        }

        do {
            let summary: ExtractSummary = try await client.call(method: "extract", params: params, requestId: opId)
            statusMessage = (summary.canceled ? localized("Canceled. ") : "") +
                String(format: localized("%d written, %d converted, %d skipped, %d failed"),
                       summary.extracted, summary.converted, summary.skipped, summary.failed)
            return summary
        } catch EngineError.canceled {
            statusMessage = localized("Extraction canceled")
            errorBanner = statusMessage
            return nil
        } catch {
            errorBanner = error.localizedDescription
            return nil
        }
    }

    struct ConversionSummary {
        var converted = 0
        var failed = 0
        var skipped = 0
        var canceled = false
        var firstError: String?

        var message: String {
            let counts = String(format: localized("%d converted, %d skipped, %d failed"), converted, skipped, failed)
            return (canceled ? localized("Canceled. ") : "") + counts
        }
    }

    func runConvertSelected(outputDirectory: String, targetFormat: String) async -> ConversionSummary {
        let targets = selectedEntries.filter { !$0.isDirectory }
        var result = ConversionSummary()
        guard !targets.isEmpty, !navigating, activeOpId == nil else {
            return ConversionSummary(skipped: targets.count)
        }
        errorBanner = nil
        cancelBatch = false
        defer { statusMessage = result.message }
        let ext = targetFormat.lowercased() == "jpeg" ? "jpg" : targetFormat.lowercased()

        // If inside a virtual archive, extract with conversion directly!
        if listing?.isVirtual == true {
            let isAudio = ["WAV", "OGG"].contains(targetFormat.uppercased())
            if let summary = await runExtract(
                outputDirectory: outputDirectory,
                scope: .selected,
                convertImage: isAudio ? "original" : targetFormat.uppercased(),
                convertAudio: isAudio ? targetFormat.uppercased() : "original",
                preserveStructure: false,
                overwrite: false, conversionOnly: true
            ) {
                result = ConversionSummary(converted: summary.converted, failed: summary.failed,
                                           skipped: summary.skipped, canceled: summary.canceled,
                                           firstError: summary.errors.first)
            } else {
                result.canceled = cancelBatch
                result.failed = cancelBatch ? 0 : targets.count
                result.firstError = errorBanner
            }
            return result
        }

        let opId = "convert-" + UUID().uuidString
        activeOpId = opId
        defer { activeOpId = nil; activeProgress = nil }

        var reserved = Set<String>()
        let folder = URL(fileURLWithPath: outputDirectory)
        for (idx, item) in targets.enumerated() {
            if cancelBatch { break }
            activeOpId = "\(opId)-\(idx)"
            activeProgress = ProgressUpdate(opId: opId, current: idx + 1, total: targets.count, item: item.displayName, message: "Converting \(item.displayName)")
            let base = URL(fileURLWithPath: item.displayName).deletingPathExtension().lastPathComponent
            var outPath = folder.appendingPathComponent("\(base).\(ext)").path
            var suffix = 2
            while !reserved.insert(outPath.lowercased()).inserted {
                outPath = folder.appendingPathComponent("\(base) (\(suffix)).\(ext)").path
                suffix += 1
            }
            if FileManager.default.fileExists(atPath: outPath) {
                result.skipped += 1
                continue
            }
            do {
                let _: ConvertResult = try await client.call(
                    method: "convert",
                    params: ["inputPath": item.name, "outputPath": outPath, "format": targetFormat],
                    requestId: "\(opId)-\(idx)"
                )
                result.converted += 1
            } catch EngineError.canceled {
                result.canceled = true
                break
            } catch {
                result.failed += 1
                if result.firstError == nil { result.firstError = "\(item.displayName): \(error.localizedDescription)" }
            }
        }
        result.canceled = result.canceled || cancelBatch
        return result
    }

    func fetchCreationForm(formatTag: String) async -> ParameterFormDescriptor? {
        do {
            return try await client.call(method: "get_creation_form", params: ["formatTag": formatTag])
        } catch {
            errorBanner = error.localizedDescription
            return nil
        }
    }

    func runCreateArchive(
        outputPath: String,
        formatTag: String,
        inputs: [String],
        options: [String: String]
    ) async -> CreateArchiveResult? {
        guard activeOpId == nil, !navigating else { return nil }
        errorBanner = nil
        let opId = "create-" + UUID().uuidString
        activeOpId = opId
        activeProgress = ProgressUpdate(opId: opId, current: 0, total: max(1, inputs.count), item: "", message: "Creating \(formatTag) archive…")
        defer { activeOpId = nil; activeProgress = nil }

        do {
            let res: CreateArchiveResult = try await client.call(
                method: "create_archive",
                params: [
                    "outputPath": outputPath,
                    "formatTag": formatTag,
                    "inputs": inputs,
                    "options": options
                ],
                requestId: opId
            )
            createdArchive = URL(fileURLWithPath: res.outputPath)
            statusMessage = String(format: localized("Created %@"), URL(fileURLWithPath: res.outputPath).lastPathComponent)
            return res
        } catch EngineError.canceled {
            statusMessage = localized("Archive creation canceled")
            errorBanner = statusMessage
            return nil
        } catch {
            errorBanner = error.localizedDescription
            return nil
        }
    }

    private var cancelBatch = false

    func cancelActiveOperation() {
        cancelBatch = true
        if let id = activeOpId {
            client.cancelOperation(id: id)
        }
    }

    func respondToParameterPrompt(accepted: Bool, values: [String: String]) {
        guard let prompt = activeParameterPrompt else { return }
        activeParameterPrompt = nil
        client.sendParameterResponse(requestId: prompt.id, accepted: accepted, values: values)
    }

    // MARK: - Formats & Settings

    func refreshFormats() async {
        do {
            let formats: [FormatInfo] = try await client.call(method: "formats")
            allFormats = formats
            writableArchiveFormats = formats
                .filter { $0.type == "archive" && $0.canWrite }
                .sorted { $0.tag < $1.tag }
        } catch {
            errorBanner = error.localizedDescription
        }
    }

    func refreshSettings() async {
        do {
            engineSettings = try await client.call(method: "get_settings")
        } catch {
            errorBanner = error.localizedDescription
        }
    }

    func updateSetting(name: String, value: String) async {
        do {
            let _: [String: Bool] = try await client.call(method: "set_setting", params: ["name": name, "value": value])
            if let idx = engineSettings.firstIndex(where: { $0.name == name }) {
                engineSettings[idx].value = value
            }
        } catch {
            errorBanner = error.localizedDescription
        }
    }
}
