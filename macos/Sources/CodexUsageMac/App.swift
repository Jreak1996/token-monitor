import AppKit
import Combine
import SwiftUI

@main
struct CodexUsageApp {
    @MainActor static func main() {
        let app = NSApplication.shared
        let delegate = AppDelegate()
        app.setActivationPolicy(.accessory)
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private let model = UsageModel()
    private var status: NSStatusItem!
    private var window: NSWindow!
    private var accountChanges: AnyCancellable?

    func applicationDidFinishLaunching(_ notification: Notification) {
        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let button = status.button {
            button.image = NSImage(systemSymbolName: "gauge.with.dots.needle.50percent", accessibilityDescription: "Codex 用量")
                ?? NSImage(systemSymbolName: "chart.bar", accessibilityDescription: "Codex 用量")
            button.image?.isTemplate = true
            button.target = self
            button.action = #selector(statusClick)
            button.sendAction(on: [.leftMouseUp, .rightMouseUp])
        }
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 400, height: 480),
            styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
        window.title = "Codex 用量"
        window.isReleasedWhenClosed = false
        window.minSize = NSSize(width: 340, height: 300)
        window.collectionBehavior = [.moveToActiveSpace]
        window.contentView = NSHostingView(rootView: UsagePanel(model: model))
        window.delegate = self
        accountChanges = model.$account.sink { [weak self] account in
            guard let button = self?.status.button else { return }
            let low = account?.low ?? false
            button.image = NSImage(systemSymbolName: low ? "exclamationmark.triangle" : "gauge.with.dots.needle.50percent",
                accessibilityDescription: low ? "Codex 剩余用量偏低" : "Codex 用量")
                ?? NSImage(systemSymbolName: "chart.bar", accessibilityDescription: "Codex 用量")
            button.image?.isTemplate = true
        }
        model.start()
    }

    @objc private func statusClick() {
        if NSApp.currentEvent?.type == .rightMouseUp {
            let menu = NSMenu()
            func item(_ title: String, _ action: Selector, _ checked: Bool = false) {
                let entry = NSMenuItem(title: title, action: action, keyEquivalent: "")
                entry.target = self
                entry.state = checked ? .on : .off
                menu.addItem(entry)
            }
            item("打开用量面板", #selector(showWindow))
            item("刷新", #selector(refresh))
            item("低额度提醒", #selector(toggleAlerts), model.alerts)
            item("跟随系统主题", #selector(toggleTheme), model.followTheme)
            item("登录时启动", #selector(toggleStartup), model.startup)
            menu.addItem(.separator())
            item("退出", #selector(quit))
            status.menu = menu
            status.button?.performClick(nil)
            status.menu = nil
        } else if window.isVisible { window.orderOut(nil) }
        else { showWindow() }
    }

    @objc private func showWindow() {
        if let button = status.button, let screen = button.window?.screen {
            let rect = button.window!.convertToScreen(button.convert(button.bounds, to: nil))
            let area = screen.visibleFrame
            let x = max(area.minX, min(rect.midX - window.frame.width / 2, area.maxX - window.frame.width))
            let y = max(area.minY, rect.minY - window.frame.height - 5)
            window.setFrameOrigin(NSPoint(x: x, y: y))
        }
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
        if model.tokenDate.map({ !Calendar.current.isDateInToday($0) }) ?? true {
            Task { await model.refresh() }
        }
    }

    func windowDidResignKey(_ notification: Notification) {
        window.orderOut(nil)
    }
    @objc private func refresh() { Task { await model.refresh() } }
    @objc private func toggleAlerts() { model.alerts.toggle() }
    @objc private func toggleTheme() { model.followTheme.toggle() }
    @objc private func toggleStartup() { model.setStartup(!model.startup) }
    @objc private func quit() { NSApp.terminate(nil) }
}

struct UsagePanel: View {
    @ObservedObject var model: UsageModel

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text("Codex 用量").font(.headline)
                Spacer()
            }.padding(.horizontal, 18).padding(.top, 12).padding(.bottom, 8)
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    HStack {
                        Text("订阅剩余量").font(.title2)
                        Spacer()
                        PanelButton(title: model.busy ? "刷新中" : "刷新", enabled: !model.busy) { Task { await model.refresh() } }
                            .fixedSize()
                    }
                    if let failure = model.failure {
                        Text(failure + (model.updated == nil ? "" : " 显示上次结果。"))
                            .foregroundStyle(.orange).font(.caption)
                    }
                    if model.account?.windows.isEmpty ?? true { Text("暂不可用").foregroundStyle(.secondary) }
                    ForEach(model.account?.windows ?? []) { window in
                        VStack(alignment: .leading, spacing: 5) {
                            metric(window.title, "\(window.remaining)%")
                            ProgressView(value: Double(window.remaining), total: 100)
                                .tint(window.low ? .orange : .green)
                            Text("重置 " + (window.reset?.formatted(date: .abbreviated, time: .shortened) ?? "未知"))
                                .font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    Divider()
                    metric("Credits 余额", model.account?.credits ?? "暂不可用")
                    metric("今日已用 Credits（估算）", creditText)
                    if let day = model.todayCredits {
                        Text("自 \(day.first.formatted(date: .omitted, time: .shortened)) 起 · 更新于 \(day.last.formatted(date: .omitted, time: .shortened))")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    Divider()
                    if let tokens = model.tokens, tokens.available, let date = model.tokenDate, Calendar.current.isDateInToday(date) {
                        metric("本机今日 tokens", tokens.total.formatted())
                        if tokens.partial { Text("统计不完整").foregroundStyle(.orange) }
                        PanelButton(title: model.expanded ? "收起 Token 明细" : "展开 Token 明细") { model.expanded.toggle() }.fixedSize()
                        if model.expanded {
                            Text("输入 \(tokens.input.formatted())    其中缓存 \(tokens.cached.formatted())")
                            Text("输出 \(tokens.output.formatted())")
                        }
                    } else { metric("本机今日 tokens", "暂不可用") }
                    Text(model.updated.map { "上次更新 \($0.formatted(date: .abbreviated, time: .shortened))" } ?? "尚未成功获取账号用量")
                        .font(.caption).foregroundStyle(.secondary)
                    Link("打开官方用量页", destination: URL(string: "https://chatgpt.com/codex/settings/usage")!)
                }.padding(18).frame(maxWidth: .infinity, alignment: .leading)
            }
        }
        .frame(minWidth: 320, minHeight: 260)
    }

    private var creditText: String {
        guard let day = model.todayCredits else { return "暂不可用" }
        return day.hasEstimate ? NSDecimalNumber(decimal: day.estimate).stringValue : "等待下次刷新"
    }
    private func metric(_ title: String, _ value: String) -> some View {
        HStack(alignment: .firstTextBaseline) {
            Text(title)
            Spacer(minLength: 8)
            Text(value).fontWeight(.medium).monospacedDigit()
        }
    }
}

private struct PanelButton: NSViewRepresentable {
    let title: String
    var enabled = true
    let action: () -> Void

    final class Coordinator: NSObject {
        var action: () -> Void
        init(_ action: @escaping () -> Void) { self.action = action }
        @objc func performAction() { action() }
    }

    func makeCoordinator() -> Coordinator { Coordinator(action) }

    func makeNSView(context: Context) -> NSButton {
        let button = NSButton(title: title, target: context.coordinator, action: #selector(Coordinator.performAction))
        button.bezelStyle = .rounded
        button.focusRingType = .none
        return button
    }

    func updateNSView(_ button: NSButton, context: Context) {
        context.coordinator.action = action
        button.title = title
        button.isEnabled = enabled
    }
}
