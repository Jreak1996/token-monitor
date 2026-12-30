# Codex 用量 macOS 版

使用 SwiftUI 和 AppKit 实现菜单栏应用，目标为 macOS 13 及以上的 Apple Silicon Mac。Windows 工程继续独立维护。

## 构建与启动

在 Mac 上安装 Xcode 命令行工具，确保 `swift` 和 `codesign` 可用。在仓库根目录执行

```bash
bash macos/build-app.sh
open "macos/build/Codex Usage.app"
```

脚本生成 arm64 应用并进行本机临时签名。登录启动前建议将应用移到 `/Applications`。首次启用登录启动或通知时，系统可能要求在系统设置中授权。

## 使用

点击菜单栏图标打开面板，右键打开刷新、提醒、主题、登录启动和退出菜单。面板失去焦点时自动收起。程序启动时刷新，之后每五分钟刷新。

账号额度通过本机 Codex App Server 的 stdio 接口获取。应用依次查找 PATH 和常见安装目录中的 `codex`，需要已有 ChatGPT 登录。图形应用可能无法继承终端的 PATH 或 `CODEX_HOME`，使用非默认目录时需在应用启动环境中设置。不会读取登录凭据。

本机 Token 从 `CODEX_HOME` 或 `~/.codex` 下的 `sessions` 和 `archived_sessions` 读取。缓存输入已包含在输入中。今日 Credits 估算只累加可识别个人余额池相邻采样的下降，跨日重新建立基准。充值与扣款发生在两次采样之间时无法分别识别。组织余额池无法可靠识别时显示暂不可用。设置和采样保存在当前用户的 UserDefaults 中。

## Mac 上验证

检查菜单栏开关、面板自动收起、主题切换、登录启动和通知权限。使用已登录的 Codex CLI 核对额度与余额，等待两次刷新查看 Credits 估算，检查今日 Token 和缓存明细。断网后确认保留上次账号结果并提示失败。用 `file` 检查应用可执行文件包含 arm64。

现有 Windows 设计和统计规则见仓库 `docs/superpowers/specs/`，Windows 检查样例见 `tests/UsageChecks/Program.cs`。
