namespace IosDevSetup.Services;

/// <summary>The theme brushes (by resource key) a log line wears for its level: one look per level, so the
/// level reads at a glance. Error is the caution color, not red: it is also idevicesyslog's Warning, and
/// red is left to faults.</summary>
public static class LogColors
{
    /// <summary>Behind the level's name; null for none.</summary>
    public static string? BadgeBackground(LogLevel level) => level switch
    {
        LogLevel.Info => "SystemFillColorAttentionBackgroundBrush",
        LogLevel.Default => "SystemFillColorNeutralBackgroundBrush",
        LogLevel.Error => "SystemFillColorCautionBackgroundBrush",
        LogLevel.Fault => "SystemFillColorCriticalBrush",
        _ => null,
    };

    /// <summary>The level's name.</summary>
    public static string BadgeForeground(LogLevel level) => level switch
    {
        LogLevel.Debug => "TextFillColorTertiaryBrush",
        LogLevel.Info => "SystemFillColorAttentionBrush",
        LogLevel.Error => "SystemFillColorCautionBrush",
        LogLevel.Fault => "TextOnAccentFillColorPrimaryBrush",
        _ => "TextFillColorSecondaryBrush",
    };

    /// <summary>The message's text.</summary>
    public static string Message(LogLevel level) => level switch
    {
        LogLevel.Debug => "TextFillColorSecondaryBrush",
        LogLevel.Error => "SystemFillColorCautionBrush",
        LogLevel.Fault => "SystemFillColorCriticalBrush",
        _ => "TextFillColorPrimaryBrush",
    };
}
