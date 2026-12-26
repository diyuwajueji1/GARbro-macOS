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
    var selectedEntryIDs: Set<String> = [] {
        didSet { if selectedEntryIDs != oldValue { updateSelection() } }
    }
    private(set) var selectedEntries: [EntryItem] = []
    @ObservationIgnored private var rowIndex: [String: Int] = [:]
    var searchText = "" { didSet { if oldValue != searchText { rebuildRows() } } }
    var typeFilter: EntryTypeFilter = .all { didSet { if oldValue != typeFilter { rebuildRows() } } }
    var sortOrder: [KeyPathComparator<EntryItem>] = [
        KeyPathComparator(\.displayName, order: .forward)
    ] { didSet { if oldValue != sortOrder { rebuildRows() } } }
    private(set) var filteredEntries: [EntryItem] = []
    private(set) var tableRows: [EntryItem] = []
    private(set) var visibleFileIDs: [String] = []
    var recentPaths: [String] = []
    // A session key cannot be reused after navigation. A duplicate must still
    // have the same name, ordinal, offset and size before we reselect it.
    private struct DuplicateRow: Hashable {
        let displayName: String
        let offset: Int64
        let size: UInt32
        init(_ item: EntryItem) {
            displayName = item.displayName
            offset = item.offset
            size = item.size
        }
    }

    private struct BrowserPosition {
        let location: [String]
        let query: String
        let kind: EntryTypeFilter
        let ids: Set<String>
        let duplicates: Set<DuplicateRow>
    }

    private var backHistory: [BrowserPosition] = []
    private var forwardHistory: [BrowserPosition] = []
    private(set) var navigating = false
    var showingArchiveSearch = false
    var showingMaskSheet = false
    var editLocation = false
    var focusFilter = false
    private var createdArchive: URL?
    var hasSheet: Bool {
        showingArchiveSearch || showingMaskSheet || showingExtractSheet || showingConvertSheet ||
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
        if !selectedEntryIDs.isEmpty { return !selectedEntries.isEmpty }
        return !(isFiltering ? visibleFileIDs.isEmpty : filteredEntries.isEmpty)
    }

    var defaultScope: ExtractionScope {
        if !selectedEntries.isEmpty { return .selected }
        return isFiltering ? .filtered : .directory
    }
    var canConvert: Bool { canBrowse && selectedEntries.contains(where: \.canConvertMedia) }
    var canCreate: Bool { canBrowse && !writableArchiveFormats.isEmpty }
    var suggestedConversion: String {
        selectedEntries.contains { $0.supportsConversion(audio: false) } ? "PNG" : "WAV"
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
    private var previewOwner: PreviewTarget?
    private var playWhenReadyOpID: String?
    @ObservationIgnored private var pendingPreview: Task<Void, Never>?

    struct PreviewTarget: Equatable {
        let sessionID: String
        let entryID: String
    }

    var previewTarget: PreviewTarget? {
        guard showInspector, !navigating, let listing, let entry = primarySelectedEntry,
              !entry.isDirectory else { return nil }
        return PreviewTarget(sessionID: listing.sessionId, entryID: entry.id)
    }

    // Native AVFoundation Audio Player state
    @ObservationIgnored var makeAudioPlayer: (URL) throws -> AVAudioPlayer = { try AVAudioPlayer(contentsOf: $0) }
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
                // A canceled preview may already have posted a request to the UI.
                let expired = prompt.opId?.hasPrefix("preview-") == true && prompt.opId != self.activePreviewOpId
                if expired || self.hasSheet {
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
            statusMessage = "Loaded \(status.totalFormats) formats · \(status.databaseLabel)"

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

        var dirs: [EntryItem] = []
        var files: [EntryItem] = []
        for entry in entries {
            if !q.isEmpty && !entry.fileName.lowercased().contains(q) { continue }
            if entry.isDirectory {
                if typeFilter == .all { dirs.append(entry) }
                continue
            }
            switch typeFilter {
            case .all: break
            case .image: guard entry.type == "image" else { continue }
            case .audio: guard entry.type == "audio" else { continue }
            case .script: guard entry.type == "script" else { continue }
            case .archive: guard entry.isArchive else { continue }
            }
            files.append(entry)
        }
        dirs.sort(using: sortOrder)
        files.sort(using: sortOrder)
        filteredEntries = dirs + files
        visibleFileIDs = files.map(\.id)
        let includeParent = canGoUp && !isFiltering
        tableRows = includeParent ? [.parent] + filteredEntries : filteredEntries
        rowIndex.removeAll(keepingCapacity: true)
        rowIndex.reserveCapacity(filteredEntries.count)
        for (index, item) in filteredEntries.enumerated() { rowIndex[item.id] = index }

        let valid = selectedEntryIDs.filter { rowIndex[$0] != nil || (includeParent && $0 == EntryItem.parent.id) }
        if valid == selectedEntryIDs { updateSelection() }
        else { selectedEntryIDs = valid }
    }

    private func updateSelection() {
        // Most keyboard moves select just one row. Keep bulk operations in display order.
        if selectedEntryIDs.count > filteredEntries.count / 8 {
            selectedEntries = filteredEntries.filter { selectedEntryIDs.contains($0.id) }
        } else {
            selectedEntries = selectedEntryIDs.compactMap { rowIndex[$0] }.sorted().map { filteredEntries[$0] }
        }
    }

    var primarySelectedEntry: EntryItem? {
        selectedEntries.count == 1 ? selectedEntries.first : nil
    }

    var focusedEntry: EntryItem? {
        selectedEntryIDs == [EntryItem.parent.id] ? .parent : primarySelectedEntry
    }

    func resetFilters() {
        searchText = ""
        typeFilter = .all
    }

    var availableMasks: [String] {
        let extensions = filteredEntries.lazy.filter { !$0.isDirectory }.map { $0.extensionName.lowercased() }
        return ["*.*"] + Set(extensions.filter { !$0.isEmpty && !$0.contains("*") && !$0.contains("?") })
            .sorted().map { "*." + $0 }
    }

    func matches(mask: String) -> [EntryItem] {
        guard !mask.isEmpty else { return [] }
        let pattern = NSPredicate(format: "SELF LIKE[c] %@", mask)
        let stem = mask.hasSuffix(".*") ? NSPredicate(format: "SELF LIKE[c] %@", String(mask.dropLast(2))) : nil
        return filteredEntries.filter {
            pattern.evaluate(with: $0.fileName) || stem?.evaluate(with: $0.fileName) == true
        }
    }

    func addSelection(matching mask: String) -> Bool {
        let rows = matches(mask: mask)
        guard !rows.isEmpty else { return false }
        var ids = selectedEntryIDs
        ids.remove(EntryItem.parent.id)
        ids.formUnion(rows.map(\.id))
        selectedEntryIDs = ids
        return true
    }

    func copyNames(_ ids: Set<String>) {
        let names = filteredEntries.filter { ids.contains($0.id) }.map(\.fileName)
        guard !names.isEmpty else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(names.joined(separator: "\n"), forType: .string)
    }

    func requestExtract() async {
        guard canExtract else { return }
        if listing?.isVirtual != true, let entry = primarySelectedEntry {
            guard await navigate("enter", ["name": entry.id]), listing?.isVirtual == true else { return }
            addRecent(entry.name)
        }
        showingExtractSheet = true
    }

    private var currentPosition: BrowserPosition? {
        guard let listing else { return nil }
        let duplicates = selectedEntries.compactMap { $0.selectionKey == nil ? nil : DuplicateRow($0) }
        return BrowserPosition(location: listing.location, query: searchText, kind: typeFilter,
                               ids: selectedEntryIDs.filter { !$0.hasPrefix("\0") || $0 == EntryItem.parent.id },
                               duplicates: Set(duplicates))
    }

    private func restoreSelection(_ position: BrowserPosition) {
        guard position.location == listing?.location else { return }
        searchText = position.query
        typeFilter = position.kind
        var restored = position.ids.filter {
            rowIndex[$0] != nil || ($0 == EntryItem.parent.id && tableRows.first?.isParent == true)
        }
        if !position.duplicates.isEmpty {
            for row in filteredEntries where row.selectionKey != nil && position.duplicates.contains(DuplicateRow(row)) {
                restored.insert(row.id)
            }
        }
        selectedEntryIDs = restored
    }

    func refresh() async {
        guard canBrowse, let position = currentPosition else { return }
        if await navigate("refresh", history: .none) {
            restoreSelection(position)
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
            if rowIndex[entry.id] == nil { resetFilters() }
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
                          history: HistoryChange = .visit, previewIfUnknown: EntryItem? = nil) async -> Bool {
        guard canBrowse else { return false }
        navigating = true
        defer { navigating = false }
        let position = currentPosition
        let old = position?.location
        errorBanner = nil
        clearPreview()
        do {
            let result: DirectoryListing = try await client.call(method: method, params: params)
            var restore: BrowserPosition?
            switch history {
            case .visit:
                if let position, position.location != result.location {
                    backHistory.append(position)
                    if backHistory.count > 100 { backHistory.removeFirst() }
                    forwardHistory.removeAll()
                }
            case .back:
                restore = backHistory.popLast()
                if let position { forwardHistory.append(position) }
            case .forward:
                restore = forwardHistory.popLast()
                if let position { backHistory.append(position) }
            case .none: break
            }
            applyListing(result)
            if let restore { restoreSelection(restore) }
            return true
        } catch {
            // The table is disabled while navigating. Keep its selection only if the
            // engine confirms we are still in the same folder.
            if let actual: DirectoryListing = try? await client.call(method: "list") {
                if actual.location == old {
                    listing = actual
                    rebuildRows()
                    if case EngineError.rpcFailed(code: "UnknownFormatException", message: _) = error,
                       let entry = previewIfUnknown, rowIndex[entry.id] != nil {
                        selectedEntryIDs = [entry.id]
                        showInspector = true
                        return false
                    }
                } else {
                    applyListing(actual)
                }
            } else {
                listing = nil
                rebuildRows()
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

    func revealSearchHit(_ hit: ArchiveSearchHit, in archive: String) async {
        let url = URL(fileURLWithPath: archive)
        guard let attrs = try? url.resourceValues(forKeys: [.contentModificationDateKey, .isSymbolicLinkKey]),
              attrs.isSymbolicLink == false, let date = attrs.contentModificationDate,
              abs(date.timeIntervalSince1970 * 1000 - Double(hit.modifiedUnixMs)) < 1.01 else {
            errorBanner = localized("The archive changed. Search again.")
            return
        }
        guard await navigate("navigate", ["path": archive]) else { return }
        addRecent(archive)
        func matchingEntry() -> EntryItem? {
            listing?.entries.first {
                !$0.isDirectory && $0.name == hit.name && $0.offset == hit.offset && $0.size == hit.size
            }
        }
        // Flat archives can store separators as part of a name. Prefer a root
        // match before restoring the virtual folder in hierarchical formats.
        let path = hit.name.replacingOccurrences(of: "\\", with: "/")
        let folder = (path as NSString).deletingLastPathComponent
        if matchingEntry() == nil && !folder.isEmpty {
            guard await navigate("restore", ["location": [archive, folder]], history: .none) else { return }
        }
        guard let item = matchingEntry() else {
            errorBanner = localized("The archive changed. Search again.")
            return
        }
        selectedEntryIDs = [item.id]
    }

    func enterEntry(_ entry: EntryItem) async {
        guard canBrowse else { return }
        if entry.isParent { await goUp(); return }
        if ["audio", "image", "script"].contains(entry.type) {
            selectedEntryIDs = [entry.id]
            showInspector = true
            if entry.type == "audio", let target = previewTarget {
                if previewOwner == target, audioPlayer != nil {
                    playAudioFromStart()
                } else if previewOwner == target, let id = activePreviewOpId {
                    playWhenReadyOpID = id
                } else {
                    await loadPreview(for: entry, playAudio: true)
                }
            }
            return
        }
        let old = listing?.location
        let tryPreview = !entry.isDirectory && (!entry.isArchive || ["bin", "dat"].contains(entry.extensionName))
        if await navigate("enter", ["name": entry.id], previewIfUnknown: tryPreview ? entry : nil) {
            if old?.count == 1 { addRecent(entry.name) }
        } else if listing?.location == old && primarySelectedEntry != nil {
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
        await navigate("restore", ["location": previous.location], history: .back)
    }

    func goForward() async {
        guard let next = forwardHistory.last else { return }
        await navigate("restore", ["location": next.location], history: .forward)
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

    private func cancelPreviewRequest() {
        pendingPreview?.cancel()
        pendingPreview = nil
        if let id = activePreviewOpId {
            client.cancelOperation(id: id)
            if activeParameterPrompt?.opId == id {
                respondToParameterPrompt(accepted: false, values: [:])
            }
        }
        activePreviewOpId = nil
        playWhenReadyOpID = nil
        isPreviewLoading = false
    }

    private func clearPreview() {
        cancelPreviewRequest()
        previewOwner = nil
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
        // A double-click can start the same preview before SwiftUI reports the selection.
        if let owner = previewOwner, owner == previewTarget, isPreviewLoading || currentPreview != nil { return }
        clearPreview()
        showHexView = false
        schedulePreview(preserveMode: false)
    }

    func reloadPreviewEncoding() {
        cancelPreviewRequest()
        schedulePreview(preserveMode: true)
    }

    private func schedulePreview(preserveMode: Bool) {
        guard isEngineReady, let target = previewTarget, let entry = primarySelectedEntry else { return }
        isPreviewLoading = true
        pendingPreview = Task { [weak self] in
            // Let rapid keyboard selection settle before starting a decoder.
            do { try await Task.sleep(for: .milliseconds(55)) } catch { return }
            guard let self, !Task.isCancelled else { return }
            self.pendingPreview = nil
            guard self.previewTarget == target else {
                self.isPreviewLoading = false
                return
            }
            await self.loadPreview(for: entry, preserveMode: preserveMode)
        }
    }

    func loadPreview(for entry: EntryItem, preserveMode: Bool = false, playAudio: Bool = false) async {
        guard isEngineReady, let target = previewTarget, target.entryID == entry.id else { return }
        if preserveMode { cancelPreviewRequest() } else { clearPreview() }

        let opId = "preview-" + UUID().uuidString
        activePreviewOpId = opId
        previewOwner = target
        playWhenReadyOpID = playAudio ? opId : nil
        isPreviewLoading = true
        defer {
            if activePreviewOpId == opId {
                activePreviewOpId = nil
                playWhenReadyOpID = nil
                isPreviewLoading = false
            }
        }

        do {
            let result: PreviewResult = try await client.call(
                method: "preview",
                params: ["name": entry.id, "encoding": selectedEncoding.rawValue],
                requestId: opId
            )
            guard activePreviewOpId == opId, previewTarget == target else { return }
            if !preserveMode { showHexView = result.kind == "binary" }
            currentPreview = result

            if result.kind == "image", let path = result.filePath {
                previewImage = NSImage(contentsOfFile: path)
            } else {
                previewImage = nil
            }

            if result.kind == "audio", let path = result.filePath {
                prepareAudio(url: URL(fileURLWithPath: path))
                if playWhenReadyOpID == opId { playAudioFromStart() }
            }
        } catch EngineError.canceled {
            return
        } catch {
            if activePreviewOpId == opId, previewTarget == target {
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
            let player = try makeAudioPlayer(url)
            player.delegate = self
            player.volume = audioVolume
            guard player.prepareToPlay() else {
                errorBanner = localized("Couldn’t play this audio file.")
                return
            }
            audioPlayer = player
            audioDuration = player.duration
            audioCurrentTime = 0
        } catch {
            errorBanner = localized("Couldn’t play this audio file.") + " " + error.localizedDescription
        }
    }

    private func playAudioFromStart() {
        guard let player = audioPlayer else { return }
        seekAudio(to: 0)
        if !player.isPlaying { toggleAudioPlayback() }
    }

    func toggleAudioPlayback() {
        guard let player = audioPlayer else { return }
        stopAudioTimer()
        if player.isPlaying {
            player.pause()
            audioCurrentTime = player.currentTime
            return
        }
        if player.currentTime >= player.duration { player.currentTime = 0 }
        guard player.play() else {
            errorBanner = localized("Couldn’t play this audio file.")
            return
        }
        isPlayingAudio = true
        audioTimer = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self, self.isPlayingAudio, let p = self.audioPlayer else { return }
                self.audioCurrentTime = p.currentTime
            }
        }
    }

    func seekAudio(to time: TimeInterval) {
        guard let player = audioPlayer else { return }
        player.currentTime = min(max(0, time), player.duration)
        audioCurrentTime = player.currentTime
    }

    private func stopAudioTimer() {
        audioTimer?.invalidate()
        audioTimer = nil
        isPlayingAudio = false
    }

    func stopAudio() {
        stopAudioTimer()
        audioPlayer?.delegate = nil
        audioPlayer?.stop()
        audioPlayer = nil
        audioCurrentTime = 0
        audioDuration = 0
    }

    nonisolated func audioPlayerDidFinishPlaying(_ player: AVAudioPlayer, successfully flag: Bool) {
        Task { @MainActor [weak self, weak player] in
            guard let self, let player, self.audioPlayer === player, !player.isPlaying else { return }
            self.stopAudioTimer()
            player.currentTime = 0
            self.audioCurrentTime = 0
            if !flag { self.errorBanner = localized("Couldn’t play this audio file.") }
        }
    }

    nonisolated func audioPlayerDecodeErrorDidOccur(_ player: AVAudioPlayer, error: Error?) {
        audioPlayerDidFinishPlaying(player, successfully: false)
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
            if !selectedEntries.isEmpty {
                NSWorkspace.shared.activateFileViewerSelecting(selectedEntries.map { URL(fileURLWithPath: $0.name) })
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
            params["entries"] = selectedEntries.filter {
                !conversionOnly || $0.supportsConversion(audio: convertAudio != "original")
            }.map(\.id)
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
        let isAudio = ["WAV", "OGG"].contains(targetFormat.uppercased())
        let targets = selectedEntries.filter { $0.supportsConversion(audio: isAudio) }
        let excluded = selectedEntries.count - targets.count
        var result = ConversionSummary(skipped: excluded)
        guard !targets.isEmpty, !navigating, activeOpId == nil else {
            return ConversionSummary(skipped: selectedEntries.count)
        }
        errorBanner = nil
        cancelBatch = false
        defer { statusMessage = result.message }
        let ext = targetFormat.lowercased() == "jpeg" ? "jpg" : targetFormat.lowercased()

        // If inside a virtual archive, extract with conversion directly!
        if listing?.isVirtual == true {
            if let summary = await runExtract(
                outputDirectory: outputDirectory,
                scope: .selected,
                convertImage: isAudio ? "original" : targetFormat.uppercased(),
                convertAudio: isAudio ? targetFormat.uppercased() : "original",
                preserveStructure: false,
                overwrite: false, conversionOnly: true
            ) {
                result = ConversionSummary(converted: summary.converted, failed: summary.failed,
                                           skipped: summary.skipped + excluded, canceled: summary.canceled,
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

    func refreshSettings() async throws {
        engineSettings = try await client.call(method: "get_settings")
    }

    func updateSetting(name: String, value: String) async throws {
        let reply: [String: Bool] = try await client.call(method: "set_setting", params: ["name": name, "value": value])
        guard reply["updated"] == true else {
            throw EngineError.rpcFailed(code: "unknown_setting",
                message: String(format: localized("Unknown setting “%@”."), name))
        }
        if let idx = engineSettings.firstIndex(where: { $0.name == name }) {
            engineSettings[idx].value = value
        }
    }
}
