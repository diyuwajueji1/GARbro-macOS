// GARbro-macOS - Native SwiftUI + AppKit Application Entrypoint
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import AppKit
import SwiftUI

@MainActor
final class GARbroAppDelegate: NSObject, NSApplicationDelegate {
    // Finder can deliver an open event before SwiftUI creates the window.
    private var pendingURL: URL?
    private var onOpen: ((URL) -> Void)?
    var onTerminate: (() -> Void)?

    func bindOpenHandler(_ handler: @escaping (URL) -> Void) {
        onOpen = handler
        if let url = pendingURL {
            pendingURL = nil
            handler(url)
        }
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        guard let url = urls.first else { return }
        if let onOpen { onOpen(url) }
        else { pendingURL = url }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        return true
    }

    func applicationWillTerminate(_ notification: Notification) {
        onTerminate?()
    }
}

@main
struct GARbroMacApp: App {
    @NSApplicationDelegateAdaptor(GARbroAppDelegate.self) private var appDelegate
    @ViewState private var vm = AppViewModel()

    var body: some Scene {
        Window("GARbro", id: "main") {
            ContentView(vm: vm)
                .frame(minWidth: 820, minHeight: 510)
                .task {
                    appDelegate.onTerminate = { [vm] in vm.shutdown() }
                    // A Finder event takes precedence over a command-line path.
                    let args = ProcessInfo.processInfo.arguments.dropFirst()
                    if let pathArg = args.first(where: { !$0.hasPrefix("-") && FileManager.default.fileExists(atPath: $0) }) {
                        vm.handleExternalOpen(url: URL(fileURLWithPath: pathArg))
                    }
                    appDelegate.bindOpenHandler { [vm] in vm.handleExternalOpen(url: $0) }
                    await vm.bootstrap()
                }
        }
        .windowStyle(.titleBar)
        .defaultSize(width: 1130, height: 700)
        .commands {
            CommandGroup(replacing: .newItem) {
                Button("Open Archive or Folder…") { vm.presentOpenPanel() }
                    .keyboardShortcut("o", modifiers: .command)
                    .disabled(!vm.canBrowse)
                Menu("Open Recent") { RecentItems(vm: vm) }
                    .disabled(!vm.canBrowse || vm.recentPaths.isEmpty)
                Button("Open Selection") {
                    if let item = vm.focusedEntry { Task { await vm.enterEntry(item) } }
                }.keyboardShortcut(.downArrow, modifiers: .command)
                    .disabled(!vm.canBrowse || vm.focusedEntry == nil)

                Button("Create Archive…") { vm.showingCreateArchiveSheet = true }
                    .keyboardShortcut("n", modifiers: [.command, .shift])
                    .disabled(!vm.canCreate)

                Divider()

                Button("Extract…") { Task { await vm.requestExtract() } }
                    .keyboardShortcut("e", modifiers: .command)
                    .disabled(!vm.canExtract)

                Button("Convert Selected…") { vm.showingConvertSheet = true }
                    .keyboardShortcut("k", modifiers: [.command, .shift])
                    .disabled(!vm.canConvert)

                Divider()

                Button("Reveal in Finder") { vm.revealCurrentInFinder() }
                    .keyboardShortcut("r", modifiers: [.command, .shift])
            }

            CommandGroup(after: .pasteboard) {
                Button("Filter by Name") { vm.focusFilter.toggle() }
                    .keyboardShortcut("f", modifiers: [.command, .option])
                    .disabled(!vm.canBrowse)
                Button("Search Archives…") { vm.showingArchiveSearch = true }
                    .keyboardShortcut("f", modifiers: [.command, .shift])
                    .disabled(!vm.canBrowse)
                Button("Select by Mask…") { vm.showingMaskSheet = true }
                    .keyboardShortcut("m", modifiers: [.command, .shift])
                    .disabled(!vm.canBrowse)
                Button("Copy Names") { vm.copyNames(vm.selectedEntryIDs) }
                    .keyboardShortcut("c", modifiers: [.command, .option])
                    .disabled(vm.selectedEntries.isEmpty || !vm.canBrowse)
            }

            CommandMenu("Navigate") {
                Button("Edit Path") { vm.editLocation = true }
                    .keyboardShortcut("l", modifiers: .command)
                    .disabled(!vm.canBrowse)
                Button("Refresh") { Task { await vm.refresh() } }
                    .keyboardShortcut("r", modifiers: .command)
                    .disabled(!vm.canBrowse)
                Divider()
                Button("Back") { Task { await vm.goBack() } }
                    .keyboardShortcut("[", modifiers: .command)
                    .disabled(!vm.canBrowse || !vm.canGoBack)

                Button("Forward") { Task { await vm.goForward() } }
                    .keyboardShortcut("]", modifiers: .command)
                    .disabled(!vm.canBrowse || !vm.canGoForward)

                Button("Enclosing Folder") { Task { await vm.goUp() } }
                    .keyboardShortcut(.upArrow, modifiers: .command)
                    .disabled(!vm.canBrowse || !vm.canGoUp)
            }

            CommandGroup(after: .sidebar) {
                Button(vm.showInspector ? localized("Hide Preview") : localized("Show Preview")) {
                    vm.showInspector.toggle()
                }
                .keyboardShortcut("p", modifiers: [.command, .option])

                Button("Copy Previewed Image") { vm.copyPreviewImageToClipboard() }
                    .keyboardShortcut("c", modifiers: [.command, .shift])
                    .disabled(vm.previewImage == nil)

                Button("Formats & Settings…") { vm.showingFormatsSheet = true }
                    .keyboardShortcut(",", modifiers: .command)
                    .disabled(!vm.canBrowse)
            }
        }
    }
}
