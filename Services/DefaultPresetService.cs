using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// PCに入ってるアプリやWindowsの便利なフォルダ・管理ツールを勝手に探して、
/// ええ感じの初期プリセットを組み立ててくれるサービスやで。
/// <para>
/// ・<see cref="BuildStandardItems"/>: 一般のWindows PC向けの汎用プリセット（入ってへんアプリは勝手にスルーするで）
/// ・<see cref="BuildInternalHospitalItems"/>: 院内専用ツール群（隠しコマンド知ってる人だけが出せる裏ワザや！）
/// </para>
/// </summary>
public static class DefaultPresetService
{
    /// <summary>
    /// 一般のWindows PC向けデフォルトプリセットを構築します（院内専用ツールは含みません）。
    /// PCにインストールされていないアプリは自動的にスキップされます。
    /// </summary>
    public static List<DockItem> BuildStandardItems(IReadOnlyList<InstalledAppEntry>? installedApps = null)
    {
        installedApps ??= InstalledAppsService.GetInstalledApps();
        string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var items = new List<DockItem>();

        // 1. よく使う標準フォルダ（ダウンロード）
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

        // 2. MS Office（グループ・導入済みアプリのみ自動検出）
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

        // 3. 開発ツール（グループ・導入済みツールのみ自動検出）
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
        AddIfFound(devGroup.Children, FindApp(installedApps, "Windows Terminal",
            new[] { "Terminal", "Windows Terminal" }, null));
        if (devGroup.Children.Count > 0)
        {
            items.Add(devGroup);
        }

        // 4. Windows 設定・管理ツール（グループ・便利なシステムツールを一括登録）
        var settingsGroup = new DockItem { Type = DockItemType.Group, Title = "設定・管理" };
        settingsGroup.Children.Add(new DockItem { Type = DockItemType.App, Title = "Windows の設定", TargetPath = "ms-settings:" });
        AddIfFileExists(settingsGroup.Children, "コントロールパネル", Path.Combine(sysDir, "control.exe"));
        AddIfFileExists(settingsGroup.Children, "タスクマネージャー", Path.Combine(sysDir, "taskmgr.exe"));
        AddIfFileExists(settingsGroup.Children, "ネットワーク接続", Path.Combine(sysDir, "ncpa.cpl"));
        AddIfFileExists(settingsGroup.Children, "サービス管理", Path.Combine(sysDir, "services.msc"));
        AddIfFileExists(settingsGroup.Children, "デバイスマネージャー", Path.Combine(sysDir, "devmgmt.msc"));
        AddIfFileExists(settingsGroup.Children, "コンピューターの管理", Path.Combine(sysDir, "compmgmt.msc"));
        AddIfFileExists(settingsGroup.Children, "ローカルセキュリティポリシー", Path.Combine(sysDir, "secpol.msc"), runAsAdmin: true);
        AddIfFileExists(settingsGroup.Children, "グループポリシーエディター", Path.Combine(sysDir, "gpedit.msc"), runAsAdmin: true);
        AddIfFileExists(settingsGroup.Children, "レジストリエディター", Path.Combine(winDir, "regedit.exe"), runAsAdmin: true);
        AddIfFileExists(settingsGroup.Children, "コマンドプロンプト", Path.Combine(sysDir, "cmd.exe"));
        AddIfFileExists(settingsGroup.Children, "PowerShell", Path.Combine(sysDir, @"WindowsPowerShell\v1.0\powershell.exe"));
        items.Add(settingsGroup);

        // 5. Classic（グループ：PC / ネットワーク / マイドキュメント / ピクチャ / デスクトップ / ゴミ箱）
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
                new() { Type = DockItemType.Folder, Title = "ピクチャ", TargetPath = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) },
                new() { Type = DockItemType.Folder, Title = "デスクトップ", TargetPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) },
                new() { Type = DockItemType.App, Title = "ゴミ箱", TargetPath = explorerExe, Arguments = "shell:RecycleBinFolder" }
            }
        };
        items.Add(classicGroup);

        // 区切り線
        items.Add(new DockItem { Type = DockItemType.Separator, Title = "区切り線" });

        // 6. よく使う便利ツール（単体アイコン・導入済みのみ自動登録）
        AddIfFileExists(items, "RDT (リモートデスクトップ)", Path.Combine(sysDir, "mstsc.exe"));
        AddIfFound(items, FindApp(installedApps, "Snipping Tool", new[] { "Snipping Tool", "切り取り領域とスケッチ" },
            new[] { Path.Combine(sysDir, "SnippingTool.exe") }));
        AddIfFileExists(items, "電卓", Path.Combine(sysDir, "calc.exe"));
        AddIfFileExists(items, "メモ帳", Path.Combine(sysDir, "notepad.exe"));
        AddIfFileExists(items, "Paint (ペイント)", Path.Combine(sysDir, "mspaint.exe"));
        AddIfFound(items, FindApp(installedApps, "OBS Studio",
            new[] { "OBS Studio" },
            new[] { @"C:\Program Files\obs-studio\bin\64bit\obs64.exe" }));
        AddIfFound(items, FindApp(installedApps, "Everything",
            new[] { "Everything" },
            new[] { @"C:\Program Files\Everything\Everything.exe", @"C:\Program Files (x86)\Everything\Everything.exe" }));

        return items;
    }

    /// <summary>
    /// 【隠し機能】院内専用ツール群（MALL3 ClickOnce本体 ＋ 小野会 192.168.1.16 院内Webアプリ群）を構築します。
    /// 通常UIには表示されず、設定画面のバージョン5回連続クリック / Ctrl+Shift+O / 起動引数 --onokai から発動します。
    /// </summary>
    public static List<DockItem> BuildInternalHospitalItems(IReadOnlyList<InstalledAppEntry>? installedApps = null)
    {
        installedApps ??= InstalledAppsService.GetInstalledApps();
        var items = new List<DockItem>();

        // 1. MALL3（ClickOnce .appref-ms 本体を検出。セットアップユーティリティーは除外）
        DockItem? mall3 = FindApp(installedApps, "MALL3",
            shortcutPatterns: new[] { "MALL3" },
            fallbackPaths: new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MALL3.appref-ms"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), @"パシフィックシステム\医療ソリューション\MALL3.appref-ms"),
                @"C:\MALL3\MALL3.exe"
            });
        if (mall3 is not null &&
            mall3.TargetPath.Contains("セットアップ", StringComparison.OrdinalIgnoreCase))
        {
            mall3 = null;
        }
        if (mall3 is not null)
        {
            items.Add(mall3);
        }

        // 2. 小野会 院内Webアプリ群（192.168.1.16）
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

        return items;
    }

    /// <summary>
    /// 既存のDockアイテム一覧へ、重複を避けつつ院内専用ツール群（隠しプリセット）を追加します。
    /// </summary>
    /// <returns>新たに追加されたアイテム数</returns>
    public static int AppendInternalHospitalItems(List<DockItem> targetItems, IReadOnlyList<InstalledAppEntry>? installedApps = null)
    {
        List<DockItem> internalItems = BuildInternalHospitalItems(installedApps);
        int added = 0;

        foreach (DockItem item in internalItems)
        {
            bool exists = targetItems.Any(existing =>
                existing.Type == item.Type &&
                existing.Title.Equals(item.Title, StringComparison.OrdinalIgnoreCase));
            if (!exists)
            {
                // 先頭付近（ダウンロードフォルダの後ろあたり）へ見やすく挿入
                int insertIndex = Math.Min(1, targetItems.Count);
                targetItems.Insert(insertIndex, item);
                added++;
            }
        }

        return added;
    }

    /// <summary>後方互換用ラッパー：標準プリセットを返します。</summary>
    public static List<DockItem> BuildDefaultItems(IReadOnlyList<InstalledAppEntry>? installedApps = null)
        => BuildStandardItems(installedApps);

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
