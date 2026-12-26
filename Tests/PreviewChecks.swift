// SPDX-License-Identifier: GPL-2.0-only
import AVFoundation
import Darwin
import Foundation

// No output device is opened by these overrides.
private final class SilentPlayer: AVAudioPlayer {
    private(set) var starts = 0
    private var mockPlaying = false
    override var isPlaying: Bool { mockPlaying }
    override var duration: TimeInterval { 10 }
    private var position: TimeInterval = 0
    override var currentTime: TimeInterval {
        get { position }
        set { position = newValue }
    }
    override func prepareToPlay() -> Bool { true }
    override func play() -> Bool { starts += 1; mockPlaying = true; return true }
    override func pause() { mockPlaying = false }
    override func stop() { mockPlaying = false }
}

@main
struct PreviewChecks {
    // The fixture counts real RPC requests. A superseded file waits for cancellation,
    // then sends both a late prompt and a stale result.
    static func serve() throws {
        func send(_ message: [String: Any]) throws {
            var data = try JSONSerialization.data(withJSONObject: message)
            data.append(10)
            FileHandle.standardOutput.write(data)
        }
        let status: [String: Any] = ["archiveFormats": 1, "imageFormats": 0, "audioFormats": 0,
            "scriptFormats": 1, "writableArchiveFormats": 0, "writableImageFormats": 0,
            "schemeVersion": 1, "schemeLoaded": true]
        try send(["type": "ready", "status": status])
        var previews = 0
        var delayedAudio: String?
        let delayedResult: [String: Any] = ["kind": "audio", "name": "late.wav", "size": 1, "filePath": "/fixture/late.wav"]
        let form: [String: Any] = ["formatTag": "TEST", "fields": [], "isCreation": false]
        while let line = readLine() {
            let request = try JSONSerialization.jsonObject(with: Data(line.utf8)) as! [String: Any]
            if request["type"] as? String == "shutdown" { return }
            guard let id = request["id"] as? String else { continue }
            let result: [String: Any]
            if request["method"] as? String == "releaseAudio", let pending = delayedAudio {
                delayedAudio = nil
                try send(["type": "response", "id": pending, "ok": true, "result": delayedResult])
                result = ["released": true]
            } else if request["type"] as? String == "cancel", id == delayedAudio {
                delayedAudio = nil
                result = delayedResult
            } else if request["type"] as? String == "cancel" {
                try send(["type": "parameters_request", "requestId": "stale", "opId": id, "form": form])
                result = ["kind": "text", "name": "old.txt", "size": 1]
            } else if request["method"] as? String == "navigate" {
                let entries: [[String: Any]] = ["old.txt", "new.txt", "song.wav", "late.wav"].map {
                    ["name": $0, "displayName": $0, "type": $0.hasSuffix(".wav") ? "audio" : "script",
                     "offset": 0, "size": 1, "unpackedSize": 1, "isPacked": false, "isDirectory": false,
                     "extension": ($0 as NSString).pathExtension]
                }
                result = ["currentPath": "/fixture", "location": ["/fixture"], "sessionId": "test",
                          "isVirtual": false, "breadcrumbs": [], "entries": entries]
            } else {
                let params = request["params"] as! [String: String]
                previews += 1
                if params["name"] == "old.txt" {
                    try send(["type": "parameters_request", "requestId": "active", "opId": id, "form": form])
                    continue
                }
                if params["name"] == "late.wav" {
                    delayedAudio = id
                    continue
                }
                if params["name"] == "song.wav" {
                    result = ["kind": "audio", "name": "song.wav", "size": 1, "filePath": "/fixture/song.wav"]
                } else {
                    result = ["kind": "text", "name": "new.txt", "textContent": "\(previews)",
                              "size": 1, "hexDump": "31", "encoding": params["encoding"]!]
                }
            }
            try send(["type": "response", "id": id, "ok": true, "result": result])
        }
    }

    static func checkParameterSubmission() throws {
        let data = Data(#"""
        {"formatTag":"DXA8","isCreation":false,"fields":[
            {"key":"title","label":"Preset","kind":"choice"},
            {"key":"password","label":"Password","kind":"password","enabledWhenEmptyKey":"title"}
        ]}
        """#.utf8)
        let decoded = try JSONDecoder().decode(ParameterFormDescriptor.self, from: data)
        for creation in [false, true] {
            let form = ParameterFormDescriptor(formatTag: decoded.formatTag, title: nil, notice: nil,
                                               isCreation: creation, fields: decoded.fields)
            let password = form.fields[1]
            var values = ["title": "", "password": "sample"]
            precondition(password.isEnabled(in: values) && form.submission(values) == values)
            values["title"] = "preset"
            precondition(!password.isEnabled(in: values) && form.submission(values) == ["title": "preset"])
            values["title"] = ""
            precondition(form.submission(values)["password"] == "sample")
        }
        print("  [PASS] Manual password and preset are mutually exclusive")
    }

    @MainActor static func main() async throws {
        if CommandLine.arguments.contains("--server") { return try serve() }
        try checkParameterSubmission()
        DispatchQueue.global().asyncAfter(deadline: .now() + 20) {
            print("PreviewChecks timed out")
            exit(1)
        }
        setenv("GARBRO_ENGINE_PATH", URL(fileURLWithPath: CommandLine.arguments[0]).path, 1)
        let vm = AppViewModel()
        _ = try await vm.client.start(timeout: 5)
        vm.isEngineReady = true
        defer { vm.shutdown() }
        await vm.openPath("/fixture", recordRecent: false)
        func waitUntil(_ condition: () -> Bool) async throws {
            for _ in 0..<500 {
                if condition() { return }
                try await Task.sleep(for: .milliseconds(10))
            }
            fatalError("Preview timed out")
        }
        func select(_ name: String) {
            vm.selectedEntryIDs = [name]
            vm.selectionDidChange()
        }

        select("old.txt")
        try await waitUntil { vm.activeParameterPrompt?.id == "active" }
        select("new.txt")
        select("old.txt")
        select("new.txt")
        try await waitUntil { !vm.isPreviewLoading }
        precondition(vm.currentPreview?.name == "new.txt" && vm.currentPreview?.textContent == "2")
        precondition(vm.activeParameterPrompt == nil && vm.canBrowse)

        vm.selectedEncoding = .utf8
        vm.reloadPreviewEncoding()
        precondition(vm.currentPreview?.textContent == "2")
        try await waitUntil { !vm.isPreviewLoading }
        precondition(vm.currentPreview?.encoding == "utf-8" && vm.currentPreview?.textContent == "3")
        vm.showInspector = false
        vm.selectionDidChange()
        precondition(vm.currentPreview == nil && vm.previewTarget == nil)

        // Eight silent mono PCM frames. No hardware playback is required.
        let data = Data(base64Encoded: "UklGRjQAAABXQVZFZm10IBAAAAABAAEAQB8AAIA+AAACABAAZGF0YRAAAAAAAAAAAAAAAAAAAAAAAAAA")!
        var players: [SilentPlayer] = []
        vm.makeAudioPlayer = { _ in
            let player = try SilentPlayer(data: data)
            players.append(player)
            return player
        }
        let song = vm.filteredEntries.first { $0.name == "song.wav" }!
        let late = vm.filteredEntries.first { $0.name == "late.wav" }!
        vm.showInspector = true
        select(song.id)
        try await waitUntil { !vm.isPreviewLoading }
        precondition(players.count == 1 && players[0].starts == 0)
        await vm.enterEntry(song)
        vm.seekAudio(to: 5)
        await vm.enterEntry(song)
        precondition(players.count == 1 && players[0].starts == 1 && players[0].currentTime == 0)

        // Hide the inspector during a pending open and reject the late response.
        let pending = Task { await vm.enterEntry(late) }
        try await waitUntil { vm.isPreviewLoading }
        vm.showInspector = false
        vm.selectionDidChange()
        await pending.value
        precondition(players.count == 1 && !players[0].isPlaying && vm.currentPreview == nil)

        await vm.enterEntry(song)
        vm.selectionDidChange()
        precondition(vm.showInspector && players.count == 2 && players[1].starts == 1)
        vm.seekAudio(to: 5)
        vm.audioPlayerDidFinishPlaying(players[0], successfully: true)
        try await Task.sleep(for: .milliseconds(65))
        precondition(vm.isPlayingAudio && vm.audioCurrentTime == 5)
        // Double-click while the selected file is still decoding. Reuse its in-flight preview.
        vm.selectedEntryIDs = [late.id]
        let decoding = Task { await vm.loadPreview(for: late) }
        try await waitUntil { vm.isPreviewLoading }
        await vm.enterEntry(late)
        await vm.enterEntry(late)
        let _: [String: Bool] = try await vm.client.call(method: "releaseAudio")
        await decoding.value
        precondition(players.count == 3 && !players[1].isPlaying && players[2].starts == 1)

        for navigate in [false, true] {
            select("new.txt")
            try await waitUntil { !vm.isPreviewLoading }
            let opening = Task { await vm.enterEntry(late) }
            try await waitUntil { vm.isPreviewLoading }
            if navigate { await vm.openPath("/elsewhere", recordRecent: false) }
            else { select("new.txt") }
            await opening.value
            precondition(players.count == 3 && !vm.isPlayingAudio)
        }
        print("  [PASS] Rapid selection, stale prompts, encoding, audio open and playback callbacks")
    }
}
