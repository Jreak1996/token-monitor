import Foundation
struct Snapshot: Codable {
    var updated: Date
    var windows: [Window]
    var tokens: Int64?
    struct Window: Codable { var title: String; var remaining: Int; var reset: Date? }
}
enum SharedSnapshot {
    static let group = "5JKH5R2TRM.local.codex.usage-monitor"
    static var file: URL? {
        FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: group)?.appendingPathComponent("usage.json")
    }
    static func read() -> Snapshot? {
        guard let file, let data = try? Data(contentsOf: file) else { return nil }
        return try? JSONDecoder().decode(Snapshot.self, from: data)
    }
}

extension SharedSnapshot {
    static func write(_ snapshot: Snapshot) {
        guard let file, let data = try? JSONEncoder().encode(snapshot) else { return }
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: file, options: .atomic)
    }
}
