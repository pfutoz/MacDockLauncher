using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace MacDockLauncher.Services;

public enum AppSourceKind
{
    TaskbarPinned,
    Startup,
    StartMenuPinned,
    StartMenu
}

public sealed class InstalledAppEntry
{
    public string Title { get; init; } = string.Empty;
    public string ShortcutPath { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public AppSourceKind Source { get; init; } = AppSourceKind.StartMenu;

    public string DisplayLabel => string.IsNullOrWhiteSpace(Category)
        ? Title
        : $"{Title}   [{Category}]";
}

/// <summary>
/// Windowsのタスクバーピン留め・スタートアップ・スタートメニュー（アプリ一覧）をそれぞれ独立してスキャンする係やで。
/// </summary>
public static class InstalledAppsService
{
    private static readonly string[] ExcludedKeywords =
    {
        "uninstall", "アンインストール", "削除", "readme", "help", "ヘルプ", "ライセンス", "license"
    };

    public static string GetTaskbarPinnedDirectory()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");

    public static string GetStartMenuPinnedDirectory()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "StartMenu");

    /// <summary>タスクバーにピン留めされたアプリのみ取得します。</summary>
    public static List<InstalledAppEntry> GetTaskbarPinnedApps(string? customTaskbarDir = null)
    {
        string dir = string.IsNullOrWhiteSpace(customTaskbarDir)
            ? GetTaskbarPinnedDirectory()
            : customTaskbarDir;

        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<InstalledAppEntry>();
        ScanDirectory(dir, AppSourceKind.TaskbarPinned, fixedCategory: "タスクバー ピン留め", seenTitles, result);

        return result
            .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Windowsスタートアップ（スタートアップフォルダ＋レジストリRun）に登録されたアプリのみ取得します。</summary>
    public static List<InstalledAppEntry> GetStartupApps()
    {
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<InstalledAppEntry>();

        // 1. スタートアップフォルダ（ユーザー / 共通）
        var startupDirs = new[]
        {
            (Dir: Environment.GetFolderPath(Environment.SpecialFolder.Startup), Label: "スタートアップフォルダ (ユーザー)"),
            (Dir: Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Label: "スタートアップフォルダ (共通)")
        };

        foreach ((string dir, string label) in startupDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                continue;
            }

            try
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext is not (".lnk" or ".exe" or ".appref-ms" or ".bat" or ".cmd"))
                    {
                        continue;
                    }

                    string title = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(title) ||
                        title.Equals("MacDockLauncher", StringComparison.OrdinalIgnoreCase) ||
                        IsExcluded(title))
                    {
                        continue;
                    }

                    if (!seenKeys.Add(title))
                    {
                        continue;
                    }

                    result.Add(new InstalledAppEntry
                    {
                        Title = title,
                        ShortcutPath = file,
                        Category = label,
                        Source = AppSourceKind.Startup
                    });
                }
            }
            catch
            {
                // アクセス不可は無視
            }
        }

        // 2. レジストリ Run キー（HKCU / HKLM）
        ScanRunRegistryKey(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "自動起動 (現在ユーザー)", seenKeys, result);
        ScanRunRegistryKey(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "自動起動 (システム共通)", seenKeys, result);

        return result
            .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>スタートメニューのインストール済みアプリ一覧のみ取得します。</summary>
    public static List<InstalledAppEntry> GetStartMenuApps()
    {
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<InstalledAppEntry>();

        ScanDirectory(GetStartMenuPinnedDirectory(), AppSourceKind.StartMenuPinned, fixedCategory: "スタートメニュー", seenTitles, result);

        var startDirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };

        foreach (string rootDir in startDirs)
        {
            ScanDirectory(rootDir, AppSourceKind.StartMenu, fixedCategory: null, seenTitles, result);
        }

        return result
            .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>プリセット自動検出用: スタートメニューを中心にインストール済みアプリを取得します。</summary>
    public static List<InstalledAppEntry> GetInstalledApps() => GetStartMenuApps();

    /// <summary>
    /// レジストリ Run 値などのコマンドライン文字列から実行ファイルパスを安全に抽出します。
    /// 例: `"C:\Program Files\App\app.exe" --background` -> `C:\Program Files\App\app.exe`
    /// </summary>
    public static string? TryExtractExecutablePathFromCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        string trimmed = commandLine.Trim();
        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                return Environment.ExpandEnvironmentVariables(trimmed[1..endQuote].Trim());
            }
            return null;
        }

        string expanded = Environment.ExpandEnvironmentVariables(trimmed);
        // .exe / .bat / .cmd / .lnk までのパスを切り出す（スペースを含む未クォートパスにも対応）
        string[] exts = { ".exe", ".lnk", ".appref-ms", ".bat", ".cmd" };
        foreach (string ext in exts)
        {
            int idx = expanded.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
            {
                int end = idx + ext.Length;
                if (end == expanded.Length || char.IsWhiteSpace(expanded[end]))
                {
                    return expanded[..end].Trim();
                }
            }
        }

        int firstSpace = expanded.IndexOf(' ');
        return firstSpace > 0 ? expanded[..firstSpace].Trim() : expanded;
    }

    private static void ScanRunRegistryKey(
        RegistryKey root,
        string subKeyPath,
        string categoryLabel,
        HashSet<string> seenKeys,
        List<InstalledAppEntry> result)
    {
        try
        {
            using RegistryKey? key = root.OpenSubKey(subKeyPath, writable: false);
            if (key is null)
            {
                return;
            }

            foreach (string valueName in key.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(valueName) ||
                    valueName.Equals("MacDockLauncher", StringComparison.OrdinalIgnoreCase) ||
                    IsExcluded(valueName))
                {
                    continue;
                }

                string? rawCmd = key.GetValue(valueName) as string;
                string? exePath = TryExtractExecutablePathFromCommandLine(rawCmd);
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                {
                    continue;
                }

                string title = valueName.Trim();
                if (!seenKeys.Add(title))
                {
                    continue;
                }

                result.Add(new InstalledAppEntry
                {
                    Title = title,
                    ShortcutPath = exePath,
                    Category = categoryLabel,
                    Source = AppSourceKind.Startup
                });
            }
        }
        catch
        {
            // レジストリ読み取り失敗時は無視
        }
    }

    private static void ScanDirectory(
        string rootDir,
        AppSourceKind source,
        string? fixedCategory,
        HashSet<string> seenTitles,
        List<InstalledAppEntry> result)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
        {
            return;
        }

        IEnumerable<string> files;
        try
        {
            SearchOption option = source == AppSourceKind.StartMenu
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            files = Directory.EnumerateFiles(rootDir, "*.*", option)
                .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".appref-ms", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return;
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

            string category;
            if (fixedCategory is not null)
            {
                category = fixedCategory;
            }
            else
            {
                string parent = Path.GetDirectoryName(file) ?? string.Empty;
                category = string.Equals(parent, rootDir, StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : new DirectoryInfo(parent).Name;
            }

            result.Add(new InstalledAppEntry
            {
                Title = title,
                ShortcutPath = file,
                Category = category,
                Source = source
            });
        }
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

