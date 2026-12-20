// GARbro-macOS - Native macOS Preview Inspector (ImageIO/AppKit, AVFoundation, NSTextView)
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import AppKit
import SwiftUI

enum CanvasBackdrop: String, CaseIterable, Identifiable {
    case checker = "Checker"
    case dark = "Dark"
    case light = "Light"
    var id: String { rawValue }
}

struct PreviewInspectorView: View {
    @Bindable var vm: AppViewModel

    @ViewState private var zoomScale: CGFloat = 1.0
    @ViewState private var fitToView: Bool = true
    @ViewState private var backdrop: CanvasBackdrop = .checker

    var body: some View {
        VStack(spacing: 0) {
            if vm.isPreviewLoading {
                VStack(spacing: 10) {
                    ProgressView()
                    Text("Decoding preview…")
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let preview = vm.currentPreview {
                previewHeader(preview)
                Divider()
                switch preview.kind {
                case "image":
                    imagePreviewBody(preview)
                case "audio":
                    audioPreviewBody(preview)
                case "text", "binary":
                    textHexPreviewBody(preview)
                case "directory":
                    emptyState(symbol: "folder.fill", title: preview.name, subtitle: "Double-click to open folder")
                default:
                    emptyState(symbol: "exclamationmark.triangle", title: "Preview Unavailable", subtitle: preview.error ?? "Unsupported or encrypted entry")
                }
            } else {
                emptyState(
                    symbol: "eye",
                    title: "No Selection",
                    subtitle: "Select an image, audio clip, or script to preview before extracting."
                )
            }
        }
        .background(Color(nsColor: .windowBackgroundColor))
    }

    @ViewBuilder
    private func previewHeader(_ preview: PreviewResult) -> some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 2) {
                Text(URL(fileURLWithPath: preview.name.replacingOccurrences(of: "\\", with: "/")).lastPathComponent)
                    .font(.headline)
                    .lineLimit(1)
                    .truncationMode(.middle)
                HStack(spacing: 6) {
                    if let tag = preview.formatTag, !tag.isEmpty {
                        Text(tag)
                            .font(.caption2.weight(.semibold))
                            .padding(.horizontal, 5)
                            .padding(.vertical, 1)
                            .background(.quaternary, in: Capsule())
                    }
                    Text(ByteCountFormatter.string(fromByteCount: preview.size, countStyle: .file))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    if let w = preview.width, let h = preview.height {
                        Text("\(w) × \(h)")
                            .font(.caption.monospacedDigit())
                            .foregroundStyle(.secondary)
                    }
                    if let bpp = preview.bpp {
                        Text("\(bpp)-bit")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                    if let ox = preview.offsetX, let oy = preview.offsetY, (ox != 0 || oy != 0) {
                        Text("Offset (\(ox), \(oy))")
                            .font(.caption.monospacedDigit())
                            .foregroundStyle(.secondary)
                    }
                }
            }
            Spacer()
            if preview.kind == "image" {
                Button { vm.copyPreviewImageToClipboard() } label: {
                    Image(systemName: "doc.on.doc")
                }
                .help("Copy Image to Clipboard")
                .buttonStyle(.borderless)
            }
            if preview.filePath != nil {
                Button { vm.savePreviewAs() } label: {
                    Image(systemName: "square.and.arrow.down")
                }
                .help("Save Preview As…")
                .buttonStyle(.borderless)
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    @ViewBuilder
    private func imagePreviewBody(_ preview: PreviewResult) -> some View {
        VStack(spacing: 0) {
            // Controls bar
            HStack(spacing: 10) {
                Picker("Background", selection: $backdrop) {
                    ForEach(CanvasBackdrop.allCases) { mode in
                        Text(mode.rawValue).tag(mode)
                    }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 170)

                Spacer()

                Button {
                    fitToView = false
                    zoomScale = max(0.25, zoomScale / 1.25)
                } label: { Image(systemName: "minus.magnifyingglass") }
                .buttonStyle(.borderless)
                .help("Zoom Out")

                Button(fitToView ? "Fit" : "\(Int(zoomScale * 100))%") {
                    if fitToView {
                        fitToView = false
                        zoomScale = 1.0
                    } else {
                        fitToView = true
                    }
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .frame(minWidth: 52)

                Button {
                    fitToView = false
                    zoomScale = min(8.0, zoomScale * 1.25)
                } label: { Image(systemName: "plus.magnifyingglass") }
                .buttonStyle(.borderless)
                .help("Zoom In")
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(.bar)

            Divider()

            GeometryReader { geo in
                ZStack {
                    backdropView
                    if let img = vm.previewImage {
                        if fitToView {
                            Image(nsImage: img)
                                .resizable()
                                .interpolation(zoomScale > 2 ? .none : .high)
                                .aspectRatio(contentMode: .fit)
                                .frame(maxWidth: geo.size.width - 16, maxHeight: geo.size.height - 16)
                                .shadow(color: .black.opacity(0.15), radius: 3)
                        } else {
                            ScrollView([.horizontal, .vertical]) {
                                Image(nsImage: img)
                                    .resizable()
                                    .interpolation(zoomScale >= 2 ? .none : .high)
                                    .frame(
                                        width: max(1, img.size.width * zoomScale),
                                        height: max(1, img.size.height * zoomScale)
                                    )
                                    .padding(16)
                                    .frame(
                                        minWidth: geo.size.width,
                                        minHeight: geo.size.height,
                                        alignment: .center
                                    )
                            }
                        }
                    } else {
                        Text("Failed to render decoded image.")
                            .foregroundStyle(.secondary)
                    }
                }
                .gesture(
                    MagnificationGesture()
                        .onChanged { value in
                            fitToView = false
                            zoomScale = min(8.0, max(0.25, value))
                        }
                )
            }
        }
    }

    @ViewBuilder
    private var backdropView: some View {
        switch backdrop {
        case .checker:
            CheckerboardView()
        case .dark:
            Color(white: 0.12)
        case .light:
            Color(white: 0.94)
        }
    }

    @ViewBuilder
    private func audioPreviewBody(_ preview: PreviewResult) -> some View {
        VStack(spacing: 20) {
            Spacer()
            ZStack {
                RoundedRectangle(cornerRadius: 18, style: .continuous)
                    .fill(.quaternary)
                    .frame(width: 96, height: 96)
                Image(systemName: vm.isPlayingAudio ? "waveform" : "music.note")
                    .font(.system(size: 40))
                    .foregroundStyle(.tint)
                    .symbolEffect(.variableColor.iterative, isActive: vm.isPlayingAudio)
            }

            VStack(spacing: 4) {
                Text(URL(fileURLWithPath: preview.name.replacingOccurrences(of: "\\", with: "/")).lastPathComponent)
                    .font(.title3.weight(.medium))
                    .lineLimit(2)
                    .multilineTextAlignment(.center)
                HStack(spacing: 10) {
                    if let sr = preview.sampleRate {
                        Label("\(sr) Hz", systemImage: "dot.radiowaves.left.and.right")
                    }
                    if let ch = preview.channels {
                        Text(ch == 1 ? "Mono" : (ch == 2 ? "Stereo" : "\(ch) ch"))
                    }
                    if let bits = preview.bitsPerSample {
                        Text("\(bits)-bit")
                    }
                    if let br = preview.bitrate, br > 0 {
                        Text("\(br / 1000) kbps")
                    }
                }
                .font(.caption)
                .foregroundStyle(.secondary)
            }

            // Scrubber
            VStack(spacing: 4) {
                Slider(
                    value: Binding(
                        get: { vm.audioCurrentTime },
                        set: { vm.seekAudio(to: $0) }
                    ),
                    in: 0...max(0.01, vm.audioDuration)
                )
                HStack {
                    Text(formatDuration(vm.audioCurrentTime))
                    Spacer()
                    Text(formatDuration(vm.audioDuration))
                }
                .font(.caption.monospacedDigit())
                .foregroundStyle(.secondary)
            }
            .padding(.horizontal, 24)

            // Playback controls
            HStack(spacing: 20) {
                Button { vm.seekAudio(to: 0) } label: {
                    Image(systemName: "backward.end.fill").font(.title3)
                }
                .buttonStyle(.borderless)

                Button { vm.toggleAudioPlayback() } label: {
                    Image(systemName: vm.isPlayingAudio ? "pause.circle.fill" : "play.circle.fill")
                        .font(.system(size: 44))
                }
                .buttonStyle(.borderless)
                .keyboardShortcut(.space, modifiers: [])

                Button {
                    vm.seekAudio(to: 0)
                    if vm.isPlayingAudio { vm.toggleAudioPlayback() }
                } label: {
                    Image(systemName: "stop.fill").font(.title3)
                }
                .buttonStyle(.borderless)
            }

            // Volume
            HStack(spacing: 8) {
                Image(systemName: "speaker.fill").foregroundStyle(.secondary)
                Slider(value: $vm.audioVolume, in: 0...1)
                    .frame(width: 140)
                Image(systemName: "speaker.wave.3.fill").foregroundStyle(.secondary)
            }

            Spacer()
        }
        .padding()
    }

    @ViewBuilder
    private func textHexPreviewBody(_ preview: PreviewResult) -> some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                Picker("Mode", selection: $vm.showHexView) {
                    Text("Text").tag(false)
                    Text("Hex").tag(true)
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 110)

                if !vm.showHexView {
                    Picker("Encoding", selection: $vm.selectedEncoding) {
                        ForEach(TextEncodingOption.allCases) { enc in
                            Text(enc.label).tag(enc)
                        }
                    }
                    .labelsHidden()
                    .frame(maxWidth: 185)
                    .onChange(of: vm.selectedEncoding) { _, _ in
                        vm.reloadPreviewEncoding()
                    }
                }

                Spacer()
                if preview.truncated == true {
                    Text("Truncated preview")
                        .font(.caption2)
                        .foregroundStyle(.orange)
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(.bar)

            Divider()

            let displayString: String = {
                if vm.showHexView || preview.kind == "binary" && vm.showHexView {
                    return preview.hexDump ?? ""
                }
                if preview.kind == "binary" && !vm.showHexView {
                    return preview.hexDump ?? preview.textContent ?? ""
                }
                return preview.textContent ?? ""
            }()

            NativeMonospaceTextView(text: displayString)
        }
        .onAppear {
            vm.showHexView = (preview.kind == "binary")
        }
        .onChange(of: preview.name) { _, _ in
            vm.showHexView = (preview.kind == "binary")
        }
    }

    @ViewBuilder
    private func emptyState(symbol: String, title: String, subtitle: String) -> some View {
        VStack(spacing: 8) {
            Image(systemName: symbol)
                .font(.system(size: 34))
                .foregroundStyle(.tertiary)
            Text(title)
                .font(.headline)
                .foregroundStyle(.secondary)
            Text(subtitle)
                .font(.caption)
                .foregroundStyle(.tertiary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 240)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding()
    }

    private func formatDuration(_ seconds: TimeInterval) -> String {
        guard seconds.isFinite && seconds >= 0 else { return "0:00" }
        let mins = Int(seconds) / 60
        let secs = Int(seconds) % 60
        let tenths = Int((seconds - floor(seconds)) * 10)
        return String(format: "%d:%02d.%d", mins, secs, tenths)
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
            textView.string = text
            textView.scrollToBeginningOfDocument(nil)
        }
    }
}
