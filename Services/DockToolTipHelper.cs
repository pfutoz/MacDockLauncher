using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace MacDockLauncher.Services;

public sealed record ShortcutTargetInfo(
    string TargetPath,
    string Arguments,
    string Description);

/// <summary>
/// Dock本体およびグループ展開（ファン / グリッド / リスト）共通の2段階ツールチップ生成ヘルパーやで。
/// ・1段階目（430ms後）: アイコン名を表示
/// ・2段階目（さらに800ms後）: フルパスを展開表示（.lnkショートカットなら元ファイルのパス・更新日時・サイズを表示）
/// </summary>
public static class DockToolTipHelper
{
    public const int InitialShowDelayMs = 430;
    public const int FullPathRevealDelayMs = 800;
    public const int BetweenShowDelayMs = 150;
    public const int ShowDurationMs = 15000;

    private static readonly ConcurrentDictionary<string, ShortcutTargetInfo?> ShortcutCache = new(StringComparer.OrdinalIgnoreCase);

    public static void AttachTwoStageToolTip(FrameworkElement target, string title, string? targetPath)
    {
        if (target is null)
        {
            return;
        }

        target.ToolTip = CreateTwoStageToolTip(title, targetPath);
        ToolTipService.SetInitialShowDelay(target, InitialShowDelayMs);
        ToolTipService.SetBetweenShowDelay(target, BetweenShowDelayMs);
        ToolTipService.SetShowDuration(target, ShowDurationMs);
    }

    public static ToolTip CreateStyledToolTip(string text)
    {
        return new ToolTip
        {
            Content = text,
            Background = new SolidColorBrush(Color.FromArgb(240, 15, 23, 42)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold
        };
    }

    public static ToolTip CreateTwoStageToolTip(string title, string? targetPath)
    {
        string detailText = FormatDetailText(targetPath);
        if (string.IsNullOrWhiteSpace(detailText) ||
            string.Equals(title?.Trim(), detailText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return CreateStyledToolTip(title ?? string.Empty);
        }

        var titleBlock = new TextBlock
        {
            Text = title ?? string.Empty,
            Foreground = Brushes.White,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold
        };

        var pathBlock = new TextBlock
        {
            Text = detailText,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 11.0,
            FontWeight = FontWeights.Normal,
            Margin = new Thickness(0, 3, 0, 0),
            MaxWidth = 460,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        var panel = new StackPanel { Orientation = Orientation.Vertical };
        panel.Children.Add(titleBlock);
        panel.Children.Add(pathBlock);

        var tip = new ToolTip
        {
            Content = panel,
            Background = new SolidColorBrush(Color.FromArgb(240, 15, 23, 42)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6)
        };

        var expandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(FullPathRevealDelayMs) };
        expandTimer.Tick += (_, _) =>
        {
            expandTimer.Stop();
            pathBlock.Visibility = Visibility.Visible;
        };

        tip.Opened += (_, _) =>
        {
            pathBlock.Visibility = Visibility.Collapsed;
            expandTimer.Stop();
            expandTimer.Start();
        };

        tip.Closed += (_, _) =>
        {
            expandTimer.Stop();
            pathBlock.Visibility = Visibility.Collapsed;
        };

        return tip;
    }

    /// <summary>
    /// 2段階目で表示する詳細テキストを構築するで。
    /// .lnk ショートカットの場合はリンク先（オリジナルファイル／フォルダ）のパスとファイル情報を返すで！
    /// </summary>
    public static string FormatDetailText(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return string.Empty;
        }

        string trimmed = targetPath.Trim().Trim('"');
        if (trimmed.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            ShortcutTargetInfo? info = ResolveShortcutInfo(trimmed);
            if (info is not null && !string.IsNullOrWhiteSpace(info.TargetPath))
            {
                string orig = info.TargetPath;
                string withArgs = string.IsNullOrWhiteSpace(info.Arguments)
                    ? orig
                    : $"{orig} {info.Arguments}";

                try
                {
                    if (File.Exists(orig))
                    {
                        var fi = new FileInfo(orig);
                        string sizeText = AutoUpdateService.FormatBytes(fi.Length);
                        return $"元ファイル: {withArgs}\n更新日時: {fi.LastWriteTime:yyyy/MM/dd HH:mm}  ({sizeText})";
                    }

                    if (Directory.Exists(orig))
                    {
                        return $"元フォルダ: {orig}";
                    }
                }
                catch
                {
                    // ファイル情報取得不可時はパスのみ表示
                }

                return $"リンク先: {withArgs}";
            }
        }

        return trimmed;
    }

    public static ShortcutTargetInfo? ResolveShortcutInfo(string? lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) ||
            !lnkPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return ShortcutCache.GetOrAdd(lnkPath, static path =>
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var link = (IShellLinkW)new ShellLinkCom();
                try
                {
                    ((IPersistFile)link).Load(path, 0);
                    var targetSb = new StringBuilder(1024);
                    link.GetPath(targetSb, targetSb.Capacity, IntPtr.Zero, 0);
                    string target = targetSb.ToString().Trim();

                    var argsSb = new StringBuilder(1024);
                    link.GetArguments(argsSb, argsSb.Capacity);
                    string args = argsSb.ToString().Trim();

                    var descSb = new StringBuilder(1024);
                    link.GetDescription(descSb, descSb.Capacity);
                    string desc = descSb.ToString().Trim();

                    if (string.IsNullOrWhiteSpace(target))
                    {
                        return null;
                    }

                    return new ShortcutTargetInfo(target, args, desc);
                }
                finally
                {
                    Marshal.ReleaseComObject(link);
                }
            }
            catch
            {
                return null;
            }
        });
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCom { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
    }
}
