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
    var statusMessage = "Starting GARbro engine…"
    var errorBanner: String?

    // Browser state
    var listing: DirectoryListing?
    var selectedEntryIDs: Set<String> = []
    var searchText = ""
    var typeFilter: EntryTypeFilter = .all
    var sortOrder: [KeyPathComparator<EntryItem>] = [
        KeyPathComparator(\.displayName, order: .forward)
    ]
    var recentPaths: [String] = []
    private var backHistory: [String] = []
    private var forwardHistory: [String] = []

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
                self?.activeProgress = update
                self?.statusMessage = "\(update.message) (\(update.current)/\(update.total))"
            }
        }
        client.onParameterRequest = { [weak self] prompt in
            Task { @MainActor in
                self?.activeParameterPrompt = prompt
            }
        }
        client.onEngineExit = { [weak self] code, stderr in
            Task { @MainActor in
                guard let self else { return }
                if self.isEngineReady {
                    self.isEngineReady = false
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
            statusMessage = "Engine failed to start"
        }
    }

    func shutdown() {
        stopAudio()
        client.stop()
    }

    var canGoBack: Bool { !backHistory.isEmpty }
    var canGoForward: Bool { !forwardHistory.isEmpty }

    var filteredEntries: [EntryItem] {
        guard let listing else { return [] }
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()

        let filtered = listing.entries.filter { entry in
            if !q.isEmpty && !entry.displayName.lowercased().contains(q) && !entry.name.lowercased().contains(q) {
                return false
            }
            if entry.isDirectory { return true }
            switch typeFilter {
            case .all: return true
            case .image: return entry.type == "image"
            case .audio: return entry.type == "audio"
            case .script: return entry.type == "script"
            case .archive: return entry.type == "archive" || entry.sfSymbol == "archivebox"
            }
        }

        // Always keep directories grouped ahead of files while respecting column sort
        let dirs = filtered.filter(\.isDirectory).sorted(using: sortOrder)
        let files = filtered.filter { !$0.isDirectory }.sorted(using: sortOrder)
        return dirs + files
    }

    var selectedEntries: [EntryItem] {
        guard let listing else { return [] }
        return listing.entries.filter { selectedEntryIDs.contains($0.id) }
    }

    var primarySelectedEntry: EntryItem? {
        guard selectedEntryIDs.count == 1, let firstID = selectedEntryIDs.first else { return nil }
        return listing?.entries.first { $0.id == firstID }
    }

    // MARK: - Navigation

    func handleExternalOpen(url: URL) {
        if !isEngineReady {
            pendingOpenURL = url
            return
        }
        Task { await openPath(url.path) }
    }

    func openPath(_ path: String, recordHistory: Bool = true, recordRecent: Bool = true) async {
        guard isEngineReady else { return }
        if recordHistory, let cur = listing?.currentPath, !cur.isEmpty, !(listing?.isVirtual ?? false), cur != path {
            backHistory.append(cur)
            forwardHistory.removeAll()
        }
        errorBanner = nil
        stopAudio()
        do {
            let result: DirectoryListing = try await client.call(method: "navigate", params: ["path": path])
            applyListing(result)
            if recordRecent { addRecent(path) }
        } catch EngineError.canceled {
            statusMessage = "Canceled"
        } catch {
            errorBanner = error.localizedDescription
        }
    }

    func enterEntry(_ entry: EntryItem) async {
        guard isEngineReady else { return }
        errorBanner = nil
        stopAudio()
        do {
            let result: DirectoryListing = try await client.call(method: "enter", params: ["name": entry.name])
            applyListing(result)
            if !result.isVirtual {
                addRecent(entry.name)
            }
        } catch EngineError.canceled {
            statusMessage = "Canceled"
        } catch {
            // If double-clicked item is not a recognizable archive, preview it instead!
            if !entry.isDirectory {
                selectedEntryIDs = [entry.id]
                await loadPreview(for: entry)
            } else {
                errorBanner = error.localizedDescription
            }
        }
    }

    func goUp() async {
        guard isEngineReady else { return }
        errorBanner = nil
        stopAudio()
        do {
            let result: DirectoryListing = try await client.call(method: "go_up")
            applyListing(result)
        } catch {
            errorBanner = error.localizedDescription
        }
    }

    func goBack() async {
        guard let prev = backHistory.popLast() else { return }
        if let cur = listing?.currentPath, !(listing?.isVirtual ?? false) {
            forwardHistory.append(cur)
        }
        await openPath(prev, recordHistory: false, recordRecent: false)
    }

    func goForward() async {
        guard let next = forwardHistory.popLast() else { return }
        if let cur = listing?.currentPath, !(listing?.isVirtual ?? false) {
            backHistory.append(cur)
        }
        await openPath(next, recordHistory: false, recordRecent: false)
    }

    func jumpToBreadcrumb(_ crumb: BreadcrumbItem) async {
        guard isEngineReady else { return }
        if !crumb.isVirtual {
            await openPath(crumb.path, recordRecent: false)
            return
        }
        stopAudio()
        do {
            let result: DirectoryListing = try await client.call(method: "pop_depth", params: ["depth": crumb.depth])
            applyListing(result)
        } catch {
            errorBanner = error.localizedDescription
        }
    }

    private func applyListing(_ result: DirectoryListing) {
        listing = result
        selectedEntryIDs.removeAll()
        currentPreview = nil
        previewImage = nil
        searchText = ""
        if result.isVirtual, let tag = result.archiveTag {
            statusMessage = "[\(tag)] \(result.entries.count) items — \(result.archiveDescription ?? "")"
        } else {
            statusMessage = "\(result.entries.count) items"
        }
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
        panel.title = "Open Game Archive or Folder"
        panel.prompt = "Open"
        if panel.runModal() == .OK, let url = panel.url {
            Task { await openPath(url.path) }
        }
    }

    // MARK: - Preview (Cancelable, Zero Base64)

    func selectionDidChange() {
        guard showInspector else { return }
        guard let entry = primarySelectedEntry else {
            stopAudio()
            currentPreview = nil
            previewImage = nil
            return
        }
        Task { await loadPreview(for: entry) }
    }

    func reloadPreviewEncoding() {
        guard let entry = primarySelectedEntry else { return }
        Task { await loadPreview(for: entry) }
    }

    func loadPreview(for entry: EntryItem) async {
        guard isEngineReady else { return }
        if let prevOp = activePreviewOpId {
            client.cancelOperation(id: prevOp)
        }
        stopAudio()

        if entry.isDirectory {
            currentPreview = PreviewResult(
                kind: "directory", name: entry.name, formatTag: nil, formatDescription: "Folder",
                size: 0, filePath: nil, width: nil, height: nil, bpp: nil, offsetX: nil, offsetY: nil,
                pixelFormat: nil, sourceFormat: nil, sampleRate: nil, channels: nil, bitsPerSample: nil,
                bitrate: nil, durationSeconds: nil, encoding: nil, textContent: nil, hexDump: nil,
                truncated: nil, error: nil
            )
            previewImage = nil
            return
        }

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
            // Expected when rapidly scrubbing selection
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
        statusMessage = "Copied image to clipboard"
    }

    func savePreviewAs() {
        guard let preview = currentPreview, let srcPath = preview.filePath else { return }
        let ext = preview.kind == "image" ? "png" : (preview.kind == "audio" ? "wav" : "bin")
        let baseName = URL(fileURLWithPath: preview.name.replacingOccurrences(of: "\\", with: "/"))
            .deletingPathExtension().lastPathComponent

        let panel = NSSavePanel()
        panel.nameFieldStringValue = "\(baseName).\(ext)"
        panel.title = "Save Preview As"
        if panel.runModal() == .OK, let dest = panel.url {
            do {
                let fm = FileManager.default
                if fm.fileExists(atPath: dest.path) { try fm.removeItem(at: dest) }
                try fm.copyItem(at: URL(fileURLWithPath: srcPath), to: dest)
                statusMessage = "Saved \(dest.lastPathComponent)"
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
        onlySelected: Bool,
        convertImage: String,
        convertAudio: String,
        preserveStructure: Bool,
        overwrite: Bool
    ) async -> ExtractSummary? {
        let opId = "extract-" + UUID().uuidString
        activeOpId = opId
        activeProgress = ProgressUpdate(opId: opId, current: 0, total: 1, item: "", message: "Preparing extraction…")
        defer {
            activeOpId = nil
            activeProgress = nil
        }

        var params: [String: Any] = [
            "outputDirectory": outputDirectory,
            "preserveStructure": preserveStructure,
            "overwrite": overwrite
        ]
        if onlySelected && !selectedEntryIDs.isEmpty {
            params["entries"] = Array(selectedEntryIDs)
        }
        if convertImage != "original" {
            params["convertImageFormat"] = convertImage
        }
        if convertAudio != "original" {
            params["convertAudioFormat"] = convertAudio
        }

        do {
            let summary: ExtractSummary = try await client.call(method: "extract", params: params, requestId: opId)
            statusMessage = "Extracted \(summary.extracted) file(s)" + (summary.failed > 0 ? " (\(summary.failed) failed)" : "")
            return summary
        } catch EngineError.canceled {
            statusMessage = "Extraction canceled"
            return nil
        } catch {
            errorBanner = error.localizedDescription
            return nil
        }
    }

    func runConvertSelected(outputDirectory: String, targetFormat: String) async -> (Int, Int) {
        let targets = selectedEntries.filter { !$0.isDirectory }
        guard !targets.isEmpty else { return (0, 0) }
        var okCount = 0
        var failCount = 0
        let ext = targetFormat.lowercased() == "jpeg" ? "jpg" : targetFormat.lowercased()

        // If inside a virtual archive, extract with conversion directly!
        if listing?.isVirtual == true {
            let isAudio = targetFormat.uppercased() == "WAV"
            if let summary = await runExtract(
                outputDirectory: outputDirectory,
                onlySelected: true,
                convertImage: isAudio ? "original" : targetFormat.uppercased(),
                convertAudio: isAudio ? "WAV" : "original",
                preserveStructure: false,
                overwrite: true
            ) {
                return (summary.extracted, summary.failed)
            }
            return (0, targets.count)
        }

        let opId = "convert-" + UUID().uuidString
        activeOpId = opId
        defer { activeOpId = nil; activeProgress = nil }

        for (idx, item) in targets.enumerated() {
            activeProgress = ProgressUpdate(opId: opId, current: idx + 1, total: targets.count, item: item.displayName, message: "Converting \(item.displayName)")
            let base = URL(fileURLWithPath: item.displayName).deletingPathExtension().lastPathComponent
            let outPath = URL(fileURLWithPath: outputDirectory).appendingPathComponent("\(base).\(ext)").path
            do {
                let _: ConvertResult = try await client.call(
                    method: "convert",
                    params: ["inputPath": item.name, "outputPath": outPath, "format": targetFormat],
                    requestId: "\(opId)-\(idx)"
                )
                okCount += 1
            } catch {
                failCount += 1
            }
        }
        statusMessage = "Converted \(okCount) file(s)" + (failCount > 0 ? " (\(failCount) failed)" : "")
        return (okCount, failCount)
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
            statusMessage = "Created \(URL(fileURLWithPath: res.outputPath).lastPathComponent) (\(res.count) files)"
            return res
        } catch EngineError.canceled {
            statusMessage = "Archive creation canceled"
            return nil
        } catch {
            errorBanner = error.localizedDescription
            return nil
        }
    }

    func cancelActiveOperation() {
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
