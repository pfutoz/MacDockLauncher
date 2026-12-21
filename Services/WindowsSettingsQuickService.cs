using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

public sealed record WindowsQuickSettingEntry(
    string Title,
    string TargetPath,
    string PrimaryHex,
    string SecondaryHex,
    string Glyph);

/// <summary>
/// Dock右端から3番目に常設する「Windowsの設定」クイックハブの中身（よく使う設定14選）を提供するサービスやで。
/// </summary>
public static class WindowsSettingsQuickService
{
    private static readonly ConcurrentDictionary<string, ImageSource> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<WindowsQuickSettingEntry> QuickEntries { get; } = new[]
    {
        new WindowsQuickSettingEntry("ディスプレイ（解像度・拡大縮小）", "ms-settings:display", "#1D4ED8", "#3B82F6", "🖥"),
        new WindowsQuickSettingEntry("サウンド（出力・マイク・音量）", "ms-settings:sound", "#0F766E", "#14B8A6", "🔊"),
        new WindowsQuickSettingEntry("Wi-Fi / ネットワーク", "ms-settings:network-status", "#0369A1", "#38BDF8", "📶"),
        new WindowsQuickSettingEntry("Bluetooth とデバイス", "ms-settings:bluetooth", "#2563EB", "#60A5FA", "BT"),
        new WindowsQuickSettingEntry("プリンターとスキャナー", "ms-settings:printers", "#475569", "#94A3B8", "🖨"),
        new WindowsQuickSettingEntry("インストールされているアプリ", "ms-settings:appsfeatures", "#6D28D9", "#8B5CF6", "📦"),
        new WindowsQuickSettingEntry("スタートアップアプリ", "ms-settings:startupapps", "#059669", "#10B981", "🚀"),
        new WindowsQuickSettingEntry("ストレージ（空き容量・掃除）", "ms-settings:storagesense", "#B45309", "#F59E0B", "💾"),
        new WindowsQuickSettingEntry("Windows Update", "ms-settings:windowsupdate", "#0284C7", "#0EA5E9", "🔄"),
        new WindowsQuickSettingEntry("電源・スリープ・バッテリー", "ms-settings:powersleep", "#15803D", "#22C55E", "🔋"),
        new WindowsQuickSettingEntry("個人用設定（壁紙・テーマ・タスクバー）", "ms-settings:personalization", "#BE185D", "#EC4899", "🎨"),
        new WindowsQuickSettingEntry("プライバシーとセキュリティ", "ms-settings:privacy", "#334155", "#64748B", "🛡"),
        new WindowsQuickSettingEntry("コントロールパネル（旧設定）", "control.exe", "#1E3A8A", "#2563EB", "CP"),
        new WindowsQuickSettingEntry("Windows 設定トップを開く", "ms-settings:", "#1E40AF", "#60A5FA", "⚙")
    };

    public static List<DockItem> BuildQuickDockItems()
    {
        return QuickEntries.Select(e => new DockItem
        {
            Id = "__WINSET__" + e.TargetPath,
            Type = DockItemType.App,
            Title = e.Title,
            TargetPath = e.TargetPath
        }).ToList();
    }

    public static ImageSource? TryGetQuickSettingIcon(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return null;
        }

        WindowsQuickSettingEntry? entry = QuickEntries.FirstOrDefault(e =>
            e.TargetPath.Equals(targetPath.Trim(), StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return null;
        }

        return IconCache.GetOrAdd(entry.TargetPath, _ => CreateTileIcon(entry));
    }

    private static ImageSource CreateTileIcon(WindowsQuickSettingEntry entry)
    {
        var group = new DrawingGroup();

        Color primary = (Color)ColorConverter.ConvertFromString(entry.PrimaryHex);
        Color secondary = (Color)ColorConverter.ConvertFromString(entry.SecondaryHex);

        var bgBrush = new LinearGradientBrush(secondary, primary, 45.0);
        group.Children.Add(new GeometryDrawing(
            bgBrush,
            new Pen(new SolidColorBrush(Color.FromArgb(105, 255, 255, 255)), 1.5),
            new RectangleGeometry(new Rect(4, 4, 56, 56), 15, 15)));

        var glossBrush = new LinearGradientBrush(
            Color.FromArgb(80, 255, 255, 255),
            Color.FromArgb(0, 255, 255, 255),
            90.0);
        group.Children.Add(new GeometryDrawing(
            glossBrush,
            null,
            new RectangleGeometry(new Rect(6, 6, 52, 26), 13, 13)));

        double fontSize = entry.Glyph.Length <= 2 ? 24.0 : 18.0;
        var formatted = new FormattedText(
            entry.Glyph,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Symbol, Segoe UI Emoji, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            fontSize,
            Brushes.White,
            1.0);

        double tx = (64.0 - formatted.Width) / 2.0;
        double ty = (64.0 - formatted.Height) / 2.0;
        Geometry textGeo = formatted.BuildGeometry(new Point(tx, ty));
        group.Children.Add(new GeometryDrawing(Brushes.White, null, textGeo));

        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }
}
