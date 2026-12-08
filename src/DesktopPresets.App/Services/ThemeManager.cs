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

        var windowGradient = CreateSoftGradient(
            ("#0B0F19", 0.0),
            ("#0B0F19", 0.20),
            ("#070A12", 0.60),
            ("#04060B", 0.90),
            ("#04060B", 1.0));
        res["ThemeWindowBackgroundBrush"] = windowGradient;

        var cardGradient = CreateSoftGradient(
            ("#151E2E", 0.0),
            ("#151E2E", 0.25),
            ("#101725", 0.65),
            ("#0B101B", 0.95),
            ("#0B101B", 1.0));
        res["ThemeCardBackgroundBrush"] = cardGradient;

        SetBrush(res, "ThemeCardBorderBrush", "#26354A");

        var innerGradient = CreateSoftGradient(
            ("#0B1120", 0.0),
            ("#0B1120", 0.25),
            ("#080D1A", 0.65),
            ("#060913", 0.95),
            ("#060913", 1.0));
        res["ThemeInnerPanelBackgroundBrush"] = innerGradient;
        SetBrush(res, "ThemeInnerPanelBorderBrush", "#1E293B");
        SetBrush(res, "ThemeTextPrimaryBrush", "#F8FAFC");
        SetBrush(res, "ThemeTextSecondaryBrush", "#94A3B8");
        SetBrush(res, "ThemeTextMutedBrush", "#8496AD");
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

        res[SystemColors.WindowBrushKey] = CreateFrozenSolidBrush("#0B1120");
        res[SystemColors.WindowTextBrushKey] = CreateFrozenSolidBrush("#F8FAFC");
        res[SystemColors.HighlightBrushKey] = CreateFrozenSolidBrush("#26354A");
        res[SystemColors.HighlightTextBrushKey] = CreateFrozenSolidBrush("#F8FAFC");
        res[SystemColors.InactiveSelectionHighlightBrushKey] = CreateFrozenSolidBrush("#1E293B");
        res[SystemColors.InactiveSelectionHighlightTextBrushKey] = CreateFrozenSolidBrush("#F8FAFC");
    }

    private static SolidColorBrush CreateFrozenSolidBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateSoftGradient(params (string Hex, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };

        foreach (var (hex, offset) in stops)
        {
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(hex), offset));
        }

        brush.Freeze();
        return brush;
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        res[key] = brush;
    }

    private static void SetColorBrush(ResourceDictionary res, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }
}
