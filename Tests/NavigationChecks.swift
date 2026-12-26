// SPDX-License-Identifier: GPL-2.0-only
import Foundation

@main
struct NavigationChecks {
    @MainActor static func main() async throws {
        let root = CommandLine.arguments[1]
        let vm = AppViewModel()
        _ = try await vm.client.start()
        vm.isEngineReady = true
        defer { vm.shutdown() }

        func check(_ condition: Bool, _ step: String) throws {
            guard condition else {
                let path = vm.listing?.location ?? []
                throw NSError(domain: "Navigation", code: 1, userInfo: [
                    NSLocalizedDescriptionKey: "\(step) at \(path) — \(vm.errorBanner ?? "no error")"
                ])
            }
        }
        func enter(_ name: String) async throws {
            let entry = vm.listing?.entries.first { $0.displayName == name }
            try check(entry != nil, "Missing \(name)")
            if let entry { await vm.enterEntry(entry) }
            try check(vm.errorBanner == nil, "Entering \(name)")
        }

        await vm.openPath(root, recordRecent: false)
        try await enter("A")
        try check(vm.canGoBack, "Double-click must create a history entry")
        try await enter("B")
        await vm.goBack()
        try check(vm.listing?.location == [root + "/A"], "B → Back")
        await vm.goForward()
        try check(vm.listing?.location == [root + "/A/B"], "Forward")
        await vm.goBack()
        try await enter("C")
        try check(!vm.canGoForward, "New branch must discard forward history")
        await vm.goUp()
        await vm.goBack()
        try check(vm.listing?.location == [root + "/A/C"], "Back after Up")
        await vm.goForward()
        try await enter("box.zip")
        let archive = vm.listing?.location
        try await enter("images")
        let images = vm.listing?.location
        try check(archive != images && images?.last == "images", "Archive directory")
        vm.selectedEntryIDs = ["images/inner.zip"]
        try await enter("inner.zip")
        let nested = vm.listing?.location
        try check(nested?.count == 3, "Inner archive")
        vm.searchText = "inside"
        vm.selectedEntryIDs = ["inside.txt"]
        await vm.goBack()
        try check(vm.listing?.location == images && vm.primarySelectedEntry?.displayName == "inner.zip",
                  "Back must return to the previously selected archive")
        await vm.goForward()
        try check(vm.listing?.location == nested && vm.searchText == "inside" &&
                  vm.primarySelectedEntry?.name == "inside.txt", "Forward restores selection and filter")
        await vm.goUp()
        try check(vm.listing?.location == images, "Up from nested archive")
        if let crumb = vm.listing?.breadcrumbs.first(where: { $0.isVirtual }) {
            await vm.jumpToBreadcrumb(crumb)
        }
        try check(vm.listing?.location == archive, "Archive root breadcrumb")
        await vm.goBack()
        try check(vm.listing?.location == images, "Back after breadcrumb")
        await vm.openPath(root, recordRecent: false)
        await vm.goBack()
        try check(vm.listing?.location == images, "Restore subfolder after leaving archive")

        await vm.openPath(root + "/browser.zip", recordRecent: false)
        try check(vm.tableRows.first?.isParent == true && vm.filteredEntries.count == 6, "Parent is navigation only")
        vm.selectedEntryIDs = [EntryItem.parent.id]
        try check(vm.selectedEntries.isEmpty && !vm.canExtract, "Never extract the parent")
        try check(vm.matches(mask: "*.*").count == 6 && vm.matches(mask: "line?.ks").count == 1, "Classic masks")
        try check(vm.availableMasks == ["*.*", "*.bin", "*.ks", "*.wav"], "Current folder mask suggestions")
        vm.selectedEntryIDs = ["hello.wav"]
        try check(vm.addSelection(matching: "*.ks") &&
                  vm.selectedEntryIDs == ["hello.wav", "line.ks", "LINE2.KS"], "Append only current mask matches")
        try check(!vm.addSelection(matching: "*.missing") && vm.selectedEntryIDs.count == 3,
                  "Empty mask result never expands the selection")
        vm.selectedEntryIDs = ["hello.wav"]
        try check(vm.canConvert && vm.suggestedConversion == "WAV" &&
                  vm.primarySelectedEntry?.supportsConversion(audio: false) == false, "Audio offers only audio formats")
        vm.selectedEntryIDs = ["hello.wav", "line.ks"]
        try check(vm.suggestedConversion == "WAV", "Ignore scripts when choosing a conversion format")
        let mixed = await vm.runConvertSelected(outputDirectory: root + "/mixed-bad", targetFormat: "WAV")
        try check(mixed.skipped == 1 && mixed.failed == 1 && mixed.converted == 0,
                  "Skip scripts and report corrupt audio")
        vm.selectedEntryIDs = ["hello.wav"]
        vm.searchText = "line"
        try check(vm.selectedEntryIDs.isEmpty && vm.defaultScope == .filtered, "Remove invisible selection")
        try check(Set(vm.visibleFileIDs) == ["line.ks", "LINE2.KS"], "Filter by file name")
        vm.selectedEntryIDs = ["line.ks"]
        await vm.refresh()
        try check(vm.selectedEntryIDs == ["line.ks"] && vm.searchText == "line", "Refresh current selection")
        let one = await vm.runExtract(outputDirectory: root + "/one", scope: vm.defaultScope,
                                      convertImage: "original", convertAudio: "original",
                                      preserveStructure: true, overwrite: false)
        try check(one?.extracted == 1, "Extract selection within filter")
        vm.selectedEntryIDs = []
        let filtered = await vm.runExtract(outputDirectory: root + "/visible", scope: vm.defaultScope,
                                           convertImage: "original", convertAudio: "original",
                                           preserveStructure: true, overwrite: false)
        try check(filtered?.extracted == 2 && !FileManager.default.fileExists(atPath: root + "/visible/sub"),
                  "Filtered extraction excludes subfolders")
        vm.searchText = "absent"
        try check(!vm.canExtract && vm.tableRows.isEmpty, "Disable empty extraction")
        let empty = await vm.runExtract(outputDirectory: root + "/empty", scope: vm.defaultScope,
                                        convertImage: "original", convertAudio: "original",
                                        preserveStructure: true, overwrite: false)
        try check(empty?.extracted == 0 && !FileManager.default.fileExists(atPath: root + "/empty"),
                  "Empty filter never falls back to all")
        vm.resetFilters()
        vm.typeFilter = .audio
        try check(vm.visibleFileIDs == ["hello.wav"], "Type filter")
        vm.searchText = "hello"
        await vm.submitLocation("line.ks")
        try check(!vm.isFiltering && vm.tableRows.contains { $0.id == "line.ks" } &&
                  vm.primarySelectedEntry?.id == "line.ks" && vm.canExtract && vm.defaultScope == .selected,
                  "Opening a hidden file by name must target that file for extraction")

        let browser = vm.listing?.location
        vm.searchText = "data"
        vm.selectedEntryIDs = ["data.bin"]
        try await enter("data.bin")
        try check(vm.listing?.location == browser && vm.searchText == "data" && vm.visibleFileIDs == ["data.bin"] &&
                  vm.primarySelectedEntry?.id == "data.bin" && vm.canExtract && vm.defaultScope == .selected,
                  "An ordinary .bin must keep the filter and selection after an archive probe")
        // Opening a normal file schedules its preview independently of navigation.
        let deadline = ContinuousClock.now + .seconds(5)
        while vm.currentPreview == nil && ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(10))
        }
        try check(vm.currentPreview?.kind == "binary" && vm.showHexView &&
                  vm.currentPreview?.contents(hex: false) != vm.currentPreview?.contents(hex: true),
                  "Text and hexadecimal data are distinct")
        vm.showInspector = false
        vm.selectionDidChange()
        try check(vm.currentPreview == nil, "Closing preview discards stale content")
        vm.showInspector = true
        vm.resetFilters()
        await vm.submitLocation("sub")
        try check(vm.listing?.location.last == "sub", "Open child by name")
        await vm.submitLocation("..")
        try check(vm.listing?.location.last == "" && vm.primarySelectedEntry?.displayName == "sub",
                  "Select child on return")
        print("  [PASS] Browser masks, parent row, filters, extraction scope and preview modes")

        await vm.openPath(root + "/duplicates.zip", recordRecent: false)
        let scripts = vm.matches(mask: "*.ks")
        try check(scripts.count == 2 && Set(vm.visibleFileIDs).count == 6, "Distinct duplicate rows")
        vm.selectedEntryIDs = [scripts[1].id]
        await vm.loadPreview(for: scripts[1])
        try check(vm.currentPreview?.textContent == "second", "Preview second occurrence")
        let selected = await vm.runExtract(outputDirectory: root + "/picked", scope: .selected,
                                           convertImage: "original", convertAudio: "original",
                                           preserveStructure: true, overwrite: false)
        let text = try String(contentsOfFile: root + "/picked/same.ks", encoding: .utf8)
        try check(selected?.extracted == 1 && text == "second", "Extract only the previewed row")
        await vm.refresh()
        try check(vm.primarySelectedEntry?.displayName == scripts[1].displayName &&
                  vm.primarySelectedEntry?.id != scripts[1].id, "Reload duplicate using its new row key")
        await vm.openPath(root + "/rows.zip", recordRecent: false)
        await vm.goBack()
        try check(vm.primarySelectedEntry?.displayName == scripts[1].displayName,
                  "History restores the right occurrence, not a stale session key")
        await vm.goForward()
        try check(vm.visibleFileIDs.count == 2048, "Large listing")
        vm.selectedEntryIDs = Set(vm.visibleFileIDs.reversed().prefix(3))
        try check(vm.selectedEntries.map(\.id) == Array(vm.visibleFileIDs.suffix(3)), "Selection order")
        vm.selectedEntryIDs = Set(vm.visibleFileIDs)
        try check(vm.selectedEntries == vm.filteredEntries, "Select all rows")
        vm.searchText = "row-2047"
        try check(vm.primarySelectedEntry?.name == "row-2047.txt", "Filter after select all")
        print("  [PASS] Swift duplicate preview and extraction, selection order and filtering 2048 rows")

        await vm.openPath(root + "/dialog.zip", recordRecent: false)
        vm.selectedEntryIDs = ["dialog.ks"]
        try check(vm.primarySelectedEntry != nil, "Select script")
        if let entry = vm.primarySelectedEntry { await vm.loadPreview(for: entry) }
        try check(vm.currentPreview?.textContent?.utf8.count == 8192 && vm.currentPreview?.truncated == false,
                  "Read entire compressed script")
        let conversion = await vm.runConvertSelected(outputDirectory: root + "/bad", targetFormat: "PNG")
        try check(!vm.canConvert && conversion.converted == 0 && conversion.skipped == 1,
                  "Script conversion is unavailable and no file is written")
        try check(!FileManager.default.fileExists(atPath: root + "/bad/dialog.ks"), "No raw fallback")
        await vm.openPath(root + "/book.txt", recordRecent: false)
        try check(vm.errorBanner != nil && vm.listing?.isVirtual == false && vm.selectedEntryIDs.isEmpty,
                  "Failed open must resync listing")
        let summary = await vm.runExtract(outputDirectory: root + "/unrelated", scope: .directory,
                                          convertImage: "original", convertAudio: "original",
                                          preserveStructure: true, overwrite: false)
        try check(summary == nil && !FileManager.default.fileExists(atPath: root + "/unrelated"),
                  "Never extract the physical directory")
        await vm.openPath(root, recordRecent: false)
        await vm.refreshFormats()
        let form = await vm.fetchCreationForm(formatTag: "ZIP")
        try check(form?.formatTag == "ZIP", "ZIP creation options")
        let created = await vm.runCreateArchive(outputPath: root + "/created.zip", formatTag: "ZIP",
                                                 inputs: [root + "/book.txt"], options: [:])
        try check(created?.count == 1, "Create from selection")
        await vm.refreshCreatedArchive()
        try check(vm.primarySelectedEntry?.displayName == "created.zip", "Show and select new archive")
        await vm.requestExtract()
        try check(vm.showingExtractSheet && vm.listing?.archiveTag == "ZIP" && vm.defaultScope == .directory,
                  "Extract a selected archive from a physical directory")
        vm.showingExtractSheet = false
        await vm.goUp()
        try check(vm.primarySelectedEntry?.displayName == "created.zip", "Reselect archive after going up")
        await vm.openPath(root + "/A/box.zip", recordRecent: false)
        try await enter("images")
        guard let row = vm.listing?.entries.first(where: { $0.displayName == "a.txt" }) else {
            throw NSError(domain: "Missing search fixture", code: 1)
        }
        let archiveURL = URL(fileURLWithPath: root + "/A/box.zip")
        let date = try archiveURL.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate!
        let hit = ArchiveSearchHit(archive: "A/box.zip", format: "ZIP", name: row.name, type: row.type,
                                   modifiedUnixMs: Int64(date.timeIntervalSince1970 * 1000),
                                   index: 1, offset: row.offset, size: row.size)
        await vm.openPath(root, recordRecent: false)
        vm.searchText = "book"
        await vm.revealSearchHit(hit, in: root + "/A/box.zip")
        try check(vm.listing?.location == images && vm.primarySelectedEntry?.id == row.id && vm.canExtract,
                  "Search result opens the archive folder and selects its entry")
        await vm.goBack()
        try check(vm.listing?.location == [root] && vm.searchText == "book", "Search preserves browser history")
        try FileManager.default.setAttributes([.modificationDate: date.addingTimeInterval(5)], ofItemAtPath: archiveURL.path)
        await vm.revealSearchHit(hit, in: archiveURL.path)
        try check(vm.listing?.location == [root] && vm.errorBanner != nil && vm.searchText == "book",
                  "Stale search results leave the current folder and filter unchanged")
        print("  [PASS] Swift navigation, history, script preview, conversion and failed-open recovery")
    }
}
