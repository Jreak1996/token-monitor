import Foundation
import CryptoKit

struct QuotaWindow: Identifiable {
    let bucket: String
    let slot: String
    let minutes: Int
    let remaining: Int
    let reset: Date?
    var id: String { "\(bucket)/\(slot)" }
    var low: Bool { remaining <= 20 }
    var title: String {
        let duration: String
        switch minutes {
        case 10080: duration = "每周"
        case 0: duration = slot == "primary" ? "主要窗口" : "次要窗口"
        case _ where minutes % 1440 == 0: duration = "\(minutes / 1440) 天"
        case _ where minutes % 60 == 0: duration = "\(minutes / 60) 小时"
        default: duration = "\(minutes) 分钟"
        }
        return bucket == "codex" ? duration : "\(bucket) · \(duration)"
    }
}

struct AccountUsage {
    var windows: [QuotaWindow] = []
    var credits: String?
    var low: Bool { windows.contains { $0.low } }

    static func parse(_ reply: [String: Any]) -> Self {
        var result = Self()
        let primary = reply["rateLimits"] as? [String: Any] ?? [:]
        func credits(_ bucket: [String: Any]) -> String? {
            guard let value = bucket["credits"] as? [String: Any] else { return nil }
            if value["unlimited"] as? Bool == true { return "不限额" }
            return value["balance"] as? String
        }
        result.credits = credits(primary)
        func add(_ name: String, _ bucket: [String: Any]) {
            for slot in ["primary", "secondary"] {
                guard let window = bucket[slot] as? [String: Any],
                      let used = window["usedPercent"] as? Double, used.isFinite else { continue }
                let reset = (window["resetsAt"] as? Double).map { Date(timeIntervalSince1970: $0) }
                result.windows.append(QuotaWindow(bucket: name, slot: slot,
                    minutes: window["windowDurationMins"] as? Int ?? 0,
                    remaining: 100 - Int(min(100, max(0, used.rounded()))), reset: reset))
            }
        }
        if let buckets = reply["rateLimitsByLimitId"] as? [String: [String: Any]], !buckets.isEmpty {
            for key in buckets.keys.sorted(by: { $0 == "codex" ? $1 != "codex" : ($1 == "codex" ? false : $0 < $1) }) {
                if let bucket = buckets[key] {
                    add(key, bucket)
                    if key == "codex" { result.credits = result.credits ?? credits(bucket) }
                }
            }
        } else if !primary.isEmpty { add(primary["limitId"] as? String ?? "codex", primary) }
        return result
    }
}

struct CreditsDay: Codable {
    var first: Date
    var last: Date
    var balance: Decimal
    var estimate: Decimal = 0
    var hasEstimate = false

    static func observe(_ previous: Self?, at: Date, balance: Decimal, calendar: Calendar = .current) -> Self {
        guard var day = previous, calendar.isDate(day.last, inSameDayAs: at) else {
            return Self(first: at, last: at, balance: balance)
        }
        guard at > day.last else { return day }
        if balance < day.balance { day.estimate += day.balance - balance }
        day.last = at
        day.balance = balance
        day.hasEstimate = true
        return day
    }

    static func poolKey(_ account: [String: Any]) -> String? {
        guard account["type"] as? String == "chatgpt", let email = account["email"] as? String,
              !email.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let plan = account["planType"] as? String, ["free", "go", "plus", "pro"].contains(plan) else { return nil }
        let identity = "codex-personal:" + email.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        return SHA256.hash(data: Data(identity.utf8)).map { String(format: "%02x", $0) }.joined()
    }
}

struct TokenUsage {
    var input: Int64 = 0
    var cached: Int64 = 0
    var output: Int64 = 0
    var partial = false
    var available = false
    var total: Int64 { input + output }

    static func read(home: URL, day: Date, calendar: Calendar = .current) -> Self {
        var result = Self()
        var seen = Set<String>()
        let fm = FileManager.default
        var found = false
        for folder in ["sessions", "archived_sessions"] {
            let root = home.appendingPathComponent(folder)
            var directory: ObjCBool = false
            guard fm.fileExists(atPath: root.path, isDirectory: &directory), directory.boolValue else { continue }
            found = true
            guard let files = fm.enumerator(at: root, includingPropertiesForKeys: [.isRegularFileKey, .isSymbolicLinkKey],
                options: [], errorHandler: { _, _ in result.partial = true; return true }) else {
                result.partial = true; continue
            }
            for case let url as URL in files {
                if (try? url.resourceValues(forKeys: [.isSymbolicLinkKey]).isSymbolicLink) == true {
                    files.skipDescendants(); continue
                }
                let name = url.lastPathComponent
                guard name.hasPrefix("rollout-"), url.pathExtension == "jsonl", !seen.contains(name) else { continue }
                guard let handle = try? FileHandle(forReadingFrom: url) else { result.partial = true; continue }
                defer { try? handle.close() }
                var previous = (Int64(0), Int64(0), Int64(0))
                var filePartial = false
                var valid = false
                var pending = Data()
                func consume(_ line: Data) {
                    guard line.range(of: Data("\"token_count\"".utf8)) != nil else { return }
                    guard let root = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any],
                          let payload = root["payload"] as? [String: Any], payload["type"] as? String == "token_count" else {
                        filePartial = true; return
                    }
                    if payload["info"] is NSNull { return }
                    guard let info = payload["info"] as? [String: Any],
                          let count = info["total_token_usage"] as? [String: Any],
                          let i = count["input_tokens"] as? Int64, let c = count["cached_input_tokens"] as? Int64,
                          let o = count["output_tokens"] as? Int64,
                          let stamp = root["timestamp"] as? String, let time = parseDate(stamp) else {
                        filePartial = true; return
                    }
                    valid = true
                    if i == 0 && c == 0 && o == 0, let context = info["model_context_window"] as? Int64,
                       count["total_tokens"] as? Int64 == context { previous = (0, 0, 0); return }
                    let delta = (i - previous.0, c - previous.1, o - previous.2)
                    guard delta.0 >= 0, delta.1 >= 0, delta.2 >= 0 else { return }
                    previous = (i, c, o)
                    if calendar.isDate(time, inSameDayAs: day) {
                        result.input += delta.0; result.cached += delta.1; result.output += delta.2
                    }
                }
                do {
                    while let chunk = try handle.read(upToCount: 65536), !chunk.isEmpty {
                        pending.append(chunk)
                        while let newline = pending.firstIndex(of: 10) {
                            consume(Data(pending[..<newline]))
                            pending.removeSubrange(...newline)
                        }
                    }
                    if !pending.isEmpty { consume(pending) }
                } catch { filePartial = true }
                result.partial = result.partial || filePartial
                result.available = result.available || !filePartial || valid
                if !filePartial || valid { seen.insert(name) }
            }
        }
        result.available = result.available || (found && !result.partial)
        return result
    }

    private static func parseDate(_ value: String) -> Date? {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = formatter.date(from: value) { return date }
        formatter.formatOptions = [.withInternetDateTime]
        return formatter.date(from: value)
    }
}
