// SPDX-License-Identifier: GPL-2.0-only
import Darwin
import Foundation

// The test executable doubles as a small --server fixture. No bundled engine required.
@main
struct EngineClientChecks {
    static func serve(_ mode: String) {
        func send(_ line: String) {
            FileHandle.standardOutput.write(Data((line + "\n").utf8))
        }
        switch mode {
        case "exit": return
        case "timeout": sleep(5); return
        case "badReady": send(#"{"type":"ready","status":false}"#); sleep(5); return
        case "closedInput": close(STDIN_FILENO)
        default: break
        }
        send(#"{"type":"ready","status":{"archiveFormats":1,"imageFormats":0,"audioFormats":0,"scriptFormats":0,"writableArchiveFormats":0,"writableImageFormats":0,"schemeVersion":1,"schemeLoaded":true}}"#)
        if mode == "closedInput" { sleep(5); return }
        guard readLine() != nil else { return }
        switch mode {
        case "closedOutput": close(STDOUT_FILENO); sleep(5)
        case "pending": _ = readLine()
        case "success":
            send(#"{"type":"response","id":"one","ok":true,"result":{"ok":true}}"#)
            _ = readLine()
        default: return
        }
    }

    static func main() async throws {
        if CommandLine.arguments.contains("--server") {
            serve(ProcessInfo.processInfo.environment["GARBRO_TEST_MODE"] ?? "")
            return
        }
        // A regression in continuation handling must fail CI, not hang it indefinitely.
        DispatchQueue.global().asyncAfter(deadline: .now() + 20) {
            print("EngineClientChecks timed out")
            exit(1)
        }
        setenv("GARBRO_ENGINE_PATH", URL(fileURLWithPath: CommandLine.arguments[0]).path, 1)
        for mode in ["exit", "timeout", "badReady", "closedInput", "closedOutput", "pending", "success"] {
            setenv("GARBRO_TEST_MODE", mode, 1)
            let client = EngineClient()
            defer { client.stop() }
            do {
                _ = try await client.start(timeout: mode == "timeout" ? 0.2 : 3)
            } catch {
                switch (mode, error) {
                case ("exit", EngineError.rpcFailed), ("badReady", EngineError.decodingFailed),
                     ("timeout", EngineError.rpcFailed(code: "startup_timeout", message: _)):
                    continue
                default: throw error
                }
            }
            precondition(["closedInput", "closedOutput", "pending", "success"].contains(mode), mode)
            @Sendable func check(_ id: String) async -> Bool {
                do {
                    let reply: [String: Bool] = try await client.call(method: "test", requestId: id)
                    precondition(reply["ok"] == true)
                    return true
                } catch { return false }
            }
            let started = ContinuousClock.now
            if mode == "pending" {
                async let first = check("one")
                async let second = check("two")
                let results = await [first, second]
                precondition(results == [false, false])
            } else {
                let ok = await check("one")
                precondition(ok == (mode == "success"), mode)
            }
            if mode != "success" {
                let ok = await check("after_exit")
                precondition(!ok, mode)
                precondition(started.duration(to: .now) < .seconds(3), mode)
            }
        }
        print("  [PASS] Engine startup, timeouts, broken pipes, pending requests and normal response")
    }
}
