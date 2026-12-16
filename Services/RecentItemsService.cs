using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

public enum RecentCategory
{
    File,
    Server,
    Url,
    App
}

public sealed class RecentEntry
{
    public RecentCategory Category { get; init; }
    public string Title { get; init; } = string.Empty;
    public string TargetPath { get; init; } = string.Empty;
    public bool IsServerOrShare { get; init; }
    public bool IsFolder { get; init; }
    public DateTime LastAccessed { get; init; }

    public bool CanOpenInExplorer => Category != RecentCategory.Url &&
                                     !TargetPath.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase);

    public DockItem ToDockItem() => new()
    {
        Type = Category switch
        {
            RecentCategory.Url => DockItemType.Url,
            RecentCategory.Server => DockItemType.Folder,
            RecentCategory.File => IsFolder ? DockItemType.Folder : DockItemType.App,
            _ => DockItemType.App
        },
        Title = Title,
        TargetPath = TargetPath
    };
}

public sealed class RecentSnapshot
{
    public List<RecentEntry> Files { get; init; } = new();
    public List<RecentEntry> Servers { get; init; } = new();
    public List<RecentEntry> Urls { get; init; } = new();
    public List<RecentEntry> Apps { get; init; } = new();
}

/// <summary>
/// 最近使ったファイル・共有サーバー・URL・アプリを4カテゴリにピシッと整理して集めてくる係やで。
/// </summary>
public static class RecentItemsService
{
    public static RecentSnapshot GetRecentSnapshot(
        int maxPerCategory = 20,
        string? customRecentFolder = null,
        string? customHistoryFile = null)
    {
        var files = new List<RecentEntry>();
        var servers = new List<RecentEntry>();
        var urls = new List<RecentEntry>();
        var apps = new List<RecentEntry>();

        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenServers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Dock自身の起動履歴（URL・アプリ・サーバー・ファイル）
        foreach (LaunchHistoryEntry h in RecentHistoryService.Load(customHistoryFile))
        {
            if (h.Type == DockItemType.Url)
            {
                if (seenUrls.Add(h.TargetPath) && urls.Count < maxPerCategory)
                {
                    urls.Add(new RecentEntry
                    {
                        Category = RecentCategory.Url,
                        Title = h.Title,
                        TargetPath = h.TargetPath,
                        LastAccessed = h.LastUsedUtc.ToLocalTime()
                    });
                }
            }
            else if (IsUncPath(h.TargetPath))
            {
                string? root = ExtractUncShareRoot(h.TargetPath);
                if (!string.IsNullOrWhiteSpace(root) && seenServers.Add(root) && servers.Count < maxPerCategory)
                {
                    servers.Add(new RecentEntry
                    {
                        Category = RecentCategory.Server,
                        Title = root,
                        TargetPath = root,
                        IsServerOrShare = true,
                        IsFolder = true,
                        LastAccessed = h.LastUsedUtc.ToLocalTime()
                    });
                }
            }
            else if (h.Type == DockItemType.App && IsExecutablePath(h.TargetPath))
            {
                if (seenApps.Add(h.TargetPath) && apps.Count < maxPerCategory)
                {
                    apps.Add(new RecentEntry
                    {
                        Category = RecentCategory.App,
                        Title = h.Title,
                        TargetPath = h.TargetPath,
                        LastAccessed = h.LastUsedUtc.ToLocalTime()
                    });
                }
            }
            else
            {
                bool isDir = Directory.Exists(h.TargetPath);
                if ((isDir || File.Exists(h.TargetPath)) && seenFiles.Add(h.TargetPath) && files.Count < maxPerCategory)
                {
                    files.Add(new RecentEntry
                    {
                        Category = RecentCategory.File,
                        Title = h.Title,
                        TargetPath = h.TargetPath,
                        IsFolder = isDir,
                        LastAccessed = h.LastUsedUtc.ToLocalTime()
                    });
                }
            }
        }

        // 2. Windows「最近使った項目 (Recent)」からファイル・サーバー・.urlを収集
        string recentDir = string.IsNullOrWhiteSpace(customRecentFolder)
            ? Environment.GetFolderPath(Environment.SpecialFolder.Recent)
            : customRecentFolder;

        if (!string.IsNullOrWhiteSpace(recentDir) && Directory.Exists(recentDir))
        {
            CollectFromWindowsRecent(recentDir, maxPerCategory, files, servers, urls, seenFiles, seenServers, seenUrls);
        }

        // 3. Windows Favorites / Desktop の .url ファイルから最近のURLを補完
        CollectUrlShortcuts(maxPerCategory, urls, seenUrls);

        // 4. 現在起動中・最近使用中のGUIアプリを収集（Windowsプロセスから自動取得）
        CollectRunningAndRecentApps(maxPerCategory, apps, seenApps);

        return new RecentSnapshot
        {
            Files = files,
            Servers = servers,
            Urls = urls,
            Apps = apps
        };
    }

    public static bool IsUncPath(string path)
        => !string.IsNullOrWhiteSpace(path) && path.StartsWith(@"\\", StringComparison.Ordinal) && path.Length > 2;

    public static string? ExtractUncShareRoot(string uncPath)
    {
        if (!IsUncPath(uncPath))
        {
            return null;
        }

        string trimmed = uncPath.TrimStart('\\');
        string[] parts = trimmed.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        return parts.Length >= 2
            ? $@"\\{parts[0]}\{parts[1]}"
            : $@"\\{parts[0]}";
    }

    private static bool IsExecutablePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".exe" or ".lnk" or ".appref-ms" or ".bat" or ".cmd" or ".msc" or ".cpl" ||
               path.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase);
    }

    private static void CollectFromWindowsRecent(
        string recentDir,
        int maxPerCategory,
        List<RecentEntry> files,
        List<RecentEntry> servers,
        List<RecentEntry> urls,
        HashSet<string> seenFiles,
        HashSet<string> seenServers,
        HashSet<string> seenUrls)
    {
        IEnumerable<FileInfo> recentFiles;
        try
        {
            recentFiles = new DirectoryInfo(recentDir)
                .EnumerateFiles()
                .Where(f => f.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
                            f.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(150);
        }
        catch
        {
            return;
        }

        foreach (FileInfo entryFile in recentFiles)
        {
            if (entryFile.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase))
            {
                DockItem? urlItem = DropClassifier.FromFileSystemPath(entryFile.FullName);
                if (urlItem is not null && seenUrls.Add(urlItem.TargetPath) && urls.Count < maxPerCategory)
                {
                    urls.Add(new RecentEntry
                    {
                        Category = RecentCategory.Url,
                        Title = urlItem.Title,
                        TargetPath = urlItem.TargetPath,
                        LastAccessed = entryFile.LastWriteTime
                    });
                }
                continue;
            }

            string? target = ResolveShortcutTarget(entryFile.FullName);
            if (string.IsNullOrWhiteSpace(target))
            {
                continue;
            }

            target = target.Trim();
            if (IsUncPath(target))
            {
                string? shareRoot = ExtractUncShareRoot(target);
                if (!string.IsNullOrWhiteSpace(shareRoot) && seenServers.Add(shareRoot) && servers.Count < maxPerCategory)
                {
                    servers.Add(new RecentEntry
                    {
                        Category = RecentCategory.Server,
                        Title = shareRoot,
                        TargetPath = shareRoot,
                        IsServerOrShare = true,
                        IsFolder = true,
                        LastAccessed = entryFile.LastWriteTime
                    });
                }

                if (seenFiles.Add(target) && files.Count < maxPerCategory &&
                    !string.Equals(target, shareRoot, StringComparison.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileName(target.TrimEnd('\\'));
                    files.Add(new RecentEntry
                    {
                        Category = RecentCategory.File,
                        Title = string.IsNullOrWhiteSpace(name) ? target : name,
                        TargetPath = target,
                        IsFolder = string.IsNullOrEmpty(Path.GetExtension(target)),
                        LastAccessed = entryFile.LastWriteTime
                    });
                }
            }
            else
            {
                if (!seenFiles.Add(target) || files.Count >= maxPerCategory)
                {
                    continue;
                }

                bool isDir = Directory.Exists(target);
                bool isFile = !isDir && File.Exists(target);
                if (!isDir && !isFile)
                {
                    continue;
                }

                string title = isDir ? new DirectoryInfo(target).Name : Path.GetFileName(target);
                files.Add(new RecentEntry
                {
                    Category = RecentCategory.File,
                    Title = string.IsNullOrWhiteSpace(title) ? target : title,
                    TargetPath = target,
                    IsFolder = isDir,
                    LastAccessed = entryFile.LastWriteTime
                });
            }
        }
    }

    private static void CollectUrlShortcuts(int maxPerCategory, List<RecentEntry> urls, HashSet<string> seenUrls)
    {
        if (urls.Count >= maxPerCategory)
        {
            return;
        }

        string[] dirs =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Favorites),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };

        foreach (string dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                continue;
            }

            try
            {
                foreach (FileInfo fi in new DirectoryInfo(dir)
                    .EnumerateFiles("*.url", SearchOption.AllDirectories)
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Take(30))
                {
                    if (urls.Count >= maxPerCategory)
                    {
                        return;
                    }

                    DockItem? item = DropClassifier.FromFileSystemPath(fi.FullName);
                    if (item is not null && seenUrls.Add(item.TargetPath))
                    {
                        urls.Add(new RecentEntry
                        {
                            Category = RecentCategory.Url,
                            Title = item.Title,
                            TargetPath = item.TargetPath,
                            LastAccessed = fi.LastWriteTime
                        });
                    }
                }
            }
            catch
            {
                // アクセス不可フォルダは無視
            }
        }
    }

    private static void CollectRunningAndRecentApps(int maxPerCategory, List<RecentEntry> apps, HashSet<string> seenApps)
    {
        if (apps.Count >= maxPerCategory)
        {
            return;
        }

        try
        {
            string selfPath = Environment.ProcessPath ?? string.Empty;
            var candidates = new List<(string Title, string ExePath, DateTime StartTime)>();

            foreach (Process proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                    {
                        continue;
                    }

                    string? exePath = proc.MainModule?.FileName;
                    if (string.IsNullOrWhiteSpace(exePath) ||
                        string.Equals(exePath, selfPath, StringComparison.OrdinalIgnoreCase) ||
                        exePath.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ||
                        exePath.EndsWith("TextInputHost.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string name = proc.MainModule?.FileVersionInfo.FileDescription ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = Path.GetFileNameWithoutExtension(exePath);
                    }

                    DateTime started = DateTime.Now;
                    try { started = proc.StartTime; } catch { }

                    candidates.Add((name.Trim(), exePath, started));
                }
                catch
                {
                    // 権限が必要なシステムプロセスは無視
                }
                finally
                {
                    proc.Dispose();
                }
            }

            foreach (var c in candidates.OrderByDescending(x => x.StartTime))
            {
                if (apps.Count >= maxPerCategory)
                {
                    break;
                }

                if (seenApps.Add(c.ExePath))
                {
                    apps.Add(new RecentEntry
                    {
                        Category = RecentCategory.App,
                        Title = c.Title,
                        TargetPath = c.ExePath,
                        LastAccessed = c.StartTime
                    });
                }
            }
        }
        catch
        {
            // プロセス取得失敗時は無視
        }
    }

    private static string? ResolveShortcutTarget(string lnkPath)
    {
        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);
            var sb = new StringBuilder(520);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            string result = sb.ToString();
            return string.IsNullOrWhiteSpace(result) ? null : result;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (link is not null)
            {
                Marshal.ReleaseComObject(link);
            }
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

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
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
