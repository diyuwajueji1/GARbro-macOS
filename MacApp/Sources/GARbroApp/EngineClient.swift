// GARbro-macOS - Asynchronous, cancelable JSON-RPC client managing bundled garbro-cli --server
// Licensed under GPL-2.0-only (see LICENSE in repository root).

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
    private var stdoutHandle: FileHandle?
    private let writeLock = NSLock()
    private let stateLock = NSLock()

    private var pending: [String: CheckedContinuation<Data, Error>] = [:]
    private var readyContinuation: CheckedContinuation<EngineStatus, Error>?
    private var cachedStatus: EngineStatus?

    var onProgress: (@Sendable (ProgressUpdate) -> Void)?
    var onParameterRequest: (@Sendable (ActiveParameterPrompt) -> Void)?
    var onEngineExit: (@Sendable (Int32, String) -> Void)?

    private var stderrBuffer = ""

    func start() async throws -> EngineStatus {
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

        self.process = proc
        self.stdinHandle = inPipe.fileHandleForWriting
        self.stdoutHandle = outPipe.fileHandleForReading

        // Drain stderr asynchronously for diagnostics without blocking
        errPipe.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            if data.isEmpty {
                handle.readabilityHandler = nil
                return
            }
            if let text = String(data: data, encoding: .utf8) {
                self?.stateLock.lock()
                if (self?.stderrBuffer.count ?? 0) < 8192 {
                    self?.stderrBuffer.append(text)
                }
                self?.stateLock.unlock()
            }
        }

        // Dedicated reader thread for line-delimited JSON
        let readerHandle = outPipe.fileHandleForReading
        Thread.detachNewThread { [weak self] in
            self?.readLoop(handle: readerHandle)
        }

        proc.terminationHandler = { [weak self] p in
            guard let self else { return }
            self.stateLock.lock()
            let errText = self.stderrBuffer
            let continuations = self.pending
            self.pending.removeAll()
            let readyCont = self.readyContinuation
            self.readyContinuation = nil
            self.stateLock.unlock()

            let exitErr = EngineError.rpcFailed(
                code: "engine_exited",
                message: "Engine exited with status \(p.terminationStatus). \(errText)"
            )
            readyCont?.resume(throwing: exitErr)
            for (_, cont) in continuations {
                cont.resume(throwing: exitErr)
            }
            self.onEngineExit?(p.terminationStatus, errText)
        }

        try proc.run()

        return try await withCheckedThrowingContinuation { cont in
            stateLock.lock()
            if let status = cachedStatus {
                stateLock.unlock()
                cont.resume(returning: status)
            } else {
                readyContinuation = cont
                stateLock.unlock()
            }
        }
    }

    func stop() {
        sendRawJSON(["type": "shutdown"])
        if let proc = process, proc.isRunning {
            DispatchQueue.global().asyncAfter(deadline: .now() + 0.5) {
                if proc.isRunning { proc.terminate() }
            }
        }
        process = nil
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

    @discardableResult
    func call<T: Decodable>(
        method: String,
        params: [String: Any] = [:],
        requestId: String = UUID().uuidString
    ) async throws -> T {
        guard let proc = process, proc.isRunning else {
            throw EngineError.notRunning
        }

        let payload: [String: Any] = [
            "type": "request",
            "id": requestId,
            "method": method,
            "params": params
        ]

        let resultData: Data = try await withCheckedThrowingContinuation { cont in
            stateLock.lock()
            pending[requestId] = cont
            stateLock.unlock()
            sendRawJSON(payload)
        }

        do {
            let decoder = JSONDecoder()
            return try decoder.decode(T.self, from: resultData)
        } catch {
            let rawStr = String(data: resultData.prefix(400), encoding: .utf8) ?? "<binary>"
            throw EngineError.decodingFailed("\(error.localizedDescription) — payload: \(rawStr)")
        }
    }

    private func sendRawJSON(_ obj: [String: Any]) {
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: []),
              var line = String(data: data, encoding: .utf8) else { return }
        line.append("\n")
        guard let bytes = line.data(using: .utf8) else { return }

        writeLock.lock()
        defer { writeLock.unlock() }
        try? stdinHandle?.write(contentsOf: bytes)
    }

    private func readLoop(handle: FileHandle) {
        var buffer = Data()
        while true {
            let chunk = handle.availableData
            if chunk.isEmpty { break }
            buffer.append(chunk)

            while let newlineIdx = buffer.firstIndex(of: 0x0A) {
                let lineData = buffer.subdata(in: 0..<newlineIdx)
                buffer.removeSubrange(0...newlineIdx)
                if !lineData.isEmpty {
                    handleLine(lineData)
                }
            }
        }
    }

    private func handleLine(_ data: Data) {
        guard let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let msgType = json["type"] as? String else { return }

        switch msgType {
        case "ready":
            if let statusObj = json["status"],
               let statusData = try? JSONSerialization.data(withJSONObject: statusObj),
               let status = try? JSONDecoder().decode(EngineStatus.self, from: statusData) {
                stateLock.lock()
                cachedStatus = status
                let cont = readyContinuation
                readyContinuation = nil
                stateLock.unlock()
                cont?.resume(returning: status)
            }

        case "response":
            guard let id = json["id"] as? String else { return }
            stateLock.lock()
            let cont = pending.removeValue(forKey: id)
            stateLock.unlock()
            guard let cont else { return }

            let ok = (json["ok"] as? Bool) ?? false
            if ok {
                if let resultObj = json["result"],
                   let resultData = try? JSONSerialization.data(withJSONObject: resultObj) {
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
                  let formData = try? JSONSerialization.data(withJSONObject: formObj),
                  let form = try? JSONDecoder().decode(ParameterFormDescriptor.self, from: formData) else {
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
