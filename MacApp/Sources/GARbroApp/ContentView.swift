// SPDX-License-Identifier: GPL-2.0-only
import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct ContentView: View {
    @Bindable var vm: AppViewModel
    @ViewState private var isDropTargeted = false
    @ViewState private var path = ""
    @FocusState private var focus: Field?
    @SceneStorage("browserColumns") private var columns: TableColumnCustomization<EntryItem>
    private enum Field { case path, search, list }

    var body: some View {
        VStack(spacing: 0) {
            navigationBar
            Divider()
            if let error = vm.errorBanner {
                HStack(alignment: .firstTextBaseline) {
                    Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                    Text(error).textSelection(.enabled).lineLimit(3).help(error)
                    Spacer()
                    Button("Dismiss") { vm.errorBanner = nil }
                }
                .controlSize(.small)
                .padding(.horizontal, 12).padding(.vertical, 7)
                Divider()
            }
            HSplitView {
                browser
                    .frame(minWidth: 398, idealWidth: 450, maxWidth: .infinity, maxHeight: .infinity)
                if vm.showInspector {
                    PreviewInspectorView(vm: vm)
                        .frame(minWidth: 340, idealWidth: 660, maxWidth: .infinity, maxHeight: .infinity)
                }
            }
            Divider()
            statusBar
        }
        .navigationTitle(vm.listing?.breadcrumbs.last?.label ?? "GARbro")
        .toolbar { actions }
        .onDrop(of: [UTType.fileURL], isTargeted: $isDropTargeted, perform: handleDrop)
        .overlay {
            if isDropTargeted {
                Rectangle().strokeBorder(Color.accentColor, lineWidth: 3).allowsHitTesting(false)
            }
        }
        .sheet(item: $vm.activeParameterPrompt) { prompt in
            ParameterPromptSheet(prompt: prompt) { accepted, values in
                vm.respondToParameterPrompt(accepted: accepted, values: values)
            }.interactiveDismissDisabled()
        }
        .sheet(isPresented: $vm.showingExtractSheet) { ExtractSheet(vm: vm) }
        .sheet(isPresented: $vm.showingConvertSheet) { ConvertMediaSheet(vm: vm) }
        .sheet(isPresented: $vm.showingCreateArchiveSheet, onDismiss: {
            Task { await vm.refreshCreatedArchive() }
        }) { CreateArchiveSheet(vm: vm) }
        .sheet(isPresented: $vm.showingFormatsSheet) { FormatCatalogSheet(vm: vm) }
        .sheet(isPresented: $vm.showingArchiveSearch) { ArchiveSearchSheet(vm: vm) }
        .sheet(isPresented: $vm.showingMaskSheet) { MaskSheet(vm: vm) }
        .onChange(of: vm.listing?.sessionId) { _, _ in
            vm.editLocation = false
            focus = .list
        }
        .onChange(of: vm.canBrowse) { _, ready in
            if ready { vm.openPendingItem() }
        }
        .onChange(of: vm.previewTarget) { _, _ in vm.selectionDidChange() }
        .onChange(of: vm.focusFilter) { _, _ in focus = .search }
        .onChange(of: vm.editLocation) { _, editing in
            if editing {
                path = vm.listing?.currentPath ?? ""
            } else if focus == .path { focus = .list }
        }
        .onChange(of: focus) { previous, target in
            if previous == .path && target != .path { vm.editLocation = false }
        }
    }

    @ToolbarContentBuilder
    private var actions: some ToolbarContent {
        ToolbarItemGroup(placement: .primaryAction) {
            Button { vm.presentOpenPanel() } label: {
                Label("Open", systemImage: "folder").labelStyle(.titleAndIcon)
            }.disabled(!vm.canBrowse).help("Open Archive or Folder… (⌘O)")
            Button { vm.showingCreateArchiveSheet = true } label: {
                Label("Create", systemImage: "shippingbox").labelStyle(.titleAndIcon)
            }.disabled(!vm.canCreate).keyboardShortcut(KeyEquivalent("\u{F706}"), modifiers: [])
                .help("Create Archive… (F3)")
            Button { Task { await vm.requestExtract() } } label: {
                Label("Extract", systemImage: "tray.and.arrow.down").labelStyle(.titleAndIcon)
            }.disabled(!vm.canExtract).keyboardShortcut(KeyEquivalent("\u{F707}"), modifiers: [])
                .help("Extract… (F4)")
            Button { vm.showingConvertSheet = true } label: {
                Label("Convert", systemImage: "arrow.triangle.2.circlepath").labelStyle(.titleAndIcon)
            }.disabled(!vm.canConvert).keyboardShortcut(KeyEquivalent("\u{F709}"), modifiers: [])
                .help("Convert Selected… (F6)")
        }
        ToolbarItem {
            Toggle(isOn: $vm.showInspector) { Label("Preview", systemImage: "sidebar.right") }
                .help("Show or Hide Preview (⌥⌘P)")
        }
        ToolbarItem {
            Button { vm.showingFormatsSheet = true } label: {
                Label("Formats & Settings", systemImage: "gearshape")
            }.disabled(!vm.canBrowse).help("Formats & Settings… (⌘,)")
        }
    }

    private var navigationBar: some View {
        HStack(spacing: 10) {
            Group {
                Button { Task { await vm.goBack() } } label: {
                    Label("Back", systemImage: "chevron.left")
                }.disabled(!vm.canGoBack).help("Back (⌘[)")
                Button { Task { await vm.goForward() } } label: {
                    Label("Forward", systemImage: "chevron.right")
                }.disabled(!vm.canGoForward).help("Forward (⌘])")
                Button { Task { await vm.goUp() } } label: {
                    Label("Up", systemImage: "arrow.up")
                }.disabled(!vm.canGoUp).help("Enclosing Folder (⌘↑)")
            }
            .buttonStyle(.borderless).labelStyle(.iconOnly)
            Menu {
                let home = FileManager.default.homeDirectoryForCurrentUser
                ForEach(["Home", "Desktop", "Downloads", "Documents"], id: \.self) { name in
                    Button(localized(name)) {
                        let url = name == "Home" ? home : home.appendingPathComponent(name)
                        Task { await vm.openPath(url.path, recordRecent: false) }
                    }
                }
                if !vm.recentPaths.isEmpty {
                    Divider()
                    RecentItems(vm: vm)
                }
            } label: {
                Label("Locations", systemImage: "folder").labelStyle(.iconOnly)
            }
            .fixedSize().help("Locations and Recent Items")
            if vm.editLocation {
                TextField("Path", text: $path)
                    .focused($focus, equals: .path)
                    .task {
                        // Transfer focus after SwiftUI installs the field in the key window.
                        await Task.yield()
                        guard !Task.isCancelled, vm.editLocation else { return }
                        focus = .path
                    }
                    .textFieldStyle(.roundedBorder)
                    .onSubmit {
                        let target = path
                        vm.editLocation = false
                        Task {
                            await vm.submitLocation(target)
                            if !vm.editLocation { focus = .list }
                        }
                    }
                    .onExitCommand { vm.editLocation = false }
            } else {
                pathBar
            }
            Button { Task { await vm.refresh() } } label: {
                Label("Refresh", systemImage: "arrow.clockwise").labelStyle(.iconOnly)
            }
            .buttonStyle(.borderless).help("Refresh (F5)")
            .keyboardShortcut(KeyEquivalent("\u{F708}"), modifiers: [])
            Divider().frame(height: 16)
            HStack(spacing: 5) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Filter by name", text: $vm.searchText)
                    .textFieldStyle(.plain).focused($focus, equals: .search)
                    .onExitCommand { vm.searchText = ""; focus = .list }
                    .onSubmit { focus = .list }
                if !vm.searchText.isEmpty {
                    Button { vm.searchText = "" } label: {
                        Label("Clear Search", systemImage: "xmark.circle.fill").labelStyle(.iconOnly)
                    }.buttonStyle(.borderless)
                }
            }
            .padding(.horizontal, 7).frame(width: 166, height: 24)
            .background(.background, in: RoundedRectangle(cornerRadius: 5))
            .overlay(RoundedRectangle(cornerRadius: 5).strokeBorder(
                focus == .search ? Color.accentColor : Color(nsColor: .separatorColor)))
            Picker("File Type", selection: $vm.typeFilter) {
                ForEach(EntryTypeFilter.allCases) { type in
                    Text(localized(type.rawValue)).tag(type)
                }
            }.labelsHidden().frame(width: 104)
        }

        .padding(.vertical, 7).padding(.horizontal, 12)
        .background(.bar)
        .disabled(!vm.canBrowse)
    }

    private var pathBar: some View {
        HStack(spacing: 5) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 5) {
                    if let listing = vm.listing {
                        ForEach(listing.breadcrumbs) { crumb in
                            let archive = crumb.isVirtual && crumb.depth < listing.location.count
                            if crumb.depth > 0 {
                                Image(systemName: "chevron.right").font(.caption2).foregroundStyle(.secondary)
                            }
                            Button {
                                if crumb == listing.breadcrumbs.last { vm.editLocation = true }
                                else { Task { await vm.jumpToBreadcrumb(crumb) } }
                            } label: {
                                Label(crumb.label, systemImage: archive ? "archivebox" : "folder")
                                    .fontWeight(crumb == listing.breadcrumbs.last ? .medium : .regular)
                            }
                            .buttonStyle(.plain).help(crumb.path)
                        }
                    }
                }.fixedSize()
            }
            .defaultScrollAnchor(.trailing)
            .environment(\.layoutDirection, .leftToRight)
            Button { vm.editLocation = true } label: {
                Label("Edit Path", systemImage: "pencil").labelStyle(.iconOnly)
            }.buttonStyle(.borderless).help("Edit Path (⌘L)")
        }
        .padding(.horizontal, 7).frame(height: 24)
        .background(.background, in: RoundedRectangle(cornerRadius: 5))
        .overlay(RoundedRectangle(cornerRadius: 5).strokeBorder(Color(nsColor: .separatorColor)))
        .help(vm.listing?.currentPath ?? "")
    }

    private var browser: some View {
        ScrollViewReader { proxy in
            Table(vm.tableRows, selection: $vm.selectedEntryIDs, sortOrder: $vm.sortOrder,
                  columnCustomization: $columns) {
                TableColumn("Name", value: \.displayName) { item in
                    HStack(spacing: 6) {
                        Image(systemName: item.sfSymbol)
                            .foregroundStyle(item.isDirectory ? Color.accentColor : Color.secondary)
                            .frame(width: 16).accessibilityHidden(true)
                        Text(item.displayName).lineLimit(1).truncationMode(.middle)
                    }
                    .help(item.isParent ? localized("Enclosing Folder") : item.name)
                }.width(min: 115, ideal: 235).customizationID("name")
                TableColumn("Type", value: \.typeDisplay) { item in
                    Text(item.typeDisplay).lineLimit(1).help(item.typeDisplay)
                }.width(min: 72, ideal: 104, max: 160).customizationID("type")
                TableColumn("Size", value: \.size) { item in
                    Text(item.isDirectory ? "" : item.formattedSize)
                        .monospacedDigit().frame(maxWidth: .infinity, alignment: .trailing)
                }.width(min: 76, ideal: 90, max: 130).customizationID("size")
                TableColumn("Offset", value: \.offset) { item in
                    Text(item.formattedOffset).font(.callout.monospaced()).help(item.formattedOffset)
                }.width(100).defaultVisibility(.hidden).customizationID("offset")
            }
            .alternatingRowBackgrounds(.enabled)
            .focused($focus, equals: .list)
            .contextMenu(forSelectionType: String.self) { ids in
                contextActions(ids)
            } primaryAction: { ids in
                if ids.count == 1, let entry = vm.tableRows.first(where: { ids.contains($0.id) }) {
                    Task { await vm.enterEntry(entry) }
                }
            }
            .onKeyPress(keys: [.return]) { press in
                guard press.modifiers.isEmpty, let item = vm.focusedEntry else { return .ignored }
                Task { await vm.enterEntry(item) }
                return .handled
            }
            .onKeyPress(.space) {
                let index = vm.tableRows.firstIndex { vm.selectedEntryIDs.contains($0.id) } ?? -1
                if let next = vm.tableRows.dropFirst(index + 1).first(where: { !$0.isParent }) {
                    vm.selectedEntryIDs = [next.id]
                    proxy.scrollTo(next.id)
                }
                return .handled
            }
            .onDeleteCommand {
                if vm.canGoBack { Task { await vm.goBack() } }
            }
            .onKeyPress(keys: [.leftArrow, .rightArrow]) { key in
                guard key.modifiers == .option else { return .ignored }
                if key.key == .leftArrow { Task { await vm.goBack() } }
                else { Task { await vm.goForward() } }
                return .handled
            }
            .onKeyPress("+") { vm.showingMaskSheet = true; return .handled }
            .onChange(of: vm.selectedEntryIDs) { _, ids in
                if ids.count == 1, let id = ids.first { proxy.scrollTo(id) }
            }
            .onChange(of: vm.listing?.sessionId) { _, _ in
                if let first = vm.selectedEntries.first { proxy.scrollTo(first.id) }
            }
            .disabled(!vm.canBrowse)
            .overlay {
                if vm.navigating || (vm.listing == nil && vm.errorBanner == nil) {
                    ProgressView().controlSize(.small)
                } else if vm.filteredEntries.isEmpty && vm.isFiltering {
                    VStack(spacing: 10) {
                        Text("No matching files").font(.headline)
                        Button("Clear Filters") { vm.resetFilters() }
                    }
                } else if vm.filteredEntries.isEmpty, vm.listing != nil {
                    Text("This folder is empty.").foregroundStyle(.secondary)
                }
            }
        }
    }

    @ViewBuilder private func contextActions(_ ids: Set<String>) -> some View {
        let items = vm.filteredEntries.filter { ids.contains($0.id) }
        if ids.count == 1, let entry = vm.tableRows.first(where: { ids.contains($0.id) }) {
            Button("Open") { Task { await vm.enterEntry(entry) } }
        }
        if vm.listing?.isVirtual == false {
            Button("Create Archive…") {
                vm.selectedEntryIDs = ids
                vm.showingCreateArchiveSheet = true
            }.disabled(!vm.canCreate)
        }
        if vm.listing?.isVirtual == true || (items.count == 1 && items[0].canOpenAsArchive) {
            Button("Extract…") {
                vm.selectedEntryIDs = ids
                Task { await vm.requestExtract() }
            }.disabled(ids == [EntryItem.parent.id] || (ids.isEmpty && vm.isFiltering && vm.visibleFileIDs.isEmpty))
        }
        if items.contains(where: \.canConvertMedia) {
            Button("Convert Selected…") {
                vm.selectedEntryIDs = ids
                vm.showingConvertSheet = true
            }
        }
        Divider()
        Button("Select by Mask…") { vm.showingMaskSheet = true }
        if !items.isEmpty { Button("Copy Names") { vm.copyNames(ids) } }
        Button("Reveal in Finder") {
            vm.selectedEntryIDs = ids
            vm.revealCurrentInFinder()
        }
        Button("Refresh") { Task { await vm.refresh() } }
    }

    private var statusBar: some View {
        HStack(spacing: 12) {
            if let listing = vm.listing {
                if let tag = listing.archiveTag {
                    Label(tag, systemImage: "archivebox").help(listing.archiveDescription ?? tag)
                    Divider().frame(height: 12)
                }
                if vm.isFiltering {
                    Text("\(vm.filteredEntries.count) of \(listing.entries.count) shown")
                    Button("Clear Filters") { vm.resetFilters() }.buttonStyle(.link)
                } else {
                    if listing.entries.count == 1 { Text("1 item") }
                    else { Text("\(listing.entries.count) items") }
                }
                if !vm.selectedEntries.isEmpty {
                    Divider().frame(height: 12)
                    Text("\(vm.selectedEntries.count) selected")
                    let files = vm.selectedEntries.filter { !$0.isDirectory }
                    if !files.isEmpty && files.count == vm.selectedEntries.count {
                        Text(ByteCountFormatter.string(fromByteCount: files.reduce(0) { $0 + Int64($1.size) }, countStyle: .file))
                    }
                }
            }
            Spacer()
            if vm.engineStatus?.schemeLoaded == false {
                Label("Formats.dat unavailable", systemImage: "exclamationmark.triangle")
            }
            Text(vm.statusMessage).lineLimit(1).truncationMode(.middle).help(vm.statusMessage)
        }
        .font(.callout.monospacedDigit()).foregroundStyle(.secondary)
        .padding(.horizontal, 12).frame(height: 27).background(.bar)
    }

    private func handleDrop(providers: [NSItemProvider]) -> Bool {
        guard vm.canBrowse, let provider = providers.first else { return false }
        provider.loadItem(forTypeIdentifier: UTType.fileURL.identifier, options: nil) { item, _ in
            let url = (item as? URL) ?? (item as? Data).flatMap { URL(dataRepresentation: $0, relativeTo: nil) }
            if let url, url.isFileURL {
                Task { @MainActor in vm.handleExternalOpen(url: url) }
            }
        }
        return true
    }
}

struct RecentItems: View {
    let vm: AppViewModel

    var body: some View {
        ForEach(vm.recentPaths, id: \.self) { path in
            Button((path as NSString).abbreviatingWithTildeInPath) {
                Task { await vm.openPath(path) }
            }
        }
        Divider()
        Button("Clear Menu") { vm.clearRecent() }
    }
}

struct MaskSheet: View {
    @Bindable var vm: AppViewModel
    @Environment(\.dismiss) private var dismiss
    @ViewState private var mask = "*.*"
    @FocusState private var editing: Bool

    var body: some View {
        let matches = vm.matches(mask: mask)
        VStack(alignment: .leading, spacing: 12) {
            Text("Select by Mask").font(.headline)
            HStack {
                TextField("File name pattern", text: $mask).focused($editing).onSubmit(applyMask)
                Menu("Extensions") {
                    ForEach(vm.availableMasks, id: \.self) { pattern in
                        Button(pattern) { mask = pattern }
                    }
                }.fixedSize()
            }
            Text("Use * for any characters and ? for one character. For example, *.png")
                .font(.callout).foregroundStyle(.secondary)
            HStack {
                if matches.count == 1 { Text("1 match") }
                else { Text("\(matches.count) matches").monospacedDigit() }
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Add to Selection", action: applyMask)
                    .keyboardShortcut(.defaultAction).disabled(matches.isEmpty)
            }
        }.padding(20).frame(width: 420).onAppear { editing = true }
    }

    private func applyMask() {
        // A default keyboard action can outlive the body that installed it.
        // Always resolve the live field value, not the initial *.* match list.
        if vm.addSelection(matching: mask) { dismiss() }
    }
}
