using System;
using System.Collections.Generic;
using System.IO;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// PCに導入されているアプリを自動検出し、小野会向けの標準プリセット構成を生成します。
/// インストールされていないアプリは自動的にスキップされます。
/// </summary>
public static class DefaultPresetService
{
    public static List<DockItem> BuildDefaultItems(IReadOnlyList<InstalledAppEntry>? installedApps = null)
    {
        installedApps ??= InstalledAppsService.GetInstalledApps();
        string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var items = new List<DockItem>();

        // 1. デフォルトダウンロードフォルダ
        string downloads = Path.Combine(userProfile, "Downloads");
        if (Directory.Exists(downloads))
        {
            items.Add(new DockItem
            {
                Type = DockItemType.Folder,
                Title = "ダウンロード",
                TargetPath = downloads
            });
        }

        // 2. MALL3（ClickOnce .appref-ms 本体を検出。セットアップユーティリティーは除外）
        DockItem? mall3 = FindApp(installedApps, "MALL3",
            shortcutPatterns: new[] { "MALL3" },
            fallbackPaths: new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MALL3.appref-ms"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), @"パシフィックシステム\医療ソリューション\MALL3.appref-ms"),
                @"C:\MALL3\MALL3.exe"
            });
        // "MALL3セットアップユーティリティー" 等の別アプリ誤爆を防止
        if (mall3 is not null &&
            mall3.TargetPath.Contains("セットアップ", StringComparison.OrdinalIgnoreCase))
        {
            mall3 = null;
        }
        if (mall3 is not null)
        {
            items.Add(mall3);
        }

        // 3. MS Office（グループ・入っているものだけ）
        var officeGroup = new DockItem { Type = DockItemType.Group, Title = "MS Office" };
        AddIfFound(officeGroup.Children, FindApp(installedApps, "Excel", new[] { "Excel" }, null));
        AddIfFound(officeGroup.Children, FindApp(installedApps, "Word", new[] { "Word" }, null));
        AddIfFound(officeGroup.Children, FindApp(installedApps, "PowerPoint", new[] { "PowerPoint" }, null));
        AddIfFound(officeGroup.Children, FindApp(installedApps, "Outlook", new[] { "Outlook", "Outlook (classic)", "Outlook (new)" }, null));
        AddIfFound(officeGroup.Children, FindApp(installedApps, "Access", new[] { "Access" }, null));
        AddIfFound(officeGroup.Children, FindApp(installedApps, "OneNote", new[] { "OneNote" }, null));
        if (officeGroup.Children.Count > 0)
        {
            items.Add(officeGroup);
        }

        // 4. 小野会（192.168.1.16 の院内アプリ群）
        var onokaiGroup = new DockItem
        {
            Type = DockItemType.Group,
            Title = "小野会",
            Children = new List<DockItem>
            {
                UrlItem("院内ポータル", "http://192.168.1.16/"),
                UrlItem("院内チャット", "http://192.168.1.16/chat/"),
                UrlItem("内視鏡予約", "http://192.168.1.16/endoscope/index.php"),
                UrlItem("カルテビューワー", "http://192.168.1.16/karteview/index.php"),
                UrlItem("高速RS-Base", "http://192.168.1.16/rsbase/index.php"),
                UrlItem("ヒヤリハット", "http://192.168.1.16/hiyarihat/index.php"),
                UrlItem("医師予定管理", "http://192.168.1.16/yotei/index.php"),
                UrlItem("院内かわら版", "http://192.168.1.16/kawara/index.php"),
                UrlItem("患者メニュー", "http://192.168.1.16/patient/menu.php"),
                UrlItem("取引先業者管理", "http://192.168.1.16/sup/suppliers_app.php"),
                UrlItem("オペ＆病棟管理", "http://192.168.1.16/op/index.php"),
                UrlItem("委員会ポータル", "http://192.168.1.16/committee/"),
                UrlItem("院内マニュアル", "http://192.168.1.16/man/"),
                UrlItem("IP・端末管理", "http://192.168.1.16/ip/inf.php")
            }
        };
        items.Add(onokaiGroup);

        // 5. 開発（グループ・入っているものだけ）
        var devGroup = new DockItem { Type = DockItemType.Group, Title = "開発" };
        AddIfFound(devGroup.Children, FindApp(installedApps, "秀丸エディタ",
            new[] { "秀丸", "秀丸エディタ" },
            new[] { @"C:\Program Files\Hidemaru\Hidemaru.exe", @"C:\Program Files (x86)\Hidemaru\Hidemaru.exe" }));
        AddIfFound(devGroup.Children, FindApp(installedApps, "Antigravity",
            new[] { "Antigravity", "Antigravity IDE" }, null));
        AddIfFound(devGroup.Children, FindApp(installedApps, "VS Code",
            new[] { "Visual Studio Code" },
            new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Microsoft VS Code\Code.exe") }));
        AddIfFound(devGroup.Children, FindApp(installedApps, "Visual Studio (.NET)",
            new[] { "Visual Studio", "Visual Studio 2022", "Visual Studio 2026" }, null));
        if (devGroup.Children.Count > 0)
        {
            items.Add(devGroup);
        }

        // 6. 設定（グループ・便利なWindows管理ツール群）
        var settingsGroup = new DockItem { Type = DockItemType.Group, Title = "設定" };
        settingsGroup.Children.Add(new DockItem { Type = DockItemType.App, Title = "Windows の設定", TargetPath = "ms-settings:" });
        AddIfFileExists(settingsGroup.Children, "コントロールパネル", Path.Combine(sysDir, "control.exe"));
        AddIfFileExists(settingsGroup.Children, "ローカルセキュリティポリシー", Path.Combine(sysDir, "secpol.msc"), runAsAdmin: true);
        AddIfFileExists(settingsGroup.Children, "グループポリシーエディター", Path.Combine(sysDir, "gpedit.msc"), runAsAdmin: true);
        AddIfFileExists(settingsGroup.Children, "タスクマネージャー", Path.Combine(sysDir, "taskmgr.exe"));
        AddIfFileExists(settingsGroup.Children, "サービス管理", Path.Combine(sysDir, "services.msc"));
        AddIfFileExists(settingsGroup.Children, "ネットワーク接続", Path.Combine(sysDir, "ncpa.cpl"));
        AddIfFileExists(settingsGroup.Children, "コンピューターの管理", Path.Combine(sysDir, "compmgmt.msc"));
        items.Add(settingsGroup);

        // 7. Classic（グループ：コンピュータ/ネットワーク/マイドキュメント/ゴミ箱）
        string explorerExe = Path.Combine(winDir, "explorer.exe");
        var classicGroup = new DockItem
        {
            Type = DockItemType.Group,
            Title = "Classic",
            Children = new List<DockItem>
            {
                new() { Type = DockItemType.App, Title = "PC (コンピュータ)", TargetPath = explorerExe, Arguments = "shell:MyComputerFolder" },
                new() { Type = DockItemType.App, Title = "ネットワーク", TargetPath = explorerExe, Arguments = "shell:NetworkPlacesFolder" },
                new() { Type = DockItemType.Folder, Title = "マイドキュメント", TargetPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) },
                new() { Type = DockItemType.App, Title = "ゴミ箱", TargetPath = explorerExe, Arguments = "shell:RecycleBinFolder" }
            }
        };
        items.Add(classicGroup);

        // 区切り線
        items.Add(new DockItem { Type = DockItemType.Separator, Title = "区切り線" });

        // 8. RDT（リモートデスクトップ接続）
        AddIfFileExists(items, "RDT (リモートデスクトップ)", Path.Combine(sysDir, "mstsc.exe"));

        // 9. OBS（入っていれば登録）
        AddIfFound(items, FindApp(installedApps, "OBS Studio",
            new[] { "OBS Studio" },
            new[] { @"C:\Program Files\obs-studio\bin\64bit\obs64.exe" }));

        // 10. Everything（入っていれば登録）
        AddIfFound(items, FindApp(installedApps, "Everything",
            new[] { "Everything" },
            new[] { @"C:\Program Files\Everything\Everything.exe", @"C:\Program Files (x86)\Everything\Everything.exe" }));

        // 11. Paint（ペイント）
        AddIfFileExists(items, "Paint (ペイント)", Path.Combine(sysDir, "mspaint.exe"));

        return items;
    }

    private static DockItem UrlItem(string title, string url) => new()
    {
        Type = DockItemType.Url,
        Title = title,
        TargetPath = url
    };

    private static DockItem? FindApp(
        IReadOnlyList<InstalledAppEntry> installedApps,
        string displayTitle,
        string[] shortcutPatterns,
        string[]? fallbackPaths)
    {
        InstalledAppEntry? match = InstalledAppsService.FindFirstMatch(installedApps, shortcutPatterns);
        if (match is not null)
        {
            return new DockItem
            {
                Type = DockItemType.App,
                Title = displayTitle,
                TargetPath = match.ShortcutPath
            };
        }

        if (fallbackPaths is not null)
        {
            foreach (string path in fallbackPaths)
            {
                if (File.Exists(path))
                {
                    return new DockItem
                    {
                        Type = DockItemType.App,
                        Title = displayTitle,
                        TargetPath = path,
                        WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty
                    };
                }
            }
        }

        return null;
    }

    private static void AddIfFound(List<DockItem> list, DockItem? item)
    {
        if (item is not null)
        {
            list.Add(item);
        }
    }

    private static void AddIfFileExists(List<DockItem> list, string title, string path, bool runAsAdmin = false)
    {
        if (File.Exists(path))
        {
            list.Add(new DockItem
            {
                Type = DockItemType.App,
                Title = title,
                TargetPath = path,
                RunAsAdmin = runAsAdmin
            });
        }
    }
}

