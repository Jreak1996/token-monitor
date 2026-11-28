using Microsoft.Win32;

internal sealed record UsageTheme(bool IsDark, Color Background, Color Foreground, Color Muted,
    Color Accent, Color Track, Color Warning, Color Caption, Color Selected)
{
    internal static readonly UsageTheme Dark = new(true, Color.FromArgb(24, 43, 37),
        Color.FromArgb(241, 245, 237), Color.FromArgb(173, 193, 182), Color.FromArgb(167, 235, 193),
        Color.FromArgb(50, 73, 64), Color.Khaki, Color.FromArgb(30, 52, 44), Color.FromArgb(50, 91, 73));

    internal static readonly UsageTheme Light = new(false, Color.FromArgb(247, 250, 246),
        Color.FromArgb(24, 43, 37), Color.FromArgb(72, 99, 88), Color.FromArgb(36, 100, 70),
        Color.FromArgb(217, 230, 222), Color.FromArgb(138, 87, 13), Color.FromArgb(229, 239, 231),
        Color.FromArgb(199, 229, 210));

    internal static UsageTheme Resolve(bool followSystem)
    {
        if (!followSystem) return Dark;
        if (SystemInformation.HighContrast)
            return new(false, SystemColors.Window, SystemColors.WindowText, SystemColors.WindowText,
                SystemColors.Highlight, SystemColors.Control, SystemColors.WindowText,
                SystemColors.Control, SystemColors.Control);
        var mode = Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1);
        return mode is 0 ? Dark : Light;
    }
}
