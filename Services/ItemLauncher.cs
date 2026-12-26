using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// Dockに登録されたアプリ・ショートカット・ClickOnce・フォルダ・URLを起動したり、
/// 起動完了を監視してバウンスアニメーションを止めたり、エクスプローラーで場所を開いたりする実行係やで。
/// </summary>
public static class ItemLauncher
{
    public static void Launch(DockItem item, bool forceAdmin = false)
    {
        _ = LaunchWithProcess(item, forceAdmin);
    }

    /// <summary>
    /// アイテムを起動して、起動できた Process（シェル経由で取れんときは null）を返すで。
    /// </summary>
    public static Process? LaunchWithProcess(DockItem item, bool forceAdmin = false)
    {
        if (item.Type == DockItemType.Separator || string.IsNullOrWhiteSpace(item.TargetPath))
        {
            return null;
        }

        if (item.TargetPath.StartsWith(InstalledAppsService.ShellAppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var shellPsi = new ProcessStartInfo("explorer.exe", item.TargetPath)
            {
                UseShellExecute = true
            };
            Process? shellProc = Process.Start(shellPsi);
            RecentHistoryService.RecordLaunch(item);
            return shellProc;
        }

        var psi = new ProcessStartInfo
        {
            FileName = item.TargetPath,
            Arguments = item.Arguments ?? string.Empty,
            UseShellExecute = true
        };

        if (!string.IsNullOrWhiteSpace(item.WorkingDirectory) && Directory.Exists(item.WorkingDirectory))
        {
            psi.WorkingDirectory = item.WorkingDirectory;
        }
        else if (item.Type == DockItemType.App && File.Exists(item.TargetPath))
        {
            psi.WorkingDirectory = Path.GetDirectoryName(item.TargetPath) ?? string.Empty;
        }

        if ((item.RunAsAdmin || forceAdmin) && item.Type == DockItemType.App)
        {
            psi.Verb = "runas";
        }

        Process? process = Process.Start(psi);
        RecentHistoryService.RecordLaunch(item);
        return process;
    }

    /// <summary>
    /// 起動したアプリのウィンドウが画面に出てくるまで裏でそっと見守るで。
    /// どんな爆速アプリでも最低2回くらいはぴょこんぴょこん跳ねて、最大8秒で必ず着地する安心設計や！
    /// </summary>
    public static async Task WaitUntilLaunchedReadyAsync(
        Process? process,
        IntPtr previousForegroundHwnd,
        int minBounceMs = 1150,
        int maxBounceMs = 8000)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            while (sw.ElapsedMilliseconds < maxBounceMs)
            {
                bool ready = false;

                if (process is not null)
                {
                    try
                    {
                        process.Refresh();
                        if (process.HasExited)
                        {
                            // .lnk や既存ブラウザへのタブ追加など、すぐ終了するランチャー系は前面変化を待つで
                            if (GetForegroundWindow() != previousForegroundHwnd && GetForegroundWindow() != IntPtr.Zero)
                            {
                                ready = true;
                            }
                            else if (sw.ElapsedMilliseconds >= minBounceMs + 400)
                            {
                                ready = true;
                            }
                        }
                        else if (process.MainWindowHandle != IntPtr.Zero)
                        {
                            ready = true;
                        }
                    }
                    catch
                    {
                        ready = sw.ElapsedMilliseconds >= minBounceMs;
                    }
                }
                else
                {
                    // URL や特殊シェルなど Process が null の場合は前面ウィンドウ変化で起動完了とみなすで
                    IntPtr currentFg = GetForegroundWindow();
                    if (currentFg != IntPtr.Zero && currentFg != previousForegroundHwnd)
                    {
                        ready = true;
                    }
                    else if (sw.ElapsedMilliseconds >= minBounceMs + 600)
                    {
                        ready = true;
                    }
                }

                if (ready && sw.ElapsedMilliseconds >= minBounceMs)
                {
                    break;
                }

                await Task.Delay(80).ConfigureAwait(false);
            }
        }
        finally
        {
            process?.Dispose();
        }
    }

    /// <summary>
    /// 今の前面ウィンドウハンドルを取るヘルパーやで（起動前後の比較用）。
    /// </summary>
    public static IntPtr CaptureCurrentForegroundWindow() => GetForegroundWindow();

    /// <summary>
    /// 指定したパスをエクスプローラーで開くで。ファイルの場合は選択状態にして親フォルダを開いたるわ！
    /// </summary>
    public static void OpenInExplorer(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return;
        }

        string path = targetPath.Trim();
        if (Directory.Exists(path) || RecentItemsService.IsUncPath(path) && string.IsNullOrEmpty(Path.GetExtension(path)))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            return;
        }

        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            return;
        }

        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{parent}\"") { UseShellExecute = true });
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
