using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MacDockLauncher.Services;

public sealed class InstalledAppEntry
{
    public string Title { get; init; } = string.Empty;
    public string ShortcutPath { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;

    public string DisplayLabel => string.IsNullOrWhiteSpace(Category)
        ? Title
        : $"{Title}   [{Category}]";
}

/// <summary>
/// Windowsのスタートメニューをぐるっと探して、入ってるアプリ一覧（.lnk も ClickOnce の .appref-ms も！）を拾ってくる係やで。
/// </summary>
public static class InstalledAppsService
{
    private static readonly string[] ExcludedKeywords =
    {
        "uninstall", "アンインストール", "削除", "readme", "help", "ヘルプ", "ライセンス", "license"
    };

    public static List<InstalledAppEntry> GetInstalledApps()
    {
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };

        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<InstalledAppEntry>();

        foreach (string rootDir in dirs)
        {
            if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            {
                continue;
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(rootDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith(".appref-ms", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                continue;
            }

            foreach (string file in files)
            {
                string title = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(title) || IsExcluded(title))
                {
                    continue;
                }

                if (!seenTitles.Add(title))
                {
                    continue;
                }

                string parent = Path.GetDirectoryName(file) ?? string.Empty;
                string category = string.Equals(parent, rootDir, StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : new DirectoryInfo(parent).Name;

                result.Add(new InstalledAppEntry
                {
                    Title = title,
                    ShortcutPath = file,
                    Category = category
                });
            }
        }

        return result
            .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static InstalledAppEntry? FindFirstMatch(
        IReadOnlyList<InstalledAppEntry> apps,
        params string[] exactOrContainsPatterns)
    {
        // まず完全一致を優先
        foreach (string pattern in exactOrContainsPatterns)
        {
            InstalledAppEntry? exact = apps.FirstOrDefault(a =>
                a.Title.Equals(pattern, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                return exact;
            }
        }

        // 次に部分一致
        foreach (string pattern in exactOrContainsPatterns)
        {
            InstalledAppEntry? partial = apps.FirstOrDefault(a =>
                a.Title.Contains(pattern, StringComparison.OrdinalIgnoreCase));
            if (partial is not null)
            {
                return partial;
            }
        }

        return null;
    }

    private static bool IsExcluded(string title)
        => ExcludedKeywords.Any(k => title.Contains(k, StringComparison.OrdinalIgnoreCase));
}

