using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class LogColorsTests
{
    private static readonly LogLevel[] Levels = Enum.GetValues<LogLevel>();

    [Fact]
    public void Each_shown_level_has_its_own_badge()
    {
        var shown = new[] { LogLevel.Debug, LogLevel.Info, LogLevel.Default, LogLevel.Error, LogLevel.Fault };
        var badges = shown.Select(l => (LogColors.BadgeBackground(l), LogColors.BadgeForeground(l))).ToList();

        Assert.Equal(badges.Count, badges.Distinct().Count());
    }

    [Fact]
    public void Error_is_caution_and_fault_is_critical()
    {
        Assert.Equal("SystemFillColorCautionBrush", LogColors.Line(LogLevel.Error));
        Assert.Equal("SystemFillColorCautionBackgroundBrush", LogColors.BadgeBackground(LogLevel.Error));
        Assert.Equal("SystemFillColorCriticalBrush", LogColors.Line(LogLevel.Fault));
        Assert.Equal("SystemFillColorCriticalBrush", LogColors.BadgeBackground(LogLevel.Fault));
        Assert.Equal("TextOnAccentFillColorPrimaryBrush", LogColors.BadgeForeground(LogLevel.Fault));
    }

    [Fact]
    public void Info_is_the_attention_color_on_the_whole_line()
    {
        Assert.Equal("SystemFillColorAttentionBrush", LogColors.BadgeForeground(LogLevel.Info));
        Assert.Equal("SystemFillColorAttentionBrush", LogColors.Line(LogLevel.Info));
    }

    [Fact]
    public void Each_shown_level_colors_its_line_differently()
    {
        var shown = new[] { LogLevel.Debug, LogLevel.Info, LogLevel.Default, LogLevel.Error, LogLevel.Fault };

        Assert.Equal(shown.Length, shown.Select(LogColors.Line).Distinct().Count());
    }

    [Fact]
    public void Notice_keeps_the_plain_text_color()
    {
        Assert.Equal("TextFillColorPrimaryBrush", LogColors.Line(LogLevel.Default));
    }

    [Fact]
    public void Debug_is_dimmed()
    {
        Assert.Equal("TextFillColorTertiaryBrush", LogColors.BadgeForeground(LogLevel.Debug));
        Assert.Equal("TextFillColorSecondaryBrush", LogColors.Line(LogLevel.Debug));
    }

    [Fact]
    public void Every_level_names_a_theme_brush_or_no_background()
    {
        foreach (var level in Levels)
        {
            Assert.EndsWith("Brush", LogColors.BadgeForeground(level));
            Assert.EndsWith("Brush", LogColors.Line(level));
            Assert.True(LogColors.BadgeBackground(level) is null or { Length: > 0 });
        }
    }
}
