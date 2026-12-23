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
        try await enter("inner.zip")
        let nested = vm.listing?.location
        try check(nested?.count == 3, "Inner archive")
        await vm.goBack()
        try check(vm.listing?.location == images, "Back from nested archive")
        await vm.goForward()
        try check(vm.listing?.location == nested, "Forward to nested archive")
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
        vm.selectedEntryIDs = ["hello.wav"]
        try check(vm.suggestedConversion == "WAV", "Audio default")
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
        vm.resetFilters()
        vm.selectedEntryIDs = ["data.bin"]
        if let binary = vm.primarySelectedEntry { await vm.loadPreview(for: binary) }
        try check(vm.currentPreview?.kind == "binary" && vm.showHexView &&
                  vm.currentPreview?.contents(hex: false) != vm.currentPreview?.contents(hex: true),
                  "Text and hexadecimal data are distinct")
        vm.showInspector = false
        vm.selectionDidChange()
        try check(vm.currentPreview == nil, "Closing preview discards stale content")
        vm.showInspector = true
        await vm.submitLocation("sub")
        try check(vm.listing?.location.last == "sub", "Open child by name")
        await vm.submitLocation("..")
        try check(vm.listing?.location.last == "" && vm.primarySelectedEntry?.displayName == "sub",
                  "Select child on return")
        print("  [PASS] Browser masks, parent row, filters, extraction scope and preview modes")

        await vm.openPath(root + "/dialog.zip", recordRecent: false)
        vm.selectedEntryIDs = ["dialog.ks"]
        try check(vm.primarySelectedEntry != nil, "Select script")
        if let entry = vm.primarySelectedEntry { await vm.loadPreview(for: entry) }
        try check(vm.currentPreview?.textContent?.utf8.count == 8192 && vm.currentPreview?.truncated == false,
                  "Read entire compressed script")
        let conversion = await vm.runConvertSelected(outputDirectory: root + "/bad", targetFormat: "PNG")
        try check(conversion.converted == 0 && conversion.failed == 1, "Cannot convert script into image")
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
        print("  [PASS] Swift navigation, history, script preview, conversion and failed-open recovery")
    }
}
