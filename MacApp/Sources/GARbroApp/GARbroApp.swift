// GARbro-macOS - Native SwiftUI + AppKit Application Entrypoint
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import AppKit
import SwiftUI

final class GARbroAppDelegate: NSObject, NSApplicationDelegate {
    var onOpenURLs: (([URL]) -> Void)?
    var onTerminate: (() -> Void)?

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        onOpenURLs?(urls)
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
        WindowGroup("GARbro") {
            ContentView(vm: vm)
                .frame(minWidth: 960, minHeight: 620)
                .task {
                    appDelegate.onOpenURLs = { urls in
                        if let first = urls.first {
                            Task { @MainActor in vm.handleExternalOpen(url: first) }
                        }
                    }
                    appDelegate.onTerminate = {
                        Task { @MainActor in vm.shutdown() }
                    }
                    // Handle archive/folder passed via command line arguments when launched from Finder/Terminal
                    let args = ProcessInfo.processInfo.arguments.dropFirst()
                    if let pathArg = args.first(where: { !$0.hasPrefix("-") && FileManager.default.fileExists(atPath: $0) }) {
                        vm.handleExternalOpen(url: URL(fileURLWithPath: pathArg))
                    }
                    await vm.bootstrap()
                }
        }
        .windowStyle(.titleBar)
        .defaultSize(width: 1220, height: 760)
        .commands {
            CommandGroup(replacing: .newItem) {
                Button("Open Archive or Folder…") { vm.presentOpenPanel() }
                    .keyboardShortcut("o", modifiers: .command)

                Button("Create Archive…") { vm.showingCreateArchiveSheet = true }
                    .keyboardShortcut("n", modifiers: [.command, .shift])

                Divider()

                Button("Extract…") { vm.showingExtractSheet = true }
                    .keyboardShortcut("e", modifiers: .command)
                    .disabled(!(vm.listing?.isVirtual ?? false))

                Button("Convert Selected…") { vm.showingConvertSheet = true }
                    .keyboardShortcut("k", modifiers: [.command, .shift])
                    .disabled(vm.selectedEntries.filter { !$0.isDirectory }.isEmpty)

                Divider()

                Button("Reveal in Finder") { vm.revealCurrentInFinder() }
                    .keyboardShortcut("r", modifiers: [.command, .shift])
            }

            CommandMenu("Navigate") {
                Button("Back") { Task { await vm.goBack() } }
                    .keyboardShortcut("[", modifiers: .command)
                    .disabled(!vm.canGoBack)

                Button("Forward") { Task { await vm.goForward() } }
                    .keyboardShortcut("]", modifiers: .command)
                    .disabled(!vm.canGoForward)

                Button("Enclosing Folder / Parent Archive") { Task { await vm.goUp() } }
                    .keyboardShortcut(.upArrow, modifiers: .command)
            }

            CommandGroup(after: .sidebar) {
                Button("Toggle Preview Inspector") {
                    vm.showInspector.toggle()
                    if vm.showInspector { vm.selectionDidChange() }
                }
                .keyboardShortcut("p", modifiers: [.command, .option])

                Button("Copy Previewed Image") { vm.copyPreviewImageToClipboard() }
                    .keyboardShortcut("c", modifiers: [.command, .shift])
                    .disabled(vm.previewImage == nil)

                Button("Supported Formats & Settings…") { vm.showingFormatsSheet = true }
                    .keyboardShortcut(",", modifiers: .command)
            }
        }
    }
}
