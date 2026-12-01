using Microsoft.Win32;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = new Mutex(true, "Local\\CodexUsageMonitor", out var first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        using var app = new TrayApp();
        Application.Run(app);
    }
}

internal sealed class TrayApp : ApplicationContext
{
    private UsageTheme theme = UsageTheme.Dark;
    private readonly NotifyIcon icon;
    private readonly Icon appIcon = LoadIcon("AppIcon", SystemInformation.IconSize);
    private readonly Icon trayIcon = LoadIcon("TrayIcon", SystemInformation.SmallIconSize);
    private readonly Icon trayWarningIcon = LoadIcon("TrayWarningIcon", SystemInformation.SmallIconSize);
    private readonly ContextMenuStrip menu = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 300_000 };
    private readonly System.Windows.Forms.Timer midnight = new();
    private readonly UsageWindow panel = new()
    {
        Text = "Codex 用量", ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
        FormBorderStyle = FormBorderStyle.Sizable,
        Font = new Font("Microsoft YaHei UI", 10), AutoScaleMode = AutoScaleMode.Dpi,
        ClientSize = new Size(400, 460), MinimumSize = new Size(340, 280),
        MaximizeBox = false, MinimizeBox = false
    };
    private readonly FlowLayoutPanel content = new()
    {
        Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
        WrapContents = false, Padding = new Padding(16)
    };
    private readonly ToolStripMenuItem refresh;
    private readonly ToolStripMenuItem alerts;
    private readonly ToolStripMenuItem followTheme;
    private readonly ToolStripMenuItem startup;
    private readonly Font titleFont = new("Microsoft YaHei UI", 17);
    private readonly Font metricFont = new("Microsoft YaHei UI", 14);
    private readonly HashSet<string> notified = new();
    private AccountUsage? account;
    private string? creditsPool;
    private CreditsDay? creditsDay;
    private TokenUsage? tokens;
    private DateOnly tokenDay;
    private DateTimeOffset? updated;
    private string? failure;
    private bool busy;
    private bool expanded;
    private readonly Dictionary<string, Control> contentControls = new();
    private int contentIndex;
    private Button? refreshButton;
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string SettingsKey = @"Software\CodexUsageMonitor";
    private const string AppName = "CodexUsageMonitor";

    public TrayApp()
    {
        using var settings = Registry.CurrentUser.OpenSubKey(SettingsKey);
        using var run = Registry.CurrentUser.OpenSubKey(StartupKey);
        foreach (var entry in (settings?.GetValue("Notified") as string ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            notified.Add(entry);
        menu.Items.Add("打开用量面板", null, (_, _) => ShowPanel());
        refresh = new ToolStripMenuItem("刷新", null, async (_, _) => await RefreshAsync());
        menu.Items.Add(refresh);
        alerts = new ToolStripMenuItem("低额度提醒") { CheckOnClick = true, Checked = (int?)settings?.GetValue("Alerts") != 0 };
        alerts.Click += (_, _) => SaveSettings();
        menu.Items.Add(alerts);
        followTheme = new ToolStripMenuItem("跟随系统主题") { CheckOnClick = true, Checked = settings?.GetValue("FollowSystemTheme") is not 0 };
        followTheme.Click += (_, _) =>
        {
            UpdateTheme();
            SaveSettings();
        };
        menu.Items.Add(followTheme);
        startup = new ToolStripMenuItem("登录 Windows 时启动") { CheckOnClick = true, Checked = run?.GetValue(AppName) is string };
        startup.Click += (_, _) => SetStartup();
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitThread());
        icon = new NotifyIcon { Icon = trayIcon, Text = "Codex 用量", Visible = true, ContextMenuStrip = menu };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (panel.Visible) panel.Hide();
            else ShowPanel();
        };
        icon.BalloonTipClicked += (_, _) => ShowPanel();
        panel.Icon = appIcon;
        panel.AttachContent(content);
        panel.SystemThemeChanged += (_, _) => UpdateTheme();
        UpdateTheme(force: true);
        content.ClientSizeChanged += (_, _) => ResizeContent();
        panel.FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            panel.Hide();
        };
        timer.Tick += async (_, _) => await RefreshAsync();
        timer.Start();
        midnight.Tick += async (_, _) =>
        {
            ScheduleMidnight();
            if (panel.Visible) Render();
            await RefreshAsync();
        };
        ScheduleMidnight();
        // Run once after the Windows message loop installs its synchronization context.
        EventHandler? onIdle = null;
        onIdle = async (_, _) =>
        {
            Application.Idle -= onIdle;
            await RefreshAsync();
        };
        Application.Idle += onIdle;
    }

    private static Icon LoadIcon(string resource, Size size)
    {
        using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("CodexUsage." + resource)!;
        return new Icon(stream, size);
    }

    private void ShowPanel()
    {
        UpdateTheme();
        Render();
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        panel.Location = new Point(Math.Max(area.Left, area.Right - panel.Width - 12),
            Math.Max(area.Top, area.Bottom - panel.Height - 12));
        panel.Show();
        panel.Activate();
        if (tokenDay != Today) _ = RefreshAsync();
    }

    private void UpdateTheme(bool force = false)
    {
        var next = UsageTheme.Resolve(followTheme.Checked);
        if (!force && next == theme) return;
        theme = next;
        panel.ApplyTheme(theme);
        menu.Renderer = new ToolStripProfessionalRenderer(new UsageMenuColors(theme)) { RoundedEdges = false };
        menu.BackColor = theme.Background;
        menu.ForeColor = theme.Foreground;
        foreach (ToolStripItem item in menu.Items) item.ForeColor = theme.Foreground;
        if (panel.Visible) Render();
    }

    private sealed class UsageMenuColors(UsageTheme palette) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => palette.Background;
        public override Color ImageMarginGradientBegin => palette.Background;
        public override Color ImageMarginGradientMiddle => palette.Background;
        public override Color ImageMarginGradientEnd => palette.Background;
        public override Color MenuBorder => palette.Track;
        public override Color MenuItemBorder => palette.Selected;
        public override Color MenuItemSelected => palette.Selected;
        public override Color SeparatorDark => palette.Track;
        public override Color SeparatorLight => palette.Track;
        public override Color CheckBackground => palette.Selected;
        public override Color CheckSelectedBackground => palette.Track;
        public override Color CheckPressedBackground => palette.Track;
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private void ScheduleMidnight()
    {
        var now = DateTime.Now;
        midnight.Interval = (int)(now.Date.AddDays(1) - now).TotalMilliseconds + 250;
        midnight.Start();
    }

    private async Task RefreshAsync()
    {
        if (busy) return;
        busy = true;
        refresh.Enabled = false;
        UpdateRefreshButton();
        var home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home))
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        var local = UpdateTokensAsync(home, Today);
        try
        {
            account = await CodexClient.ReadAsync(IdentifyCreditsPool);
            updated = DateTimeOffset.Now;
            if (!panel.IsDisposed) icon.Icon = account.HasLowQuota ? trayWarningIcon : trayIcon;
            RecordCredits(updated.Value, account.Credits);
            failure = null;
            NotifyLowQuota();
        }
        catch (InvalidOperationException error) when (error.Message.StartsWith("Codex", StringComparison.Ordinal) ||
                                                      error.Message.StartsWith("请先", StringComparison.Ordinal) ||
                                                      error.Message.StartsWith("找不到", StringComparison.Ordinal))
        {
            failure = error.Message;
        }
        catch (Exception)
        {
            failure = "暂时无法连接 Codex 用量接口。";
        }
        await local;
        busy = false;
        if (panel.IsDisposed) return;
        refresh.Enabled = true;
        UpdateRefreshButton();
        if (panel.Visible) Render();
        if (tokenDay != Today) await RefreshAsync();
    }

    private void IdentifyCreditsPool(string? pool)
    {
        if (pool == creditsPool) return;
        creditsPool = pool;
        creditsDay = null;
        if (pool is not null)
        {
            try
            {
                using var settings = Registry.CurrentUser.OpenSubKey(SettingsKey);
                if (settings?.GetValue("CreditsDay." + pool) is string stored)
                    creditsDay = JsonSerializer.Deserialize<CreditsDay>(stored);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or JsonException)
            {
                // A missing or unreadable snapshot starts a new baseline.
            }
        }
        if (!panel.IsDisposed && panel.Visible) Render();
    }

    private void RecordCredits(DateTimeOffset at, string? balance)
    {
        if (creditsPool is not { } pool || CreditsDay.ParseBalance(balance) is not { } amount) return;
        try
        {
            creditsDay = CreditsDay.Observe(creditsDay, at, amount);
            using var settings = Registry.CurrentUser.CreateSubKey(SettingsKey);
            settings.SetValue("CreditsDay." + pool, JsonSerializer.Serialize(creditsDay));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or OverflowException)
        {
            // Keep the in-memory estimate if this profile cannot save settings.
        }
    }

    private async Task UpdateTokensAsync(string home, DateOnly day)
    {
        try { tokens = await Task.Run(() => TokenUsage.Read(home, day, TimeZoneInfo.Local)); }
        catch (Exception) { tokens = null; }
        tokenDay = day;
        if (!panel.IsDisposed && panel.Visible) Render();
    }

    private void Render()
    {
        content.SuspendLayout();
        try
        {
            contentIndex = 0;
            AddRow("header", "订阅剩余量", theme.Foreground, titleFont,
                () => refreshButton = MakeButton(async (_, _) => await RefreshAsync()));
            StyleButton(refreshButton!);
            UpdateRefreshButton();
            if (failure is not null)
                AddText("failure", updated is null ? failure : failure + " 显示上次结果。", theme.Warning);
            if (account is null || account.Windows.Count == 0) AddText("empty-quota", "暂不可用", theme.Foreground);
            if (account is not null)
            {
                foreach (var window in account.Windows)
                {
                    var name = WindowName(window.Minutes);
                    if (window.Bucket != "codex") name = window.Bucket + " · " + name;
                    var reset = window.Reset?.ToLocalTime().ToString("MM-dd HH:mm") ?? "未知";
                    var accent = window.IsLow ? theme.Warning : theme.Accent;
                    var key = $"quota/{window.Bucket}/{window.Slot}";
                    var row = AddRow(key, name, theme.Foreground, panel.Font, () => new Label { AutoSize = true });
                    var value = (Label)row.GetControlFromPosition(1, 0)!;
                    value.Text = $"{window.Remaining}%";
                    value.ForeColor = accent;
                    var track = UseControl(key + "/track", () =>
                    {
                        var meter = new Panel { Height = 6 };
                        var bar = new Panel { Dock = DockStyle.Left };
                        meter.Controls.Add(bar);
                        meter.SizeChanged += (_, _) => bar.Width = meter.ClientSize.Width * (int)(meter.Tag ?? 0) / 100;
                        return meter;
                    });
                    track.BackColor = theme.Track;
                    track.AccessibleName = $"{name}剩余 {window.Remaining}%";
                    track.Tag = window.Remaining;
                    track.Controls[0].BackColor = accent;
                    track.Controls[0].Width = track.ClientSize.Width * window.Remaining / 100;
                    AddText(key + "/reset", $"重置 {reset}", theme.Muted);
                }
            }
            AddMetric("credits", "Credits 余额", account?.Credits ?? "暂不可用");
            var estimate = creditsDay is { } snapshot && snapshot.Last.Date == Today.ToDateTime(TimeOnly.MinValue)
                ? snapshot : null;
            AddMetric("daily-credits", "今日已用 Credits（估算）", estimate switch
            {
                { HasEstimate: true } => estimate.Estimate.ToString("0.############################", CultureInfo.InvariantCulture),
                not null => "等待下次刷新",
                _ => "暂不可用"
            });
            if (estimate is not null)
                AddText("daily-credits-time", $"自 {estimate.First:HH:mm} 起 · 更新于 {estimate.Last:HH:mm}", theme.Muted);
            var today = tokenDay == Today ? tokens : null;
            AddMetric("tokens", "本机今日 tokens", today is { Available: true } observed ? observed.Total.ToString("N0") : "暂不可用");
            if (today is { Available: true } current)
            {
                if (current.Partial) AddText("partial", "统计不完整", theme.Warning);
                AddButton("details", expanded ? "收起 Token 明细" : "展开 Token 明细", (_, _) => { expanded = !expanded; Render(); });
                if (expanded)
                {
                    AddText("input", $"输入 {current.Input:N0}    其中缓存 {current.Cached:N0}", theme.Muted);
                    AddText("output", $"输出 {current.Output:N0}", theme.Muted);
                }
            }
            AddText("updated", updated is { } time ? $"上次更新 {time:MM-dd HH:mm}" : "尚未成功获取账号用量", theme.Muted);
            AddButton("usage-page", "打开官方用量页", (_, _) => Process.Start(new ProcessStartInfo(
                "https://chatgpt.com/codex/settings/usage") { UseShellExecute = true }));
            foreach (var pair in contentControls.Where(pair => content.Controls.GetChildIndex(pair.Value) >= contentIndex).ToArray())
            {
                contentControls.Remove(pair.Key);
                pair.Value.Dispose();
            }
        }
        finally
        {
            ResizeContent();
            content.ResumeLayout();
        }
    }

    private void ResizeContent()
    {
        // Reserve vertical scrollbar space so showing it never introduces horizontal scrolling.
        var width = Math.Max(1, content.ClientSize.Width - content.Padding.Horizontal -
            SystemInformation.VerticalScrollBarWidth);
        content.SuspendLayout();
        try
        {
            foreach (Control child in content.Controls)
            {
                var available = Math.Max(1, width - child.Margin.Horizontal);
                if (child is Panel) child.Width = available;
                else if (child is Label) child.MaximumSize = new Size(available, 0);
            }
        }
        finally { content.ResumeLayout(); }
    }

    private static string WindowName(int minutes) => minutes switch
    {
        0 => "用量窗口",
        10080 => "每周",
        _ when minutes % 1440 == 0 => $"{minutes / 1440} 天",
        _ when minutes % 60 == 0 => $"{minutes / 60} 小时",
        _ => $"{minutes} 分钟"
    };

    private T UseControl<T>(string key, Func<T> create) where T : Control
    {
        if (!contentControls.TryGetValue(key, out var control))
        {
            control = create();
            contentControls.Add(key, control);
            content.Controls.Add(control);
        }
        if (content.Controls.GetChildIndex(control) != contentIndex)
            content.Controls.SetChildIndex(control, contentIndex);
        contentIndex++;
        return (T)control;
    }

    private void AddText(string key, string text, Color color)
    {
        var label = UseControl(key, () => new Label { AutoSize = true, Margin = new Padding(3, 5, 3, 4) });
        label.Text = text;
        label.ForeColor = color;
    }

    private void AddMetric(string key, string title, string value)
    {
        var separator = UseControl(key + "/separator", () => new Panel { Height = 1, Margin = new Padding(3, 8, 3, 5) });
        separator.BackColor = theme.Track;
        var row = AddRow(key, title, theme.Muted, panel.Font, () => new Label { AutoSize = true, Font = metricFont });
        row.GetControlFromPosition(1, 0)!.Text = value;
    }

    private TableLayoutPanel AddRow(string key, string title, Color color, Font font, Func<Control> createRight)
    {
        var row = UseControl(key, () =>
        {
            var layout = new TableLayoutPanel { Height = 32, ColumnCount = 2, RowCount = 1 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Font = font, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            var right = createRight();
            right.Anchor = AnchorStyles.Right;
            layout.Controls.Add(right, 1, 0);
            return layout;
        });
        var label = row.GetControlFromPosition(0, 0)!;
        label.Text = title;
        label.ForeColor = color;
        return row;
    }

    private void UpdateRefreshButton()
    {
        if (refreshButton is null) return;
        refreshButton.Text = busy ? "刷新中" : "刷新";
        refreshButton.Enabled = !busy;
    }

    private void AddButton(string key, string text, EventHandler action)
    {
        var button = UseControl(key, () => MakeButton(action));
        button.Text = text;
        StyleButton(button);
    }

    private void StyleButton(Button button)
    {
        button.BackColor = theme.Track;
        button.ForeColor = theme.Foreground;
        button.FlatAppearance.BorderColor = theme.Track;
        button.FlatAppearance.MouseOverBackColor = theme.Selected;
    }

    private static Button MakeButton(EventHandler action)
    {
        var button = new Button { AutoSize = true, FlatStyle = FlatStyle.Flat };
        button.Click += action;
        return button;
    }

    private void NotifyLowQuota()
    {
        if (account is null || !alerts.Checked || panel.IsDisposed) return;
        var now = DateTimeOffset.Now;
        var active = account.Windows.Where(w => w.Reset is null || w.Reset > now)
            .Select(w => (Window: w, Key: $"{w.Bucket}/{w.Slot}/{w.Reset?.ToUnixTimeSeconds()}")).ToArray();
        var changed = notified.RemoveWhere(key => long.TryParse(key.AsSpan(key.LastIndexOf('/') + 1), out var reset) &&
                                    reset <= now.ToUnixTimeSeconds());
        foreach (var entry in active.Where(entry => entry.Window.Reset is null && !entry.Window.IsLow))
            if (notified.Remove(entry.Key)) changed++;
        var newAlerts = active.Where(entry => entry.Window.IsLow && notified.Add(entry.Key)).ToArray();
        if (changed > 0 || newAlerts.Length > 0) SaveSettings();
        if (newAlerts.Length == 0) return;
        icon.ShowBalloonTip(5000, "Codex 剩余用量偏低",
            string.Join("、", newAlerts.Select(x => $"{WindowName(x.Window.Minutes)}剩余 {x.Window.Remaining}%")),
            ToolTipIcon.Warning);
    }

    private void SaveSettings()
    {
        try
        {
            using var settings = Registry.CurrentUser.CreateSubKey(SettingsKey);
            settings.SetValue("Alerts", alerts.Checked ? 1 : 0);
            settings.SetValue("FollowSystemTheme", followTheme.Checked ? 1 : 0);
            settings.SetValue("Notified", string.Join('\n', notified));
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            icon.ShowBalloonTip(5000, "Codex 用量", "设置仅在本次运行期间生效。", ToolTipIcon.Warning);
        }
    }

    private void SetStartup()
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(StartupKey);
            if (startup.Checked) run.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
            else run.DeleteValue(AppName, throwOnMissingValue: false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            startup.Checked = !startup.Checked;
            icon.ShowBalloonTip(5000, "Codex 用量", "无法更新登录启动设置。", ToolTipIcon.Warning);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            midnight.Dispose();
            icon.Dispose();
            panel.Dispose();
            appIcon.Dispose();
            trayIcon.Dispose();
            trayWarningIcon.Dispose();
            menu.Dispose();
            titleFont.Dispose();
            metricFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
