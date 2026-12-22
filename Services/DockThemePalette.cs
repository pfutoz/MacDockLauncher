using System;
using System.Windows.Media;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// ダーク／ライトグラスおよび 2代目 iMac G3（5色キャンディカラー）のすりガラス配色を提供するパレットやで。
/// </summary>
public static class DockThemePalette
{
    public static Brush GetDockBackground(DockTheme theme, double opacity)
    {
        byte alpha = (byte)Math.Round(Math.Clamp(opacity, 0.25, 0.98) * 255);
        return theme switch
        {
            DockTheme.LightGlass => new SolidColorBrush(Color.FromArgb(alpha, 248, 250, 252)),
            DockTheme.ImacStrawberry => CreateCandyGlassBrush(alpha, Color.FromRgb(225, 29, 116), Color.FromRgb(157, 23, 77)),
            DockTheme.ImacBlueberry => CreateCandyGlassBrush(alpha, Color.FromRgb(37, 99, 235), Color.FromRgb(30, 58, 138)),
            DockTheme.ImacTangerine => CreateCandyGlassBrush(alpha, Color.FromRgb(234, 88, 12), Color.FromRgb(154, 52, 18)),
            DockTheme.ImacGrape => CreateCandyGlassBrush(alpha, Color.FromRgb(124, 58, 237), Color.FromRgb(76, 29, 149)),
            DockTheme.ImacLime => CreateCandyGlassBrush(alpha, Color.FromRgb(101, 163, 13), Color.FromRgb(54, 83, 20)),
            _ => new SolidColorBrush(Color.FromArgb(alpha, 22, 32, 50))
        };
    }

    public static Brush GetDockBorderBrush(DockTheme theme) => theme switch
    {
        DockTheme.LightGlass => new SolidColorBrush(Color.FromArgb(120, 148, 163, 184)),
        DockTheme.ImacStrawberry => new SolidColorBrush(Color.FromArgb(145, 251, 207, 232)),
        DockTheme.ImacBlueberry => new SolidColorBrush(Color.FromArgb(145, 186, 230, 253)),
        DockTheme.ImacTangerine => new SolidColorBrush(Color.FromArgb(145, 254, 215, 170)),
        DockTheme.ImacGrape => new SolidColorBrush(Color.FromArgb(145, 221, 214, 254)),
        DockTheme.ImacLime => new SolidColorBrush(Color.FromArgb(145, 217, 249, 157)),
        _ => new SolidColorBrush(Color.FromArgb(95, 255, 255, 255))
    };

    public static Brush GetPopupBackground(DockTheme theme)
        => GetDockBackground(theme, opacity: 0.93);

    public static Brush GetPopupBorderBrush(DockTheme theme)
        => GetDockBorderBrush(theme);

    private static Brush CreateCandyGlassBrush(byte alpha, Color topColor, Color bottomColor)
    {
        var brush = new LinearGradientBrush(
            Color.FromArgb(alpha, topColor.R, topColor.G, topColor.B),
            Color.FromArgb(alpha, bottomColor.R, bottomColor.G, bottomColor.B),
            90.0);
        brush.Freeze();
        return brush;
    }
}
