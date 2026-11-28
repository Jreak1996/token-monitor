# Codex 用量监控 macOS 交接

把 ZIP 解压到 Mac，在 Codex 桌面端打开解压出的 token-monitor 文件夹。可在新聊天中粘贴下面这句话：

> 请先阅读 MAC-HANDOFF.md 和 README.md，再将这个 Windows 托盘工具移植为可在本机编译、运行和验证的 macOS 菜单栏应用。只构建 Apple Silicon arm64 版。

## 当前状态

- 项目是 .NET 10 / Windows Forms，Windows 版本号为 1.2.2。macOS 移植尚未开始。
- 现有功能包括菜单栏图标所对应的托盘入口、用量面板、每 5 分钟自动刷新、手动刷新、低额度提醒、系统主题、登录启动和窗口置顶。详细行为见 README.md、docs 中的设计文档和现有实现。
- src/CodexUsage/UsageData.cs 负责解析账号额度和本机会话用量。统计读取 CODEX_HOME，未配置时用用户目录下的 .codex，包含活动和归档会话。
- src/CodexUsage/CodexClient.cs 通过 Codex CLI 的 app-server 标准输入输出读取账号和额度，复用已有 ChatGPT 登录。现有 CLI 查找逻辑依赖 codex.exe 和 Windows 安装路径，需在 Mac 上验证本机 CLI 的实际位置和登录。
- tests/UsageChecks 是 .NET 10 检查项目，包含额度解析和会话统计的行为参考。docs/prototype.html 是现有界面原型。

## 在 Mac 上接续

先检查本机的 Xcode 或 Swift 工具链以及 Codex CLI。可以用 SwiftUI/AppKit 实现菜单栏和面板，以现有代码和测试为行为参考。根据选定的实现验证额度读取、今日用量和界面，生成 arm64 的 .app，并用 file 或 lipo 检查可执行文件架构。