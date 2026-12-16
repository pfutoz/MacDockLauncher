using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

public sealed class LaunchHistoryEntry
{
    public DockItemType Type { get; set; }
    public string Title { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public DateTime LastUsedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Dockから起動したアプリ・URL・ファイル・サーバーの履歴をこつこつJSONに記録しとく係やで。
/// </summary>
public static class RecentHistoryService
{
    private const int MaxStoredEntries = 80;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly object Sync = new();

    public static string GetHistoryFilePath()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MacDockLauncher");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "recent_history.json");
    }

    public static void RecordLaunch(DockItem item, string? customFilePath = null)
    {
        if (item.Type is DockItemType.Separator or DockItemType.Group ||
            string.IsNullOrWhiteSpace(item.TargetPath))
        {
            return;
        }

        string path = string.IsNullOrWhiteSpace(customFilePath) ? GetHistoryFilePath() : customFilePath;

        lock (Sync)
        {
            List<LaunchHistoryEntry> list = LoadInternal(path);
            list.RemoveAll(x => string.Equals(x.TargetPath, item.TargetPath, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, new LaunchHistoryEntry
            {
                Type = item.Type,
                Title = string.IsNullOrWhiteSpace(item.Title) ? item.TargetPath : item.Title,
                TargetPath = item.TargetPath,
                LastUsedUtc = DateTime.UtcNow
            });

            if (list.Count > MaxStoredEntries)
            {
                list.RemoveRange(MaxStoredEntries, list.Count - MaxStoredEntries);
            }

            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(path, JsonSerializer.Serialize(list, JsonOptions));
            }
            catch
            {
                // 書き込み失敗時は無視
            }
        }
    }

    public static List<LaunchHistoryEntry> Load(string? customFilePath = null)
    {
        string path = string.IsNullOrWhiteSpace(customFilePath) ? GetHistoryFilePath() : customFilePath;
        lock (Sync)
        {
            return LoadInternal(path);
        }
    }

    private static List<LaunchHistoryEntry> LoadInternal(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<List<LaunchHistoryEntry>>(json, JsonOptions) ?? new();
            }
        }
        catch
        {
            // 破損時は空リスト
        }
        return new List<LaunchHistoryEntry>();
    }
}

