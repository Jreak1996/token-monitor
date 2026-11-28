using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

internal sealed partial class UsageWindow : Form
{
    private const int NcCalcSize = 0x0083;
    private const int NcHitTest = 0x0084;
    private const int NcMouseMove = 0x00A0;
    private const int NcMouseLeave = 0x02A2;
    private const int SettingChange = 0x001A;
    private const int ThemeChanged = 0x031A;
    private const int SysColorChange = 0x0015;
    private const int DwmCompositionChanged = 0x031E;
    private const int HitClient = 1;
    private const int HitCaption = 2;
    private const int HitClose = 20;
    private readonly PinButton pinButton = new() { Name = "pinButton", FlatStyle = FlatStyle.Flat, TabStop = true };
    private readonly ToolTip pinTip = new();
    private UsageTheme theme = UsageTheme.Dark;
    private bool themePending;
    private bool captionLayoutPending;
    private bool closeHot;

    public event EventHandler? SystemThemeChanged;

    public UsageWindow()
    {
        DoubleBuffered = true;
        pinButton.FlatAppearance.BorderSize = 0;
        pinButton.Click += (_, _) => { TopMost = !TopMost; RefreshPin(); };
        Controls.Add(pinButton);
        ApplyTheme(theme);
    }

    public void AttachContent(Control content)
    {
        Controls.Add(content);
        pinButton.BringToFront();
        LayoutCaption();
    }

    public void ApplyTheme(UsageTheme next)
    {
        theme = next;
        BackColor = next.Background;
        ForeColor = next.Foreground;
        ApplyNativeFrame();
        RefreshPin();
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyNativeFrame();
        SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x0037); // Preserve position, size and Z order, recalculate frame.
        LayoutCaption();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        LayoutCaption();
        QueueCaptionLayout();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) return;
        LayoutCaption();
        QueueCaptionLayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyNativeFrame();
        LayoutCaption();
        QueueCaptionLayout();
    }

    private void QueueCaptionLayout()
    {
        if (!IsHandleCreated || !Visible || captionLayoutPending || Disposing || IsDisposed) return;
        captionLayoutPending = true;
        BeginInvoke(() =>
        {
            captionLayoutPending = false;
            if (!IsDisposed && Visible) LayoutCaption();
        });
    }

    private void LayoutCaption()
    {
        if (pinButton is null) return;
        var border = ResizeBorder;
        var caption = CaptionHeight;
        Padding = new Padding(border.Width, caption, border.Width, border.Height);
        var native = NativeButtons;
        var width = LogicalToDeviceUnits(44);
        var top = Math.Max(border.Height, native.Top);
        pinButton.SetBounds(native.Left - width, top, width, Math.Max(1, Math.Min(caption, native.Bottom) - top));
        pinButton.GlyphOffsetY = (native.Top + native.Bottom) / 2f - (top + pinButton.Height / 2f);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var border = ResizeBorder;
        using var background = new SolidBrush(theme.Caption);
        e.Graphics.FillRectangle(background, 0, 0, ClientSize.Width, CaptionHeight);
        var iconSize = LogicalToDeviceUnits(16);
        var left = border.Width + LogicalToDeviceUnits(5);
        var y = border.Height + (CaptionHeight - border.Height - iconSize) / 2;
        if (Icon is { } icon) e.Graphics.DrawIcon(icon, new Rectangle(left, y, iconSize, iconSize));
        left += iconSize + LogicalToDeviceUnits(8);
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var text = new SolidBrush(theme.Foreground);
        using var format = new StringFormat { LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        e.Graphics.DrawString(Text, Font, text, new Rectangle(left, border.Height,
            Math.Max(1, pinButton.Left - left), CaptionHeight - border.Height), format);

        // The client-rendered glyph keeps contrast with the app palette. Its
        // hit target and close command are still the Windows caption button.
        var buttons = NativeButtons;
        if (closeHot)
        {
            using var hover = new SolidBrush(Color.FromArgb(171, 38, 46));
            e.Graphics.FillRectangle(hover, buttons);
        }
        using var stroke = new Pen(closeHot ? Color.White : theme.Foreground, LogicalToDeviceUnits(1));
        var cx = (buttons.Left + buttons.Right) / 2f;
        var cy = (buttons.Top + buttons.Bottom) / 2f;
        var half = LogicalToDeviceUnits(5);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawLine(stroke, cx - half, cy - half, cx + half, cy + half);
        e.Graphics.DrawLine(stroke, cx + half, cy - half, cx - half, cy + half);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == NcCalcSize)
        {
            message.Result = 0;
            return;
        }
        if (message.Msg == NcMouseMove)
            SetCloseHover(message.WParam == HitClose);
        else if (message.Msg is NcMouseLeave or 0x0200 or 0x0008)
            SetCloseHover(false);
        if (DwmDefWindowProc(message.HWnd, (uint)message.Msg, message.WParam, message.LParam, out var result) &&
            (message.Msg != NcHitTest || result != 0 && result != HitClient))
        {
            message.Result = result;
            return;
        }
        if (message.Msg == NcHitTest)
        {
            var packed = message.LParam.ToInt64();
            var point = PointToClient(new Point(unchecked((short)packed), unchecked((short)(packed >> 16))));
            message.Result = HitTest(point);
            return;
        }
        base.WndProc(ref message);
        if (message.Msg is SettingChange or ThemeChanged or SysColorChange)
        {
            if (IsHandleCreated && !themePending && !IsDisposed)
            {
                themePending = true;
                BeginInvoke(() =>
                {
                    themePending = false;
                    if (!IsDisposed) SystemThemeChanged?.Invoke(this, EventArgs.Empty);
                });
            }
        }
        if (message.Msg == DwmCompositionChanged)
        {
            ApplyNativeFrame();
            LayoutCaption();
        }
    }

    private void SetCloseHover(bool hovered)
    {
        if (closeHot == hovered) return;
        closeHot = hovered;
        if (hovered)
        {
            var tracking = new MouseTracking { Size = (uint)Marshal.SizeOf<MouseTracking>(),
                Flags = 0x00000012, Window = Handle }; // TME_NONCLIENT | TME_LEAVE
            TrackMouseEvent(ref tracking);
        }
        Invalidate(NativeButtons);
    }

    private int HitTest(Point point)
    {
        var border = ResizeBorder;
        var left = point.X < border.Width;
        var right = point.X >= ClientSize.Width - border.Width;
        if (point.Y < border.Height) return left ? 13 : right ? 14 : 12;
        if (point.Y >= ClientSize.Height - border.Height) return left ? 16 : right ? 17 : 15;
        if (left) return 10;
        if (right) return 11;
        if (pinButton.Bounds.Contains(point)) return HitClient;
        if (NativeButtons.Contains(point)) return HitClose;
        return point.Y < CaptionHeight ? HitCaption : HitClient;
    }

    private int CaptionHeight => ResizeBorder.Height + Math.Max(GetSystemMetricsForDpi(4, (uint)DeviceDpi), LogicalToDeviceUnits(30));
    private Size ResizeBorder => new(
        GetSystemMetricsForDpi(32, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi),
        GetSystemMetricsForDpi(33, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi));

    private Rectangle NativeButtons
    {
        get
        {
            var border = ResizeBorder;
            if (IsHandleCreated && Visible && DwmGetWindowAttribute(Handle, 5, out var bounds, Marshal.SizeOf<NativeRect>()) == 0 &&
                bounds.Right > bounds.Left && bounds.Bottom > bounds.Top && bounds.Left >= 0 &&
                bounds.Right <= ClientSize.Width && ClientSize.Width - bounds.Right <= border.Width * 2)
                return Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            var width = LogicalToDeviceUnits(46);
            return new Rectangle(ClientSize.Width - border.Width - width, border.Height, width, CaptionHeight - border.Height);
        }
    }

    private void ApplyNativeFrame()
    {
        if (!IsHandleCreated) return;
        var dark = theme.IsDark ? 1 : 0;
        var caption = ColorTranslator.ToWin32(theme.Caption);
        var text = ColorTranslator.ToWin32(theme.Foreground);
        var margins = new Margins { Top = CaptionHeight };
        DwmSetWindowAttribute(Handle, 20, in dark, sizeof(int));
        DwmSetWindowAttribute(Handle, 35, in caption, sizeof(int));
        DwmSetWindowAttribute(Handle, 36, in text, sizeof(int));
        DwmExtendFrameIntoClientArea(Handle, in margins);
    }

    private void RefreshPin()
    {
        var label = TopMost ? "取消置顶" : "置顶窗口";
        pinButton.AccessibleName = label;
        pinTip.SetToolTip(pinButton, label);
        pinButton.Pinned = TopMost;
        pinButton.ForeColor = TopMost ? theme.Foreground : theme.Muted;
        pinButton.BackColor = theme.Caption;
        pinButton.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) pinTip.Dispose();
        base.Dispose(disposing);
    }

    private sealed class PinButton : Button
    {
        internal bool Pinned;
        internal float GlyphOffsetY;

        protected override void OnPaint(PaintEventArgs e)
        {
            using var background = new SolidBrush(BackColor);
            e.Graphics.FillRectangle(background, e.ClipRectangle);
            var glyph = new PointF[] { new(-3.5f, -5.5f), new(3.5f, -5.5f), new(2, -3.5f), new(2, -0.5f),
                new(4, 1.5f), new(-4, 1.5f), new(-2, -0.5f), new(-2, -3.5f) };
            var state = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TranslateTransform(Width / 2f, Height / 2f + GlyphOffsetY);
            e.Graphics.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
            if (!Pinned) e.Graphics.RotateTransform(30);
            using var stroke = new Pen(ForeColor, 1.15f)
            {
                LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round
            };
            e.Graphics.DrawPolygon(stroke, glyph);
            e.Graphics.DrawLine(stroke, 0, 1.5f, 0, 6);
            e.Graphics.Restore(state);
            if (Focused && ShowFocusCues)
            {
                var halfWidth = LogicalToDeviceUnits(5);
                var baseline = Height - LogicalToDeviceUnits(2);
                e.Graphics.DrawLine(stroke, Width / 2 - halfWidth, baseline, Width / 2 + halfWidth, baseline);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTracking { public uint Size, Flags; public nint Window; public uint HoverTime; }

    [LibraryImport("dwmapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DwmDefWindowProc(nint hwnd, uint message, nint wParam, nint lParam, out nint result);
    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, uint attribute, out NativeRect value, int size);
    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, uint attribute, in int value, int size);
    [LibraryImport("dwmapi.dll")]
    private static partial int DwmExtendFrameIntoClientArea(nint hwnd, in Margins margins);
    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetricsForDpi(int index, uint dpi);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TrackMouseEvent(ref MouseTracking tracking);
}
