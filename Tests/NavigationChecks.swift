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
        let summary = await vm.runExtract(outputDirectory: root + "/unrelated", onlySelected: false,
                                          convertImage: "original", convertAudio: "original",
                                          preserveStructure: true, overwrite: false)
        try check(summary == nil && !FileManager.default.fileExists(atPath: root + "/unrelated"),
                  "Never extract the physical directory")
        print("  [PASS] Swift navigation, history, script preview, conversion and failed-open recovery")
    }
}
