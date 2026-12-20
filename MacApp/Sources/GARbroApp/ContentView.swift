// GARbro-macOS - Main 3-pane Finder-inspired native macOS workspace
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct ContentView: View {
    @Bindable var vm: AppViewModel
    @ViewState private var isDropTargeted = false

    var body: some View {
        NavigationSplitView {
            sidebarView
                .navigationSplitViewColumnWidth(min: 190, ideal: 225, max: 290)
        } detail: {
            HSplitView {
                browserPane
                    .frame(minWidth: 420, maxWidth: .infinity, maxHeight: .infinity)

                if vm.showInspector {
                    PreviewInspectorView(vm: vm)
                        .frame(minWidth: 300, idealWidth: 400, maxWidth: 680, maxHeight: .infinity)
                }
            }
        }
        .toolbar {
            ToolbarItemGroup(placement: .navigation) {
                Button { Task { await vm.goBack() } } label: {
                    Image(systemName: "chevron.left")
                }
                .disabled(!vm.canGoBack)
                .help("Back (⌘[)")

                Button { Task { await vm.goForward() } } label: {
                    Image(systemName: "chevron.right")
                }
                .disabled(!vm.canGoForward)
                .help("Forward (⌘])")

                Button { Task { await vm.goUp() } } label: {
                    Image(systemName: "arrow.up")
                }
                .disabled(!vm.isEngineReady)
                .help("Enclosing Folder / Parent Archive (⌘↑)")
            }

            ToolbarItemGroup(placement: .primaryAction) {
                Button { vm.presentOpenPanel() } label: {
                    Label("Open", systemImage: "folder.badge.plus")
                }
                .help("Open Archive or Folder (⌘O)")

                Button { vm.showingExtractSheet = true } label: {
                    Label("Extract", systemImage: "tray.and.arrow.down")
                }
                .disabled(!(vm.listing?.isVirtual ?? false))
                .help("Extract Archive or Selected Files (⌘E)")

                Button { vm.showingConvertSheet = true } label: {
                    Label("Convert", systemImage: "arrow.triangle.2.circlepath")
                }
                .disabled(vm.selectedEntries.filter { !$0.isDirectory }.isEmpty)
                .help("Convert Selected Images or Audio")

                Button { vm.showingCreateArchiveSheet = true } label: {
                    Label("Create", systemImage: "shippingbox")
                }
                .disabled(!vm.isEngineReady)
                .help("Create / Repack Archive")

                Button { vm.showingFormatsSheet = true } label: {
                    Label("Formats", systemImage: "list.bullet.rectangle")
                }
                .help("Supported Formats & Settings")

                Button {
                    vm.showInspector.toggle()
                    if vm.showInspector { vm.selectionDidChange() }
                } label: {
                    Label("Preview", systemImage: "sidebar.right")
                }
                .help("Toggle Preview Inspector")
            }
        }
        .searchable(text: $vm.searchText, placement: .toolbar, prompt: "Filter entries")
        .onDrop(of: [UTType.fileURL], isTargeted: $isDropTargeted) { providers in
            handleDrop(providers: providers)
        }
        .overlay {
            if isDropTargeted {
                RoundedRectangle(cornerRadius: 12)
                    .strokeBorder(Color.accentColor, style: StrokeStyle(lineWidth: 3, dash: [8]))
                    .background(Color.accentColor.opacity(0.08))
                    .padding(8)
                    .allowsHitTesting(false)
            }
        }
        .sheet(item: $vm.activeParameterPrompt) { prompt in
            ParameterPromptSheet(prompt: prompt) { accepted, vals in
                vm.respondToParameterPrompt(accepted: accepted, values: vals)
            }
        }
        .sheet(isPresented: $vm.showingExtractSheet) {
            ExtractSheet(vm: vm)
        }
        .sheet(isPresented: $vm.showingConvertSheet) {
            ConvertMediaSheet(vm: vm)
        }
        .sheet(isPresented: $vm.showingCreateArchiveSheet) {
            CreateArchiveSheet(vm: vm)
        }
        .sheet(isPresented: $vm.showingFormatsSheet) {
            FormatCatalogSheet(vm: vm)
        }
    }

    // MARK: - Sidebar

    private var sidebarView: some View {
        List {
            Section("Locations") {
                sidebarLocation("Home", symbol: "house", path: FileManager.default.homeDirectoryForCurrentUser.path)
                sidebarLocation("Desktop", symbol: "menubar.dock.rectangle", path: FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Desktop").path)
                sidebarLocation("Downloads", symbol: "arrow.down.circle", path: FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Downloads").path)
                sidebarLocation("Documents", symbol: "doc", path: FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Documents").path)
            }

            if !vm.recentPaths.isEmpty {
                Section("Recent") {
                    ForEach(vm.recentPaths, id: \.self) { path in
                        let url = URL(fileURLWithPath: path)
                        let isDir = (try? url.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) ?? false
                        Button {
                            Task { await vm.openPath(path) }
                        } label: {
                            Label(url.lastPathComponent, systemImage: isDir ? "folder" : "archivebox")
                                .lineLimit(1)
                                .truncationMode(.middle)
                        }
                        .buttonStyle(.plain)
                        .help(path)
                    }
                }
            }

            if let listing = vm.listing, listing.isVirtual {
                Section("Current Archive") {
                    VStack(alignment: .leading, spacing: 4) {
                        HStack {
                            Image(systemName: "archivebox.fill").foregroundStyle(.tint)
                            Text(listing.archiveTag ?? "Archive").font(.headline)
                        }
                        if let desc = listing.archiveDescription, !desc.isEmpty {
                            Text(desc).font(.caption).foregroundStyle(.secondary)
                        }
                        Text("\(listing.entries.count) items in view")
                            .font(.caption2)
                            .foregroundStyle(.tertiary)
                    }
                    .padding(.vertical, 2)
                }
            }

            Section("Engine") {
                if let s = vm.engineStatus {
                    VStack(alignment: .leading, spacing: 3) {
                        Text("\(s.totalFormats) formats loaded")
                            .font(.caption.weight(.medium))
                        Text("Arc \(s.archiveFormats) · Img \(s.imageFormats) · Aud \(s.audioFormats)")
                            .font(.caption2)
                            .foregroundStyle(.secondary)
                        Text(s.schemeLoaded ? "Formats.dat v\(s.schemeVersion)" : "Scheme DB not loaded")
                            .font(.caption2)
                            .foregroundStyle(s.schemeLoaded ? .green : .orange)
                    }
                    .padding(.vertical, 2)
                } else {
                    ProgressView().controlSize(.small)
                }
            }
        }
        .listStyle(.sidebar)
    }

    private func sidebarLocation(_ title: String, symbol: String, path: String) -> some View {
        Button {
            Task { await vm.openPath(path, recordRecent: false) }
        } label: {
            Label(title, systemImage: symbol)
        }
        .buttonStyle(.plain)
    }

    // MARK: - Main Browser Pane

    private var browserPane: some View {
        VStack(spacing: 0) {
            // Breadcrumb + Type Filter Bar
            HStack(spacing: 8) {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 4) {
                        if let crumbs = vm.listing?.breadcrumbs {
                            ForEach(Array(crumbs.enumerated()), id: \.element.id) { idx, crumb in
                                if idx > 0 {
                                    Image(systemName: "chevron.right")
                                        .font(.caption2)
                                        .foregroundStyle(.tertiary)
                                }
                                Button {
                                    Task { await vm.jumpToBreadcrumb(crumb) }
                                } label: {
                                    HStack(spacing: 3) {
                                        Image(systemName: crumb.isVirtual ? "archivebox.fill" : "folder.fill")
                                            .font(.caption2)
                                            .foregroundStyle(crumb.isVirtual ? Color.accentColor : Color.secondary)
                                        Text(crumb.label)
                                            .font(.caption.weight(idx == crumbs.count - 1 ? .semibold : .regular))
                                    }
                                    .padding(.horizontal, 6)
                                    .padding(.vertical, 3)
                                    .background(crumb.isVirtual ? Color.accentColor.opacity(0.12) : Color.secondary.opacity(0.08), in: RoundedRectangle(cornerRadius: 5))
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }
                }

                Spacer(minLength: 8)

                Picker("Filter", selection: $vm.typeFilter) {
                    ForEach(EntryTypeFilter.allCases) { f in
                        Text(f.rawValue).tag(f)
                    }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 280)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(.bar)

            if let err = vm.errorBanner {
                HStack(spacing: 8) {
                    Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.yellow)
                    Text(err).font(.caption).lineLimit(2)
                    Spacer()
                    Button { vm.errorBanner = nil } label: {
                        Image(systemName: "xmark")
                    }
                    .buttonStyle(.borderless)
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 6)
                .background(Color.red.opacity(0.12))
            }

            Divider()

            // Sortable Multi-Column macOS Table
            Table(vm.filteredEntries, selection: $vm.selectedEntryIDs, sortOrder: $vm.sortOrder) {
                TableColumn("Name", value: \.displayName) { entry in
                    HStack(spacing: 6) {
                        Image(systemName: entry.sfSymbol)
                            .foregroundStyle(iconColor(for: entry))
                            .frame(width: 16)
                        Text(entry.displayName)
                            .lineLimit(1)
                            .truncationMode(.middle)
                    }
                }
                .width(min: 180, ideal: 260)

                TableColumn("Type", value: \.typeDisplay) { entry in
                    Text(entry.typeDisplay)
                        .foregroundStyle(.secondary)
                }
                .width(min: 75, ideal: 100, max: 130)

                TableColumn("Size", value: \.size) { entry in
                    Text(entry.formattedSize)
                        .font(.body.monospacedDigit())
                        .foregroundStyle(.secondary)
                }
                .width(min: 70, ideal: 88, max: 110)

                TableColumn("Offset", value: \.offset) { entry in
                    Text(entry.formattedOffset)
                        .font(.caption.monospaced())
                        .foregroundStyle(.tertiary)
                }
                .width(min: 80, ideal: 95, max: 115)
            }
            .contextMenu(forSelectionType: EntryItem.ID.self) { ids in
                if let firstID = ids.first,
                   let entry = vm.listing?.entries.first(where: { $0.id == firstID }) {
                    Button("Open / Enter") {
                        Task { await vm.enterEntry(entry) }
                    }
                }
                if vm.listing?.isVirtual == true {
                    Button("Extract Selected…") {
                        vm.selectedEntryIDs = ids
                        vm.showingExtractSheet = true
                    }
                }
                if !ids.isEmpty {
                    Button("Convert Selected…") {
                        vm.selectedEntryIDs = ids
                        vm.showingConvertSheet = true
                    }
                }
                Divider()
                Button("Reveal in Finder") {
                    vm.revealCurrentInFinder()
                }
            } primaryAction: { ids in
                if let firstID = ids.first,
                   let entry = vm.listing?.entries.first(where: { $0.id == firstID }) {
                    Task { await vm.enterEntry(entry) }
                }
            }
            .onChange(of: vm.selectedEntryIDs) { _, _ in
                vm.selectionDidChange()
            }

            Divider()

            // Status / Progress Footer
            HStack(spacing: 10) {
                if let prog = vm.activeProgress {
                    ProgressView(value: prog.fraction)
                        .frame(width: 140)
                    Text(prog.message)
                        .font(.caption)
                        .lineLimit(1)
                        .truncationMode(.middle)
                    Spacer()
                    Button("Cancel") { vm.cancelActiveOperation() }
                        .controlSize(.small)
                } else {
                    Text(vm.statusMessage)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                    Spacer()
                    Text("\(vm.filteredEntries.count) shown · \(vm.selectedEntryIDs.count) selected")
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(.tertiary)
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 5)
            .background(.bar)
        }
    }

    private func iconColor(for entry: EntryItem) -> Color {
        if entry.isDirectory { return .accentColor }
        switch entry.type.lowercased() {
        case "image": return .purple
        case "audio": return .pink
        case "script": return .orange
        case "archive": return .blue
        default: return .secondary
        }
    }

    private func handleDrop(providers: [NSItemProvider]) -> Bool {
        guard let provider = providers.first(where: { $0.hasItemConformingToTypeIdentifier(UTType.fileURL.identifier) }) else {
            return false
        }
        provider.loadItem(forTypeIdentifier: UTType.fileURL.identifier, options: nil) { item, _ in
            var droppedURL: URL?
            if let data = item as? Data {
                droppedURL = URL(dataRepresentation: data, relativeTo: nil)
            } else if let url = item as? URL {
                droppedURL = url
            }
            if let url = droppedURL {
                Task { @MainActor in
                    await vm.openPath(url.path)
                }
            }
        }
        return true
    }
}
