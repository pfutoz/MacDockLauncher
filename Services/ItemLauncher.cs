using System;
using System.Diagnostics;
using System.IO;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// Dock登録アイテム（アプリ・ショートカット・ClickOnce・フォルダ・URL）の起動、
/// 起動履歴の自動記録、およびエクスプローラーでの場所表示を行うサービスです。
/// </summary>
public static class ItemLauncher
{
    public static void Launch(DockItem item, bool forceAdmin = false)
    {
        if (item.Type == DockItemType.Separator || string.IsNullOrWhiteSpace(item.TargetPath))
        {
            return;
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

        Process.Start(psi);
        RecentHistoryService.RecordLaunch(item);
    }

    /// <summary>
    /// 指定したパスをエクスプローラーで開きます。ファイルの場合は選択状態で親フォルダを開きます。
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
}

