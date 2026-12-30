# Codex 用量监控

macOS 菜单栏版工程位于 [macos/README.md](macos/README.md)，使用 SwiftUI 和 AppKit，面向 Apple Silicon。

Windows 托盘工具。左键打开用量面板，右键打开菜单，可手动刷新、开关低额度提醒、跟随系统主题和登录启动。程序每 5 分钟刷新一次，同时读取 Codex 账号额度和本机今日会话统计。

标题栏上的图钉可以切换置顶。收回托盘后会保留本次运行的置顶状态。取消「跟随系统主题」后，面板固定使用深色。

账号查询使用 PATH 中的 Codex CLI 或本机 Codex 桌面版附带的可执行文件，并复用现有 ChatGPT 登录。Credits 以服务端提供的余额为准。Token 统计读取 `CODEX_HOME` 中的本机活动和归档会话，未设置时使用用户目录下的 `.codex`。

「今日已用 Credits（估算）」累计个人账号在当天相邻余额读数间观察到的下降，第二次成功采样后开始显示。账号余额池无法识别时显示「暂不可用」。同日估算保存在当前 Windows 用户设置里，每个余额池只保留最近一次的当日记录。

## 开发构建

使用 .NET 10 SDK，在 PowerShell 中运行。

```powershell
dotnet run --project tests/UsageChecks
dotnet publish src/CodexUsage -c Release -r win-x64 --self-contained true -o dist/CodexUsage-win-x64
```

保留发布目录内的全部文件，双击 `CodexUsage.exe` 启动。
