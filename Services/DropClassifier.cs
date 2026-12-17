using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// Dockへポイッとドロップされたファイルやフォルダ、ブラウザのURL・リンク情報を判別して DockItem に変換する係やで。
/// </summary>
public static class DropClassifier
{
    public const string MozUrlFormat = "text/x-moz-url";
    public const string UniformResourceLocatorWFormat = "UniformResourceLocatorW";
    public const string UniformResourceLocatorFormat = "UniformResourceLocator";
    public const string FileGroupDescriptorWFormat = "FileGroupDescriptorW";

    public static bool CanAcceptDrop(IDataObject data)
    {
        if (data is null)
        {
            return false;
        }

        return data.GetDataPresent(DataFormats.FileDrop) ||
               data.GetDataPresent(MozUrlFormat) ||
               data.GetDataPresent(UniformResourceLocatorWFormat) ||
               data.GetDataPresent(UniformResourceLocatorFormat) ||
               data.GetDataPresent(DataFormats.UnicodeText) ||
               data.GetDataPresent(DataFormats.Text);
    }

    public static List<DockItem> ExtractFromDataObject(IDataObject data)
    {
        var items = new List<DockItem>();
        if (data is null)
        {
            return items;
        }

        // 1. ローカルファイル・フォルダ・.url ショートカット
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (string file in files)
            {
                DockItem? dropped = FromFileSystemPath(file);
                if (dropped is not null)
                {
                    items.Add(dropped);
                }
            }

            if (items.Count > 0)
            {
                return items;
            }
        }

        // 2. Firefox / Chrome / Edge の text/x-moz-url ("URL\nTitle")
        if (data.GetDataPresent(MozUrlFormat))
        {
            if (TryExtractFromMozUrlObject(data.GetData(MozUrlFormat), out string url, out string title))
            {
                DockItem? item = FromUrlAndTitle(url, title);
                if (item is not null)
                {
                    items.Add(item);
                    return items;
                }
            }
        }

        // 3. ブラウザのアドレスバー・リンクドラッグ (UniformResourceLocatorW / Text + FileGroupDescriptorW)
        string? rawUrl = TryReadStringFormat(data, UniformResourceLocatorWFormat, Encoding.Unicode)
                         ?? TryReadStringFormat(data, UniformResourceLocatorFormat, Encoding.Default)
                         ?? (data.GetDataPresent(DataFormats.UnicodeText) ? data.GetData(DataFormats.UnicodeText) as string : null)
                         ?? (data.GetDataPresent(DataFormats.Text) ? data.GetData(DataFormats.Text) as string : null);

        if (!string.IsNullOrWhiteSpace(rawUrl))
        {
            string? virtualTitle = null;
            if (data.GetDataPresent(FileGroupDescriptorWFormat))
            {
                byte[]? descBytes = TryReadBytes(data.GetData(FileGroupDescriptorWFormat));
                if (descBytes is not null)
                {
                    virtualTitle = TryExtractTitleFromFileGroupDescriptorW(descBytes);
                }
            }

            DockItem? urlItem = FromUrlAndTitle(rawUrl, virtualTitle);
            if (urlItem is not null)
            {
                items.Add(urlItem);
            }
        }

        return items;
    }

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

    public static DockItem? FromUrlText(string rawText) => FromUrlAndTitle(rawText, null);

    public static DockItem? FromUrlAndTitle(string rawUrl, string? preferredTitle)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        string trimmed = rawUrl.Trim().TrimEnd('\0');
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) &&
            (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
             uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
        {
            string cleanTitle = (preferredTitle ?? string.Empty).Trim().TrimEnd('\0');
            if (string.IsNullOrWhiteSpace(cleanTitle))
            {
                cleanTitle = string.IsNullOrWhiteSpace(uri.Host) ? trimmed : uri.Host;
            }

            return new DockItem
            {
                Type = DockItemType.Url,
                Title = cleanTitle,
                TargetPath = uri.ToString()
            };
        }

        return null;
    }

    public static bool IsFallbackHostTitle(DockItem item)
    {
        if (item.Type != DockItemType.Url || string.IsNullOrWhiteSpace(item.TargetPath))
        {
            return false;
        }

        if (!Uri.TryCreate(item.TargetPath, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        string title = (item.Title ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(title) ||
               title.Equals(uri.Host, StringComparison.OrdinalIgnoreCase) ||
               title.Equals(item.TargetPath.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseMozUrlBytes(byte[] bytes, out string url, out string title)
    {
        url = string.Empty;
        title = string.Empty;
        if (bytes is null || bytes.Length < 4)
        {
            return false;
        }

        string text = Encoding.Unicode.GetString(bytes).TrimEnd('\0');
        return TryParseMozUrlString(text, out url, out title);
    }

    public static bool TryParseMozUrlString(string text, out string url, out string title)
    {
        url = string.Empty;
        title = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] lines = text.TrimEnd('\0')
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        if (lines.Length == 0)
        {
            return false;
        }

        url = lines[0].Trim();
        title = lines.Length > 1 ? lines[1].Trim() : string.Empty;
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
               (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// FILEGROUPDESCRIPTORW 構造体の先頭エントリの cFileName（オフセット76, UTF-16LE）から
    /// 仮想 .url ファイル名（＝ブラウザのページタイトル）を抽出します。
    /// </summary>
    public static string? TryExtractTitleFromFileGroupDescriptorW(byte[] descriptorBytes)
    {
        const int fileNameOffset = 76; // cItems(4) + FILEDESCRIPTORW header(72)
        if (descriptorBytes is null || descriptorBytes.Length < fileNameOffset + 4)
        {
            return null;
        }

        int count = BitConverter.ToInt32(descriptorBytes, 0);
        if (count <= 0)
        {
            return null;
        }

        int maxBytes = Math.Min(520, descriptorBytes.Length - fileNameOffset);
        int byteLen = 0;
        while (byteLen + 1 < maxBytes)
        {
            if (descriptorBytes[fileNameOffset + byteLen] == 0 &&
                descriptorBytes[fileNameOffset + byteLen + 1] == 0)
            {
                break;
            }
            byteLen += 2;
        }

        if (byteLen <= 0)
        {
            return null;
        }

        string fileName = Encoding.Unicode.GetString(descriptorBytes, fileNameOffset, byteLen).Trim();
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        if (fileName.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
        {
            fileName = fileName[..^4].Trim();
        }

        return string.IsNullOrWhiteSpace(fileName) ? null : fileName;
    }

    private static bool TryExtractFromMozUrlObject(object? raw, out string url, out string title)
    {
        if (raw is string s)
        {
            return TryParseMozUrlString(s, out url, out title);
        }

        byte[]? bytes = TryReadBytes(raw);
        if (bytes is not null)
        {
            return TryParseMozUrlBytes(bytes, out url, out title);
        }

        url = string.Empty;
        title = string.Empty;
        return false;
    }

    private static string? TryReadStringFormat(IDataObject data, string format, Encoding encoding)
    {
        if (!data.GetDataPresent(format))
        {
            return null;
        }

        object? raw = data.GetData(format);
        if (raw is string s)
        {
            return s.TrimEnd('\0');
        }

        byte[]? bytes = TryReadBytes(raw);
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        string decoded = encoding.GetString(bytes);
        int nulIdx = decoded.IndexOf('\0');
        return (nulIdx >= 0 ? decoded[..nulIdx] : decoded).Trim();
    }

    private static byte[]? TryReadBytes(object? raw)
    {
        if (raw is byte[] direct)
        {
            return direct;
        }

        if (raw is MemoryStream ms)
        {
            return ms.ToArray();
        }

        if (raw is Stream stream)
        {
            using var copy = new MemoryStream();
            if (stream.CanSeek)
            {
                stream.Position = 0;
            }
            stream.CopyTo(copy);
            return copy.ToArray();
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

