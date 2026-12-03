using System.Windows;
using System.Windows.Media;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using SystemColors = System.Windows.SystemColors;

namespace DesktopPresets.App.Services;

/// <summary>
/// Палитра оформления в стиле Zapret-AU (Modern Deep Slate).
/// </summary>
public static class ThemeManager
{
    public static void ApplyDarkTheme()
    {
        if (Application.Current is null)
        {
            return;
        }

        var res = Application.Current.Resources;

        var windowGradient = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        windowGradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#0B0F19"), 0.0));
        windowGradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#0B0F19"), 0.45));
        windowGradient.GradientStops.Add(new GradientStop(Colors.Black, 0.70));
        windowGradient.GradientStops.Add(new GradientStop(Colors.Black, 1.0));
        windowGradient.Freeze();
        res["ThemeWindowBackgroundBrush"] = windowGradient;

        SetBrush(res, "ThemeCardBackgroundBrush", "#151E2E");
        SetBrush(res, "ThemeCardBorderBrush", "#26354A");
        SetBrush(res, "ThemeInnerPanelBackgroundBrush", "#0B1120");
        SetBrush(res, "ThemeInnerPanelBorderBrush", "#1E293B");
        SetBrush(res, "ThemeTextPrimaryBrush", "#F8FAFC");
        SetBrush(res, "ThemeTextSecondaryBrush", "#94A3B8");
        SetBrush(res, "ThemeTextMutedBrush", "#64748B");
        SetBrush(res, "ThemeInputBackgroundBrush", "#0B1120");
        SetBrush(res, "ThemeInputForegroundBrush", "#F8FAFC");
        SetBrush(res, "ThemeInputBorderBrush", "#334155");
        SetBrush(res, "ThemeButtonBackgroundBrush", "#1E293B");
        SetBrush(res, "ThemeButtonForegroundBrush", "#F8FAFC");
        SetBrush(res, "ThemeButtonBorderBrush", "#475569");
        SetBrush(res, "ThemePrimaryButtonBgBrush", "#2563EB");
        SetBrush(res, "ThemePrimaryButtonBorderBrush", "#3B82F6");
        SetBrush(res, "ThemeListBoxItemHoverBrush", "#1E293B");
        SetBrush(res, "ThemeListBoxItemSelectedBrush", "#26354A");
        SetBrush(res, "ThemeButtonHoverBorderBrush", "#64748B");
        SetColorBrush(res, "ThemeButtonHoverOverlayBrush", Color.FromArgb(30, 255, 255, 255));
        SetColorBrush(res, "ThemeButtonPressedOverlayBrush", Color.FromArgb(35, 0, 0, 0));
        SetBrush(res, "ThemeScrollBarTrackBrush", "#0B1120");
        SetBrush(res, "ThemeScrollBarThumbBrush", "#334155");
        SetBrush(res, "ThemeScrollBarThumbHoverBrush", "#475569");
        SetBrush(res, "ThemeScrollBarThumbDraggingBrush", "#64748B");

        res[SystemColors.WindowBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0B1120"));
        res[SystemColors.WindowTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
        res[SystemColors.HighlightBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#26354A"));
        res[SystemColors.HighlightTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
        res[SystemColors.InactiveSelectionHighlightBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E293B"));
        res[SystemColors.InactiveSelectionHighlightTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        res[key] = new SolidColorBrush(color);
    }

    private static void SetColorBrush(ResourceDictionary res, string key, Color color)
    {
        res[key] = new SolidColorBrush(color);
    }
}
