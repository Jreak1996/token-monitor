import SwiftUI
import WidgetKit

struct UsageEntry: TimelineEntry {
    let date: Date
    let snapshot: Snapshot?
}
struct Provider: TimelineProvider {
    func placeholder(in context: Context) -> UsageEntry { UsageEntry(date: .now, snapshot: nil) }
    func getSnapshot(in context: Context, completion: @escaping (UsageEntry) -> Void) {
        completion(UsageEntry(date: .now, snapshot: SharedSnapshot.read()))
    }
    func getTimeline(in context: Context, completion: @escaping (Timeline<UsageEntry>) -> Void) {
        completion(Timeline(entries: [UsageEntry(date: .now, snapshot: SharedSnapshot.read())], policy: .after(Date().addingTimeInterval(300))))
    }
}
struct UsageWidgetView: View {
    let entry: UsageEntry
    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            Label("Codex 用量", systemImage: "gauge.with.dots.needle.50percent").font(.headline)
            if let data = entry.snapshot {
                ForEach(Array(data.windows.prefix(2).enumerated()), id: \.offset) { _, window in
                    VStack(alignment: .leading, spacing: 4) {
                        HStack {
                            Text(window.title)
                            Spacer()
                            Text("\(window.remaining)%").monospacedDigit()
                        }.font(.caption)
                        GeometryReader { geo in
                            ZStack(alignment: .leading) {
                                Capsule().fill(.secondary.opacity(0.2))
                                Capsule().fill(window.remaining <= 20 ? Color.orange : Color.green)
                                    .frame(width: geo.size.width * CGFloat(window.remaining) / 100)
                            }
                        }.frame(height: 6)
                    }
                }
                if let tokens = data.tokens {
                    Text("今日 Tokens  \(tokens.formatted())").font(.caption).lineLimit(1)
                }
            } else {
                Text("请打开 Codex 用量以同步数据").font(.caption).foregroundStyle(.secondary)
            }
        }.padding(14).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
            .containerBackground(.background, for: .widget)
    }
}
@main struct UsageWidget: Widget {
    let kind = "CodexUsageWidget"
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: kind, provider: Provider()) { UsageWidgetView(entry: $0) }
            .configurationDisplayName("Codex 用量")
            .description("查看订阅剩余量和今日 Token。")
            .supportedFamilies([.systemSmall, .systemMedium])
    }
}
