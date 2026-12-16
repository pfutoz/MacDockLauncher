using System;
using System.IO;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// Dockへポイッとドロップされたファイルやフォルダ、URL文字列を判別して DockItem に変換する係やで。
/// </summary>
public static class DropClassifier
{
    public static DockItem? FromFileSystemPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        string path = rawPath.Trim().Trim('"');

        if (Directory.Exists(path))
        {
            string name = new DirectoryInfo(path).Name;
            return new DockItem
            {
                Type = DockItemType.Folder,
                Title = string.IsNullOrWhiteSpace(name) ? path : name,
                TargetPath = path
            };
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".url" && File.Exists(path))
        {
            string? url = TryExtractUrlFromShortcut(path);
            if (!string.IsNullOrWhiteSpace(url))
            {
                return new DockItem
                {
                    Type = DockItemType.Url,
                    Title = Path.GetFileNameWithoutExtension(path),
                    TargetPath = url
                };
            }
        }

        if (File.Exists(path))
        {
            string title = Path.GetFileNameWithoutExtension(path);
            return new DockItem
            {
                Type = DockItemType.App,
                Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileName(path) : title,
                TargetPath = path,
                WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty
            };
        }

        return FromUrlText(path);
    }

    public static DockItem? FromUrlText(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return null;
        }

        string trimmed = rawText.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) &&
            (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
             uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
        {
            string title = string.IsNullOrWhiteSpace(uri.Host) ? trimmed : uri.Host;
            return new DockItem
            {
                Type = DockItemType.Url,
                Title = title,
                TargetPath = uri.ToString()
            };
        }

        return null;
    }

    private static string? TryExtractUrlFromShortcut(string urlFilePath)
    {
        try
        {
            foreach (string line in File.ReadLines(urlFilePath))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                {
                    return line[4..].Trim();
                }
            }
        }
        catch
        {
            // 読み込み失敗時はフォールバック
        }

        return null;
    }
}

