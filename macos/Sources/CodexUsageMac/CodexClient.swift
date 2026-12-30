import Foundation

enum CodexError: LocalizedError {
    case missing, login, unavailable, timeout
    var errorDescription: String? {
        switch self {
        case .missing: return "找不到 Codex CLI，请安装后重新打开工具。"
        case .login: return "请先在 Codex CLI 中登录 ChatGPT 账号。"
        case .unavailable: return "暂时无法连接 Codex 用量接口。"
        case .timeout: return "Codex 用量接口响应超时。"
        }
    }
}

enum CodexClient {
    static func resolve() -> URL? {
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        let path = ProcessInfo.processInfo.environment["PATH"] ?? ""
        let directories = path.split(separator: ":").map(String.init) + [
            "/opt/homebrew/bin", "/usr/local/bin", "\(home)/.local/bin", "\(home)/.npm-global/bin",
            "/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS",
            "/Applications/Codex.app/Contents/Resources", "\(home)/Applications/Codex.app/Contents/Resources"
        ]
        return directories.filter { $0.hasPrefix("/") }.map { URL(fileURLWithPath: $0).appendingPathComponent("codex") }
            .first { FileManager.default.isExecutableFile(atPath: $0.path) }
    }

    // Run the blocking stdio exchange away from the UI thread.
    static func read() async throws -> (AccountUsage, String?) {
        try await Task.detached(priority: .utility) { try exchange() }.value
    }

    private static func exchange() throws -> (AccountUsage, String?) {
        guard let executable = resolve() else { throw CodexError.missing }
        let process = Process()
        let input = Pipe(), output = Pipe()
        process.executableURL = executable
        process.arguments = ["app-server", "--listen", "stdio://"]
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        var env = ProcessInfo.processInfo.environment
        env["PATH"] = ["/opt/homebrew/bin", "/usr/local/bin", env["PATH"] ?? "/usr/bin:/bin"].joined(separator: ":")
        process.environment = env
        do { try process.run() } catch { throw CodexError.unavailable }
        let deadline = DispatchWorkItem { if process.isRunning { process.terminate() } }
        DispatchQueue.global().asyncAfter(deadline: .now() + 20, execute: deadline)
        defer {
            deadline.cancel()
            try? input.fileHandleForWriting.close()
            if process.isRunning { process.terminate() }
        }
        func send(_ object: [String: Any]) throws {
            var data = try JSONSerialization.data(withJSONObject: object)
            data.append(10)
            try input.fileHandleForWriting.write(contentsOf: data)
        }
        var buffer = Data()
        func receive(_ id: Int) throws -> [String: Any] {
            while true {
                if let newline = buffer.firstIndex(of: 10) {
                    let line = Data(buffer[..<newline])
                    buffer.removeSubrange(...newline)
                    guard let object = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any],
                          object["id"] as? Int == id else { continue }
                    guard let result = object["result"] as? [String: Any] else { throw CodexError.unavailable }
                    return result
                }
                let chunk = output.fileHandleForReading.availableData
                guard !chunk.isEmpty else { throw process.isRunning ? CodexError.unavailable : CodexError.timeout }
                buffer.append(chunk)
            }
        }
        try send(["id": 1, "method": "initialize", "params": ["clientInfo": ["name": "codex_usage_monitor", "version": "1.3.0"]]])
        _ = try receive(1)
        try send(["method": "initialized"])
        try send(["id": 2, "method": "account/read", "params": ["refreshToken": false]])
        let response = try receive(2)
        guard let account = response["account"] as? [String: Any], account["type"] as? String != "apiKey" else { throw CodexError.login }
        let pool = CreditsDay.poolKey(account)
        try send(["id": 3, "method": "account/rateLimits/read"])
        return (AccountUsage.parse(try receive(3)), pool)
    }
}
