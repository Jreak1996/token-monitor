import AppKit
import Combine
import ServiceManagement
import UserNotifications
import WidgetKit

@MainActor
final class UsageModel: ObservableObject {
    @Published var expanded = false
    @Published var account: AccountUsage?
    @Published var tokens: TokenUsage?
    @Published var tokenDate: Date?
    @Published var credits: CreditsDay?
    @Published var updated: Date?
    @Published var failure: String?
    @Published var busy = false
    @Published var alerts: Bool { didSet { defaults.set(alerts, forKey: "alerts") } }
    @Published var followTheme: Bool {
        didSet {
            defaults.set(followTheme, forKey: "followTheme")
            applyTheme()
        }
    }
    @Published var startup = false
    private let defaults = UserDefaults.standard
    private var timer: Timer?
    private var midnight: Timer?
    private var notified: Set<String>
    private var pool: String?

    init() {
        let store = UserDefaults.standard
        alerts = store.object(forKey: "alerts") as? Bool ?? true
        followTheme = store.object(forKey: "followTheme") as? Bool ?? true
        notified = Set(store.stringArray(forKey: "notified") ?? [])
        startup = SMAppService.mainApp.status == .enabled
    }

    func start() {
        applyTheme()
        timer = Timer.scheduledTimer(withTimeInterval: 300, repeats: true) { [weak self] _ in
            Task { @MainActor in await self?.refresh() }
        }
        scheduleMidnight()
        Task { await refresh() }
    }

    private func scheduleMidnight() {
        let calendar = Calendar.current
        guard let next = calendar.nextDate(after: Date(), matching: DateComponents(hour: 0, minute: 0),
            matchingPolicy: .nextTime) else { return }
        midnight = Timer(fire: next, interval: 0, repeats: false) { [weak self] _ in
            Task { @MainActor in
                self?.scheduleMidnight()
                await self?.refresh()
            }
        }
        if let midnight { RunLoop.main.add(midnight, forMode: .common) }
    }

    func applyTheme() {
        NSApp.appearance = followTheme ? nil : NSAppearance(named: .darkAqua)
    }

    func setStartup(_ enabled: Bool) {
        do {
            if enabled { try SMAppService.mainApp.register() }
            else { try SMAppService.mainApp.unregister() }
        } catch {
            let alert = NSAlert()
            alert.messageText = "无法更改登录启动设置"
            alert.informativeText = error.localizedDescription
            alert.runModal()
        }
        startup = SMAppService.mainApp.status == .enabled
    }

    var todayCredits: CreditsDay? {
        guard let credits, Calendar.current.isDateInToday(credits.last) else { return nil }
        return credits
    }

    func refresh() async {
        guard !busy else { return }
        busy = true
        defer { busy = false }
        let date = Date()
        let homePath = ProcessInfo.processInfo.environment["CODEX_HOME"]
        let home = homePath.flatMap { $0.isEmpty ? nil : URL(fileURLWithPath: $0) }
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".codex")
        async let local = Task.detached(priority: .utility) { TokenUsage.read(home: home, day: date) }.value
        do {
            let (usage, key) = try await CodexClient.read()
            if key != pool {
                pool = key
                credits = key.flatMap { defaults.data(forKey: "credits." + $0) }
                    .flatMap { try? JSONDecoder().decode(CreditsDay.self, from: $0) }
            }
            account = usage
            updated = Date()
            failure = nil
            if let key, let value = usage.credits,
               let balance = Decimal(string: value, locale: Locale(identifier: "en_US_POSIX")) {
                credits = CreditsDay.observe(credits, at: updated!, balance: balance)
                if let credits, let data = try? JSONEncoder().encode(credits) {
                    defaults.set(data, forKey: "credits." + key)
                }
            }
            notify(usage)
        } catch {
            failure = (error as? CodexError)?.localizedDescription ?? "暂时无法连接 Codex 用量接口。"
        }
        tokens = await local
        tokenDate = date
        let snapshot = Snapshot(updated: updated ?? date,
            windows: (account?.windows ?? []).map { Snapshot.Window(title: $0.title, remaining: $0.remaining, reset: $0.reset) },
            tokens: tokens.flatMap { $0.available ? $0.total : nil })
        SharedSnapshot.write(snapshot)
        WidgetCenter.shared.reloadAllTimelines()
        if !Calendar.current.isDateInToday(date) {
            Task { await refresh() }
        }
    }

    private func notify(_ usage: AccountUsage) {
        let now = Date()
        notified = notified.filter { key in
            guard let suffix = key.split(separator: "/").last, let reset = Double(suffix) else { return true }
            return reset > now.timeIntervalSince1970
        }
        for window in usage.windows where window.reset == nil && !window.low {
            notified.remove(window.id + "/unknown")
        }
        if alerts {
            let low = usage.windows.filter { $0.low && ($0.reset == nil || $0.reset! > now) }.filter {
                notified.insert($0.id + "/" + ($0.reset.map { String(Int($0.timeIntervalSince1970)) } ?? "unknown")).inserted
            }
            if !low.isEmpty {
                let content = UNMutableNotificationContent()
                content.title = "Codex 剩余用量偏低"
                content.body = low.map { "\($0.title)剩余 \($0.remaining)%" }.joined(separator: "、")
                UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { granted, _ in
                    guard granted else { return }
                    let request = UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil)
                    UNUserNotificationCenter.current().add(request)
                }
            }
        }
        defaults.set(Array(notified), forKey: "notified")
    }
}
