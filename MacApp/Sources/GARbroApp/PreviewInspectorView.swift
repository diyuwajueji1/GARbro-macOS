// SPDX-License-Identifier: GPL-2.0-only
import AppKit
import SwiftUI

struct PreviewInspectorView: View {
    @Bindable var vm: AppViewModel

    var body: some View {
        VStack(spacing: 0) {
            if let item = vm.focusedEntry, !item.isDirectory {
                header(item)
                Divider()
                if vm.isPreviewLoading && vm.currentPreview == nil {
                    ProgressView("Loading Preview…").controlSize(.small).frame(maxHeight: .infinity)
                } else if let preview = vm.currentPreview {
                    content(preview)
                    Divider()
                    details(item, preview)
                } else { Spacer() }
            } else {
                summary
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(nsColor: .windowBackgroundColor))
    }

    private func header(_ item: EntryItem) -> some View {
        HStack(spacing: 8) {
            Image(systemName: item.sfSymbol).foregroundStyle(.secondary)
            Text(item.displayName).fontWeight(.medium).lineLimit(1).truncationMode(.middle)
                .help(item.name).textSelection(.enabled)
            Spacer()
            if vm.previewImage != nil {
                Button("Copy Image") { vm.copyPreviewImageToClipboard() }.help("Copy Image (⇧⌘C)")
            }
            if let preview = vm.currentPreview, preview.filePath != nil {
                Button(preview.kind == "image" ? localized("Save PNG…") : localized("Save WAV…")) {
                    vm.savePreviewAs()
                }
            }
        }
        .controlSize(.small).padding(.horizontal, 12).frame(height: 33)
    }

    @ViewBuilder private func content(_ preview: PreviewResult) -> some View {
        switch preview.kind {
        case "image":
            if let image = vm.previewImage {
                ImageCanvas(image: image, pixels: CGSize(width: CGFloat(preview.width ?? 0),
                                                       height: CGFloat(preview.height ?? 0)))
                    .id(preview.name)
            } else {
                Text("Couldn’t display this image.").frame(maxHeight: .infinity)
            }
        case "audio":
            player
        case "text", "binary":
            HStack(spacing: 10) {
                Picker("View", selection: $vm.showHexView) {
                    Text("Text").tag(false)
                    Text("Hex").tag(true)
                }.pickerStyle(.segmented).labelsHidden().fixedSize()
                if !vm.showHexView {
                    ViewThatFits(in: .horizontal) {
                        encodingPicker.fixedSize()
                        encodingPicker.labelsHidden()
                    }.frame(maxWidth: 225)
                    .onChange(of: vm.selectedEncoding) { _, _ in vm.reloadPreviewEncoding() }
                }
                Spacer(minLength: 0)
            }.controlSize(.small).padding(.horizontal, 12).frame(height: 32)
            Divider()
            NativeMonospaceTextView(text: preview.contents(hex: vm.showHexView))
                .id(vm.showHexView)
        default:
            VStack(spacing: 8) {
                Text("Preview Unavailable").font(.headline)
                if let error = preview.error { Text(error).textSelection(.enabled).foregroundStyle(.secondary) }
            }.padding().frame(maxHeight: .infinity)
        }
    }

    private var encodingPicker: some View {
        Picker("Encoding", selection: $vm.selectedEncoding) {
            ForEach(TextEncodingOption.allCases) { enc in
                Text(localized(enc.label)).tag(enc)
            }
        }.help("Encoding")
    }

    private func details(_ item: EntryItem, _ preview: PreviewResult) -> some View {
        var info = [String]()
        if let tag = preview.formatTag, !tag.isEmpty { info.append(tag) }
        if let w = preview.width, let h = preview.height { info.append("\(w) × \(h)") }
        let bits = preview.bpp ?? Int(preview.bitsPerSample ?? 0)
        if bits > 0 { info.append("\(bits)-bit") }
        if let x = preview.offsetX, let y = preview.offsetY, x != 0 || y != 0 { info.append("(\(x), \(y))") }
        if let rate = preview.sampleRate { info.append("\(rate) Hz") }
        if let channels = preview.channels { info.append("\(channels) ch") }
        if let rate = preview.bitrate, rate > 0 { info.append("\(rate / 1000) kbps") }
        if !vm.showHexView, let encoding = preview.encoding { info.append(encoding.uppercased()) }
        info.append(item.formattedSize)
        if item.isPacked, item.unpackedSize > 0, item.unpackedSize != item.size {
            info.append("→ " + ByteCountFormatter.string(fromByteCount: Int64(item.unpackedSize), countStyle: .file))
        }
        if vm.listing?.isVirtual == true { info.append(item.formattedOffset) }
        let description = info.joined(separator: "   ")
        return HStack(spacing: 8) {
            Text(description).lineLimit(1).help(description).textSelection(.enabled)
            Spacer(minLength: 0)
            if vm.showHexView && preview.size > 16384 {
                Text("First 16 KiB").fixedSize()
            } else if preview.truncated == true {
                Text("First 512 KiB").fixedSize()
            }
        }
        .font(.callout.monospacedDigit()).foregroundStyle(.secondary)
        .padding(.horizontal, 12).frame(height: 27)
    }

    private var summary: some View {
        let items = vm.selectedEntries
        let folder = vm.focusedEntry
        let archive = vm.listing?.isVirtual == true
        return VStack(spacing: 10) {
            if let folder {
                Image(systemName: folder.sfSymbol).font(.system(size: 38)).foregroundStyle(.tint)
                Text(folder.isParent ? localized("Enclosing Folder") : folder.displayName)
                    .lineLimit(2).truncationMode(.middle).font(.headline)
                Button("Open") { Task { await vm.enterEntry(folder) } }
            } else if items.count > 1 {
                Image(systemName: "doc.on.doc").font(.largeTitle).foregroundStyle(.secondary)
                Text("\(items.count) selected").font(.headline)
                let names = items.prefix(4).map(\.displayName)
                Text(names.joined(separator: "\n") + (items.count > 4 ? "\n…" : ""))
                    .multilineTextAlignment(.center).foregroundStyle(.secondary).lineLimit(5)
                HStack {
                    if archive {
                        Button("Extract Selection…") { Task { await vm.requestExtract() } }
                    } else {
                        Button("Create Archive…") { vm.showingCreateArchiveSheet = true }.disabled(!vm.canCreate)
                    }
                    Button("Convert…") { vm.showingConvertSheet = true }.disabled(!vm.canConvert)
                }
            } else if let listing = vm.listing {
                if archive {
                    Image(systemName: "archivebox").font(.largeTitle).foregroundStyle(.secondary)
                    Text(listing.breadcrumbs.last?.label ?? "").font(.headline)
                    if let description = listing.archiveDescription {
                        Text(description).foregroundStyle(.secondary)
                    }
                    Button(vm.isFiltering ? localized("Extract Filtered Files…") : localized("Extract All…")) {
                        Task { await vm.requestExtract() }
                    }.disabled(!vm.canExtract)
                } else {
                    Image(systemName: "archivebox").font(.largeTitle).foregroundStyle(.secondary)
                    Button("Open Archive or Folder…") { vm.presentOpenPanel() }.disabled(!vm.canBrowse)
                    Text("You can also drop an archive here.").foregroundStyle(.secondary)
                }
                Text("Select a file to preview it.").foregroundStyle(.secondary)
            }
        }
        .padding(24).multilineTextAlignment(.center)
    }

    private var player: some View {
        VStack(spacing: 16) {
            Image(systemName: "waveform").font(.system(size: 44)).foregroundStyle(.secondary)
            VStack(spacing: 4) {
                Slider(value: Binding(get: { vm.audioCurrentTime }, set: vm.seekAudio),
                       in: 0...max(0.01, vm.audioDuration)).accessibilityLabel("Position")
                HStack {
                    Text(duration(vm.audioCurrentTime))
                    Spacer()
                    Text(duration(vm.audioDuration))
                }.font(.callout.monospacedDigit())
            }
            HStack(spacing: 24) {
                Button { vm.seekAudio(to: 0) } label: { Label("Restart", systemImage: "backward.end.fill") }
                Button { vm.toggleAudioPlayback() } label: {
                    Label(vm.isPlayingAudio ? localized("Pause") : localized("Play"),
                          systemImage: vm.isPlayingAudio ? "pause.circle.fill" : "play.circle.fill")
                        .font(.system(size: 44))
                }.keyboardShortcut(.space, modifiers: .option)
                Button {
                    vm.seekAudio(to: 0)
                    if vm.isPlayingAudio { vm.toggleAudioPlayback() }
                } label: { Label("Stop", systemImage: "stop.fill") }
            }.labelStyle(.iconOnly).font(.title3).buttonStyle(.borderless)
            HStack {
                Image(systemName: "speaker.fill")
                Slider(value: $vm.audioVolume, in: 0...1).frame(width: 145).accessibilityLabel("Volume")
                Image(systemName: "speaker.wave.3.fill")
            }.foregroundStyle(.secondary).controlSize(.small)
        }.frame(maxWidth: 390, maxHeight: .infinity).padding(24).disabled(vm.audioDuration <= 0)
    }

    private func duration(_ seconds: TimeInterval) -> String {
        guard seconds.isFinite, seconds >= 0 else { return "0:00" }
        return String(format: "%d:%02d.%d", Int(seconds) / 60, Int(seconds) % 60, Int(seconds * 10) % 10)
    }
}

private struct ImageCanvas: View {
    let image: NSImage
    let pixels: CGSize
    @Environment(\.displayScale) private var displayScale
    @AppStorage("imageBackground") private var background = "Checker"
    @ViewState private var scale: CGFloat?
    @ViewState private var initialScale: CGFloat?

    var body: some View {
        GeometryReader { frame in
            let w = max(1, pixels.width > 0 ? pixels.width / displayScale : image.size.width)
            let h = max(1, pixels.height > 0 ? pixels.height / displayScale : image.size.height)
            let fit = max(0.001, min((frame.size.width - 16) / w, (frame.size.height - 50) / h))
            let zoom = scale ?? fit
            VStack(spacing: 0) {
                HStack(spacing: 8) {
                    Picker("Background", selection: $background) {
                        Text("Checker").tag("Checker")
                        Text("Light").tag("Light")
                        Text("Dark").tag("Dark")
                    }.labelsHidden().fixedSize()
                    Spacer(minLength: 0)
                    if frame.size.width < 410 {
                        Button { scale = nil } label: {
                            Label("Fit", systemImage: "arrow.up.left.and.arrow.down.right").labelStyle(.iconOnly)
                        }.disabled(scale == nil).help("Fit")
                    } else {
                        Button("Fit") { scale = nil }.disabled(scale == nil)
                    }
                    Button("100%") { scale = 1 }.disabled(scale == 1)
                    Button { scale = max(min(fit, 0.01), zoom / 1.25) } label: {
                        Label("Zoom Out", systemImage: "minus.magnifyingglass").labelStyle(.iconOnly)
                    }.buttonStyle(.borderless)
                    Text(Double(zoom).formatted(.percent.precision(.fractionLength(0))))
                        .monospacedDigit().frame(minWidth: 40)
                    Button { scale = min(max(16, fit), zoom * 1.25) } label: {
                        Label("Zoom In", systemImage: "plus.magnifyingglass").labelStyle(.iconOnly)
                    }.buttonStyle(.borderless)
                }.padding(.horizontal, 10).controlSize(.small).frame(height: 33)
                Divider()
                ScrollView([.horizontal, .vertical]) {
                    Image(nsImage: image).resizable().interpolation(zoom >= 2 ? .none : .high)
                        .frame(width: w * zoom, height: h * zoom)
                        .frame(minWidth: frame.size.width, minHeight: max(1, frame.size.height - 34))
                }
                .background {
                    if background == "Checker" { CheckerboardView() }
                    else { Color(white: background == "Light" ? 0.94 : 0.12) }
                }
                .gesture(MagnifyGesture().onChanged { value in
                    if initialScale == nil { initialScale = zoom }
                    scale = min(max(16, fit), max(min(fit, 0.01), (initialScale ?? zoom) * value.magnification))
                }.onEnded { _ in initialScale = nil })
            }
        }
    }
}

struct CheckerboardView: View {
    var tileSize: CGFloat = 10

    var body: some View {
        Canvas { ctx, size in
            let light = Color(white: 0.85)
            let dark = Color(white: 0.72)
            ctx.fill(Path(CGRect(origin: .zero, size: size)), with: .color(light))
            let cols = Int(ceil(size.width / tileSize))
            let rows = Int(ceil(size.height / tileSize))
            for r in 0..<rows {
                for c in 0..<cols where (r + c) % 2 == 1 {
                    let rect = CGRect(x: CGFloat(c) * tileSize, y: CGFloat(r) * tileSize, width: tileSize, height: tileSize)
                    ctx.fill(Path(rect), with: .color(dark))
                }
            }
        }
    }
}

/// AppKit NSTextView wrapper for high-performance large script & hex viewing with native macOS Find (Cmd+F)
struct NativeMonospaceTextView: NSViewRepresentable {
    let text: String

    func makeNSView(context: Context) -> NSScrollView {
        let scrollView = NSScrollView()
        scrollView.hasVerticalScroller = true
        scrollView.hasHorizontalScroller = true
        scrollView.autohidesScrollers = true
        scrollView.borderType = .noBorder

        let textView = NSTextView()
        textView.isEditable = false
        textView.isSelectable = true
        textView.usesFindBar = true
        textView.isRichText = false
        textView.font = NSFont.monospacedSystemFont(ofSize: 12, weight: .regular)
        textView.textColor = .labelColor
        textView.backgroundColor = .textBackgroundColor
        textView.textContainerInset = NSSize(width: 8, height: 8)
        textView.isHorizontallyResizable = true
        textView.isVerticallyResizable = true
        textView.autoresizingMask = [.width]
        textView.textContainer?.widthTracksTextView = false
        textView.textContainer?.containerSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        textView.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)

        scrollView.documentView = textView
        return scrollView
    }

    func updateNSView(_ scrollView: NSScrollView, context: Context) {
        if let textView = scrollView.documentView as? NSTextView, textView.string != text {
            // An encoding change keeps this text view alive. Stay near the same line.
            let origin = scrollView.contentView.bounds.origin
            textView.string = text
            textView.setSelectedRange(NSRange(location: 0, length: 0))
            scrollView.contentView.scroll(to: origin)
            scrollView.reflectScrolledClipView(scrollView.contentView)
        }
    }
}
