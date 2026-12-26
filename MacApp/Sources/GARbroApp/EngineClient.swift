// GARbro-macOS - Asynchronous, cancelable JSON-RPC client managing bundled garbro-cli --server
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import Darwin
import Foundation

enum EngineError: LocalizedError {
    case notRunning
    case engineExecutableNotFound(String)
    case rpcFailed(code: String, message: String)
    case decodingFailed(String)
    case canceled

    var errorDescription: String? {
        switch self {
        case .notRunning: return "GARbro engine process is not running."
        case .engineExecutableNotFound(let hint): return "GARbro engine executable not found (\(hint))."
        case .rpcFailed(_, let message): return message
        case .decodingFailed(let detail): return "Engine response parse error: \(detail)"
        case .canceled: return "Operation canceled."
        }
    }
}

final class EngineClient: @unchecked Sendable {
    private var process: Process?
    private var stdinHandle: FileHandle?
    private let writeQueue = DispatchQueue(label: "GARbro.engine.stdin")
    private let stateLock = NSLock()

    private var pending: [String: CheckedContinuation<Data, Error>] = [:]
    private var readyContinuation: CheckedContinuation<EngineStatus, Error>?
    private var terminalError: Error?

    var onProgress: (@Sendable (ProgressUpdate) -> Void)?
    var onParameterRequest: (@Sendable (ActiveParameterPrompt) -> Void)?
    var onEngineExit: (@Sendable (Int32, String) -> Void)?

    private var stderrBuffer = ""

    func start(timeout: TimeInterval = 30) async throws -> EngineStatus {
        let (execURL, args) = try locateEngineExecutable()

        let proc = Process()
        proc.executableURL = execURL
        proc.arguments = args + ["--server"]

        let inPipe = Pipe()
        let outPipe = Pipe()
        let errPipe = Pipe()
        proc.standardInput = inPipe
        proc.standardOutput = outPipe
        proc.standardError = errPipe

        // Pass clean UTF-8 environment; isolate self-contained engine from host DOTNET_ROOT
        var env = ProcessInfo.processInfo.environment
        env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
        env["LC_ALL"] = "en_US.UTF-8"
        if args.isEmpty {
            env.removeValue(forKey: "DOTNET_ROOT")
            env.removeValue(forKey: "DOTNET_ROOT_ARM64")
            env.removeValue(forKey: "DOTNET_MULTILEVEL_LOOKUP")
        }
        proc.environment = env

        // A child that closes stdin must produce a write error, not SIGPIPE in the app.
        let input = inPipe.fileHandleForWriting
        guard fcntl(input.fileDescriptor, F_SETNOSIGPIPE, 1) != -1 else {
            throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
        }

        // Drain stderr asynchronously for diagnostics without blocking
        errPipe.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            if data.isEmpty {
                handle.readabilityHandler = nil
                return
            }
            if let self, let text = String(data: data, encoding: .utf8) {
                self.stateLock.withLock {
                    self.stderrBuffer.append(contentsOf: text.prefix(8192 - self.stderrBuffer.count))
                }
            }
        }

        proc.terminationHandler = { [weak self] p in
            guard let self else { return }
            let errText = self.stateLock.withLock { self.stderrBuffer }
            self.finish(EngineError.rpcFailed(
                code: "engine_exited",
                message: "Engine exited with status \(p.terminationStatus). \(errText)"
            ))
            self.onEngineExit?(p.terminationStatus, errText)
        }

        // The waiter must exist before run() can trigger a termination callback.
        return try await withCheckedThrowingContinuation { cont in
            stateLock.lock()
            guard process == nil, terminalError == nil else {
                stateLock.unlock()
                cont.resume(throwing: EngineError.rpcFailed(code: "already_started", message: "Engine already started."))
                return
            }
            process = proc
            stdinHandle = input
            readyContinuation = cont
            stateLock.unlock()
            do {
                try proc.run()
            } catch {
                finish(error)
                return
            }
            let reader = outPipe.fileHandleForReading
            Thread.detachNewThread { [weak self] in self?.readLoop(handle: reader) }
            DispatchQueue.global().asyncAfter(deadline: .now() + timeout) { [weak self] in
                self?.finish(EngineError.rpcFailed(code: "startup_timeout", message: "Engine startup timed out."),
                             onlyIfStarting: true)
            }
        }
    }

    // Exit, EOF, timeout and broken pipes can race. Only one may resume each waiter.
    private func finish(_ error: Error, onlyIfStarting: Bool = false) {
        stateLock.lock()
        guard terminalError == nil, !onlyIfStarting || readyContinuation != nil else {
            stateLock.unlock()
            return
        }
        terminalError = error
        let startup = readyContinuation
        readyContinuation = nil
        let calls = pending
        pending.removeAll()
        let proc = process
        stdinHandle = nil
        stateLock.unlock()

        startup?.resume(throwing: error)
        for call in calls.values { call.resume(throwing: error) }
        if let proc, proc.isRunning {
            DispatchQueue.global().asyncAfter(deadline: .now() + 0.5) {
                if proc.isRunning { proc.terminate() }
            }
        }
    }

    func stop() {
        sendRawJSON(["type": "shutdown"])
        finish(EngineError.notRunning)
    }

    func cancelOperation(id: String) {
        sendRawJSON(["type": "cancel", "id": id])
    }

    func sendParameterResponse(requestId: String, accepted: Bool, values: [String: String]) {
        let payload: [String: Any] = [
            "type": "parameters_response",
            "requestId": requestId,
            "accepted": accepted,
            "values": values
        ]
        sendRawJSON(payload)
    }

    // The engine cancels older previews in arrival order. Enqueue on the
    // caller's main actor before suspending, then decode off the UI thread.
    @MainActor @discardableResult
    func call<T: Decodable & Sendable>(
        method: String,
        params: [String: Any] = [:],
        requestId: String = UUID().uuidString
    ) async throws -> T {
        let payload: [String: Any] = [
            "type": "request",
            "id": requestId,
            "method": method,
            "params": params
        ]

        let resultData: Data = try await withCheckedThrowingContinuation { cont in
            stateLock.lock()
            guard terminalError == nil, stdinHandle != nil, readyContinuation == nil else {
                let error = terminalError ?? EngineError.notRunning
                stateLock.unlock()
                cont.resume(throwing: error)
                return
            }
            guard pending[requestId] == nil else {
                stateLock.unlock()
                cont.resume(throwing: EngineError.rpcFailed(code: "duplicate_id", message: "Duplicate request ID."))
                return
            }
            pending[requestId] = cont
            stateLock.unlock()
            sendRawJSON(payload)
        }

        return try await decodeResponse(resultData)
    }

    private func decodeResponse<T: Decodable & Sendable>(_ resultData: Data) async throws -> T {
        do {
            let decoder = JSONDecoder()
            return try decoder.decode(T.self, from: resultData)
        } catch {
            let rawStr = String(data: resultData.prefix(400), encoding: .utf8) ?? "<binary>"
            throw EngineError.decodingFailed("\(error.localizedDescription) — payload: \(rawStr)")
        }
    }

    private func sendRawJSON(_ obj: [String: Any]) {
        guard let input = stateLock.withLock({ stdinHandle }) else { return }
        guard JSONSerialization.isValidJSONObject(obj),
              var bytes = try? JSONSerialization.data(withJSONObject: obj) else {
            finish(EngineError.rpcFailed(code: "invalid_request", message: "Could not encode engine request."))
            return
        }
        bytes.append(0x0A)
        // A full pipe must not block the main thread when canceling or quitting.
        writeQueue.async { [weak self, bytes] in
            do { try input.write(contentsOf: bytes) }
            catch { self?.finish(error) }
        }
    }

    private func readLoop(handle: FileHandle) {
        var buffer = Data()
        while true {
            let chunk = handle.availableData
            if chunk.isEmpty {
                finish(EngineError.rpcFailed(code: "engine_eof", message: "Engine closed its output stream."))
                return
            }
            // A directory listing can span hundreds of reads. Scan each byte only once.
            var start = chunk.startIndex
            while let newline = chunk[start...].firstIndex(of: 0x0A) {
                buffer.append(contentsOf: chunk[start..<newline])
                if !buffer.isEmpty {
                    handleLine(buffer)
                    buffer.removeAll(keepingCapacity: buffer.count <= 65_536)
                }
                start = chunk.index(after: newline)
            }
            buffer.append(contentsOf: chunk[start...])
        }
    }

    private func handleLine(_ data: Data) {
        guard let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let msgType = json["type"] as? String else {
            finish(EngineError.decodingFailed("Invalid engine message."))
            return
        }

        switch msgType {
        case "ready":
            struct Ready: Decodable { let status: EngineStatus }
            guard let ready = try? JSONDecoder().decode(Ready.self, from: data) else {
                finish(EngineError.decodingFailed("Invalid engine status."))
                return
            }
            stateLock.lock()
            let cont = readyContinuation
            readyContinuation = nil
            stateLock.unlock()
            cont?.resume(returning: ready.status)

        case "response":
            guard let id = json["id"] as? String else {
                finish(EngineError.decodingFailed("Missing response ID."))
                return
            }
            stateLock.lock()
            let cont = pending.removeValue(forKey: id)
            stateLock.unlock()
            guard let cont else { return }

            let ok = (json["ok"] as? Bool) ?? false
            if ok {
                if let resultObj = json["result"],
                   let resultData = try? JSONSerialization.data(withJSONObject: resultObj, options: .fragmentsAllowed) {
                    cont.resume(returning: resultData)
                } else {
                    cont.resume(returning: Data("{}".utf8))
                }
            } else {
                let code = (json["errorCode"] as? String) ?? "error"
                let message = (json["error"] as? String) ?? "Unknown engine error"
                if code == "canceled" {
                    cont.resume(throwing: EngineError.canceled)
                } else {
                    cont.resume(throwing: EngineError.rpcFailed(code: code, message: message))
                }
            }

        case "progress":
            let opId = (json["id"] as? String) ?? ""
            let current = (json["current"] as? Int) ?? 0
            let total = (json["total"] as? Int) ?? 0
            let item = (json["item"] as? String) ?? ""
            let message = (json["message"] as? String) ?? ""
            onProgress?(ProgressUpdate(opId: opId, current: current, total: total, item: item, message: message))

        case "parameters_request":
            guard let reqId = json["requestId"] as? String,
                  let formObj = json["form"],
                  let formData = try? JSONSerialization.data(withJSONObject: formObj, options: .fragmentsAllowed),
                  let form = try? JSONDecoder().decode(ParameterFormDescriptor.self, from: formData) else {
                finish(EngineError.decodingFailed("Invalid parameter request."))
                return
            }
            let opId = json["opId"] as? String
            onParameterRequest?(ActiveParameterPrompt(id: reqId, opId: opId, form: form))

        default:
            break
        }
    }

    private func locateEngineExecutable() throws -> (URL, [String]) {
        let fm = FileManager.default

        // 1. Explicit env override
        if let envPath = ProcessInfo.processInfo.environment["GARBRO_ENGINE_PATH"],
           fm.isExecutableFile(atPath: envPath) {
            return (URL(fileURLWithPath: envPath), [])
        }

        // 2. Bundled inside GARbro.app/Contents/Resources/engine/garbro-cli
        if let resURL = Bundle.main.resourceURL {
            let bundled = resURL.appendingPathComponent("engine/garbro-cli")
            if fm.isExecutableFile(atPath: bundled.path) {
                return (bundled, [])
            }
        }

        // 3. Sibling of executable (Contents/MacOS/garbro-cli or dev bin)
        if let execURL = Bundle.main.executableURL {
            let sibling = execURL.deletingLastPathComponent().appendingPathComponent("garbro-cli")
            if fm.isExecutableFile(atPath: sibling.path) {
                return (sibling, [])
            }
        }

        // 4. Development tree fallback (dist/engine/garbro-cli or local .dotnet + garbro-cli.dll)
        let cwd = URL(fileURLWithPath: fm.currentDirectoryPath)
        let candidates = [
            cwd.appendingPathComponent("dist/engine/garbro-cli"),
            cwd.deletingLastPathComponent().appendingPathComponent("dist/engine/garbro-cli")
        ]
        for c in candidates where fm.isExecutableFile(atPath: c.path) {
            return (c, [])
        }

        let devDllCandidates = [
            (cwd.appendingPathComponent(".dotnet/dotnet"), cwd.appendingPathComponent("MacEngine/bin/Release/net10.0/garbro-cli.dll")),
            (cwd.deletingLastPathComponent().appendingPathComponent(".dotnet/dotnet"), cwd.deletingLastPathComponent().appendingPathComponent("MacEngine/bin/Release/net10.0/garbro-cli.dll"))
        ]
        for (dotnetURL, dllURL) in devDllCandidates where fm.isExecutableFile(atPath: dotnetURL.path) && fm.fileExists(atPath: dllURL.path) {
            return (dotnetURL, [dllURL.path])
        }

        throw EngineError.engineExecutableNotFound("checked app bundle Resources/engine/garbro-cli and dist/engine/garbro-cli")
    }
}
