using System;
using System.IO;
using System.Linq;
using MacDockLauncher.Models;
using MacDockLauncher.Services;
using Xunit;

namespace MacDockLauncher.Tests;

public class MagnificationCalculatorTests
{
    [Fact]
    public void CalculateSizes_CenterIconGetsMaxMagnification_AndNeighborsScaleSmoothly()
    {
        double[] centers = { 50, 110, 170, 230, 290 };
        double[] sizes = MagnificationCalculator.CalculateSizes(
            centers,
            mousePosition: 170,
            baseSize: 48,
            maxMagnification: 1.5,
            enabled: true);

        Assert.Equal(48 * 1.5, sizes[2], precision: 3);
        Assert.True(sizes[1] > 48 && sizes[1] < sizes[2]);
        Assert.Equal(sizes[1], sizes[3], precision: 3); // 左右対称
        Assert.True(sizes[0] >= 48 && sizes[0] < sizes[1]);
    }

    [Fact]
    public void CalculateSizes_WhenDisabledOrNoMouse_ReturnsBaseSize()
    {
        double[] centers = { 50, 110, 170 };
        double[] disabled = MagnificationCalculator.CalculateSizes(centers, 110, 48, 1.8, enabled: false);
        double[] noMouse = MagnificationCalculator.CalculateSizes(centers, null, 48, 1.8, enabled: true);

        Assert.All(disabled, s => Assert.Equal(48, s));
        Assert.All(noMouse, s => Assert.Equal(48, s));
    }

    [Fact]
    public void CalculateOffsets_PushesNeighborsSymmetricallyWhenCenterScalesUp()
    {
        double[] baseLengths = { 62, 62, 62, 62, 62 };
        double[] unscaled = { 1.0, 1.0, 1.0, 1.0, 1.0 };
        var rest = MagnificationCalculator.CalculateOffsets(baseLengths, unscaled, iconBaseSize: 48);
        Assert.All(rest.Offsets, o => Assert.Equal(0.0, o, precision: 3));
        Assert.Equal(310.0, rest.ExpandedTotalLength, precision: 3);

        // 中央アイコンのみ2倍拡大 -> 中央オフセットは0、左右は対称に外側へ押し出される
        double[] centerBig = { 1.0, 1.2, 2.0, 1.2, 1.0 };
        var expanded = MagnificationCalculator.CalculateOffsets(baseLengths, centerBig, iconBaseSize: 48);
        Assert.Equal(0.0, expanded.Offsets[2], precision: 3);
        Assert.True(expanded.Offsets[1] < 0);
        Assert.Equal(-expanded.Offsets[1], expanded.Offsets[3], precision: 3);
        Assert.Equal(-expanded.Offsets[0], expanded.Offsets[4], precision: 3);
        Assert.True(expanded.ExpandedTotalLength > 310.0);
    }
}

public class ConfigServiceTests
{
    [Fact]
    public void SaveLoadExportImport_RoundTripsCorrectly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "MacDockTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfgPath = Path.Combine(tempDir, "dock_config.json");
            string exportPath = Path.Combine(tempDir, "exported.json");

            var svc = new ConfigService(cfgPath);
            DockConfig initial = svc.Load();
            Assert.NotEmpty(initial.Items);

            initial.Edge = DockEdge.Left;
            initial.BaseIconSize = 56;
            initial.AlwaysVisible = true;
            svc.Save(initial);

            DockConfig reloaded = svc.Load();
            Assert.Equal(DockEdge.Left, reloaded.Edge);
            Assert.Equal(56, reloaded.BaseIconSize);
            Assert.True(reloaded.AlwaysVisible);

            svc.ExportTo(exportPath, reloaded);
            DockConfig imported = svc.ImportFrom(exportPath);
            Assert.Equal(DockEdge.Left, imported.Edge);
            Assert.Equal(reloaded.Items.Count, imported.Items.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Load_WhenCorruptedJson_FallsBackToDefault()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "corrupt_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(tempFile, "{ invalid json !!!");
            var svc = new ConfigService(tempFile);
            DockConfig cfg = svc.Load();

            Assert.Equal(DockEdge.Top, cfg.Edge);
            Assert.NotEmpty(cfg.Items);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}

public class DropClassifierTests
{
    [Fact]
    public void FromUrlText_ParsesHttpsUrl()
    {
        DockItem? item = DropClassifier.FromUrlText("https://jp.toto.com/support/");
        Assert.NotNull(item);
        Assert.Equal(DockItemType.Url, item!.Type);
        Assert.Equal("jp.toto.com", item.Title);
    }

    [Fact]
    public void FromFileSystemPath_DetectsFolderAndFile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "DropTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string tempBat = Path.Combine(tempDir, "sample.bat");
        File.WriteAllText(tempBat, "@echo off");
        try
        {
            DockItem? folderItem = DropClassifier.FromFileSystemPath(tempDir);
            Assert.NotNull(folderItem);
            Assert.Equal(DockItemType.Folder, folderItem!.Type);

            DockItem? batItem = DropClassifier.FromFileSystemPath(tempBat);
            Assert.NotNull(batItem);
            Assert.Equal(DockItemType.App, batItem!.Type);
            Assert.Equal("sample", batItem.Title);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void TryParseMozUrlBytes_ExtractsUrlAndPageTitle()
    {
        byte[] bytes = System.Text.Encoding.Unicode.GetBytes("https://github.com/openai\nGitHub - 開発ポータル\0");
        bool ok = DropClassifier.TryParseMozUrlBytes(bytes, out string url, out string title);

        Assert.True(ok);
        Assert.Equal("https://github.com/openai", url);
        Assert.Equal("GitHub - 開発ポータル", title);
    }

    [Fact]
    public void TryExtractTitleFromFileGroupDescriptorW_ExtractsVirtualUrlFileTitle()
    {
        byte[] buf = new byte[600];
        BitConverter.GetBytes(1).CopyTo(buf, 0); // cItems = 1
        byte[] nameBytes = System.Text.Encoding.Unicode.GetBytes("Google 検索ポータル.url\0");
        nameBytes.CopyTo(buf, 76);

        string? title = DropClassifier.TryExtractTitleFromFileGroupDescriptorW(buf);
        Assert.Equal("Google 検索ポータル", title);
    }

    [Fact]
    public void IsFallbackHostTitle_DistinguishesHostFallbackFromRealTitle()
    {
        var fallback = new DockItem { Type = DockItemType.Url, Title = "example.com", TargetPath = "https://example.com/docs" };
        var titled = new DockItem { Type = DockItemType.Url, Title = "公式ドキュメント", TargetPath = "https://example.com/docs" };

        Assert.True(DropClassifier.IsFallbackHostTitle(fallback));
        Assert.False(DropClassifier.IsFallbackHostTitle(titled));
    }
}

public class FaviconServiceTests
{
    [Fact]
    public void ExtractIconHrefFromHtml_ResolvesRelativeAndAbsoluteHref()
    {
        var baseUri = new Uri("http://localhost/man/index.html");
        string html = "<html><head><link rel=\"shortcut icon\" href=\"/assets/fav.png\"></head></html>";

        Uri? resolved = FaviconService.ExtractIconHrefFromHtml(html, baseUri);
        Assert.NotNull(resolved);
        Assert.Equal("http://localhost/assets/fav.png", resolved!.ToString());

        // apple-touch-icon (180x180) が 16x16 より優先されること
        string multiHtml = """
            <html><head>
              <link rel="icon" sizes="16x16" href="/small.ico">
              <link rel="apple-touch-icon" sizes="180x180" href="/apple-touch-icon.png">
            </head></html>
            """;
        Uri? best = FaviconService.ExtractIconHrefFromHtml(multiHtml, new Uri("https://example.com/"));
        Assert.Equal("https://example.com/apple-touch-icon.png", best?.ToString());
    }

    [Fact]
    public void IsLocalOrPrivateHost_DetectsInternalAndPublicHosts()
    {
        Assert.True(FaviconService.IsLocalOrPrivateHost("localhost"));
        Assert.True(FaviconService.IsLocalOrPrivateHost("192.168.1.163"));
        Assert.True(FaviconService.IsLocalOrPrivateHost("10.0.0.5"));
        Assert.False(FaviconService.IsLocalOrPrivateHost("jp.toto.com"));
        Assert.False(FaviconService.IsLocalOrPrivateHost("google.com"));
    }

    [Fact]
    public void ExtractTitleFromHtml_ExtractsTitleAndOgTitleFallback()
    {
        string html1 = "<html><head><title>  GitHub &amp; Docs \n Portal </title></head></html>";
        Assert.Equal("GitHub & Docs Portal", FaviconService.ExtractTitleFromHtml(html1));

        string html2 = "<html><head><meta property=\"og:title\" content=\"社内ポータルトップ\"></head></html>";
        Assert.Equal("社内ポータルトップ", FaviconService.ExtractTitleFromHtml(html2));
    }
}

public class InstalledAppsServiceTests
{
    [Fact]
    public void GetTaskbarPinnedApps_ScansShortcutsAndFiltersExcludedKeywords()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "TaskbarTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "Google Chrome.lnk"), string.Empty);
            File.WriteAllText(Path.Combine(tempDir, "Visual Studio Code.lnk"), string.Empty);
            File.WriteAllText(Path.Combine(tempDir, "Uninstall Something.lnk"), string.Empty);
            File.WriteAllText(Path.Combine(tempDir, "notes.txt"), string.Empty);

            var apps = InstalledAppsService.GetTaskbarPinnedApps(tempDir);
            Assert.Equal(2, apps.Count);
            Assert.All(apps, a => Assert.Equal(AppSourceKind.TaskbarPinned, a.Source));
            Assert.Contains(apps, a => a.Title == "Google Chrome");
            Assert.Contains(apps, a => a.Title == "Visual Studio Code");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void TryExtractExecutablePathFromCommandLine_ParsesQuotedAndUnquotedPaths()
    {
        Assert.Equal(
            @"C:\Program Files\Everything\Everything.exe",
            InstalledAppsService.TryExtractExecutablePathFromCommandLine("\"C:\\Program Files\\Everything\\Everything.exe\" -startup"));

        Assert.Equal(
            @"C:\Program Files (x86)\Stream Controller\Stream Controller.exe",
            InstalledAppsService.TryExtractExecutablePathFromCommandLine(@"C:\Program Files (x86)\Stream Controller\Stream Controller.exe --RunInBackground"));
    }
}

public class HoverStackLayoutCalculatorTests
{
    [Fact]
    public void Calculate_SingleColumnWhenItemsFit_AndWrapsToMultipleColumnsWhenOverflowing()
    {
        // 420px / 42px = 10行収まる -> 8件なら1列
        var single = HoverStackLayoutCalculator.Calculate(itemCount: 8, availableHeightDip: 420, rowHeightDip: 42);
        Assert.Equal(1, single.ColumnCount);
        Assert.Equal(8, single.RowsPerColumn);

        // 10行までしか収まらない高さに 18件 -> 2列 (各9行)
        var twoCols = HoverStackLayoutCalculator.Calculate(itemCount: 18, availableHeightDip: 420, rowHeightDip: 42);
        Assert.Equal(2, twoCols.ColumnCount);
        Assert.Equal(9, twoCols.RowsPerColumn);

        // 25件 -> 3列 (各9行)
        var threeCols = HoverStackLayoutCalculator.Calculate(itemCount: 25, availableHeightDip: 420, rowHeightDip: 42);
        Assert.Equal(3, threeCols.ColumnCount);
        Assert.Equal(9, threeCols.RowsPerColumn);
    }

    [Fact]
    public void CalculateFanIconSizeAndPose_CurvesSmoothlyAwayFromDock()
    {
        // Dock 48px -> HoverFan は約 1.15倍 (55px)
        Assert.Equal(55.0, HoverStackLayoutCalculator.CalculateFanIconSize(48.0));
        Assert.Equal(40.0, HoverStackLayoutCalculator.CalculateFanIconSize(24.0));
        Assert.Equal(72.0, HoverStackLayoutCalculator.CalculateFanIconSize(80.0));

        // 根元(index=0)はオフセット0・角度0
        var root = HoverStackLayoutCalculator.CalculateFanItemPose(0, 6, 65.0, expandDownward: true, curveLeft: true);
        Assert.Equal(0.0, root.OffsetX, precision: 3);
        Assert.Equal(0.0, root.OffsetY, precision: 3);
        Assert.Equal(0.0, root.AngleDeg, precision: 3);

        // 先端(index=5)は下方向へ伸び、左へゆるやかにカーブ＆傾く
        var tip = HoverStackLayoutCalculator.CalculateFanItemPose(5, 6, 65.0, expandDownward: true, curveLeft: true);
        Assert.True(tip.OffsetY > 0);
        Assert.True(tip.OffsetX < 0);
        Assert.True(tip.AngleDeg > 0);
    }
}

public class DockDragRemovalHelperTests
{
    [Fact]
    public void CalculateDistanceAndShouldRemove_ProtectsNearDragAndAllowsFarDrag()
    {
        // Dock 矩形内 -> 距離0 -> 削除しない
        double inside = DockDragRemovalHelper.CalculateDistanceFromRect(500, 30, 200, 0, 1000, 72);
        Assert.Equal(0.0, inside, precision: 3);
        Assert.False(DockDragRemovalHelper.ShouldRemoveOnDrop(inside));

        // 並び替えで少しはみ出した(50 DIP) -> 削除しない（誤爆防止）
        double near = DockDragRemovalHelper.CalculateDistanceFromRect(500, 122, 200, 0, 1000, 72);
        Assert.Equal(50.0, near, precision: 3);
        Assert.False(DockDragRemovalHelper.ShouldRemoveOnDrop(near));

        // デスクトップへしっかり引っ張った(110 DIP) -> 削除する
        double far = DockDragRemovalHelper.CalculateDistanceFromRect(500, 182, 200, 0, 1000, 72);
        Assert.Equal(110.0, far, precision: 3);
        Assert.True(DockDragRemovalHelper.ShouldRemoveOnDrop(far));
    }

    [Fact]
    public void FindInsertionIndex_ReturnsNearestSlotIndexForExternalDrop()
    {
        double[] centers = { 30.0, 90.0, 150.0, 210.0 };

        Assert.Equal(0, DockDragRemovalHelper.FindInsertionIndex(10.0, centers));
        Assert.Equal(1, DockDragRemovalHelper.FindInsertionIndex(55.0, centers));
        Assert.Equal(2, DockDragRemovalHelper.FindInsertionIndex(120.0, centers));
        Assert.Equal(4, DockDragRemovalHelper.FindInsertionIndex(260.0, centers));
    }
}

public class RecycleBinServiceTests
{
    [Fact]
    public void FormatTooltip_FormatsEmptyAndPopulatedStates()
    {
        Assert.Equal("ごみ箱（空）", RecycleBinService.FormatTooltip(new RecycleBinStatus(0, 0)));
        string full = RecycleBinService.FormatTooltip(new RecycleBinStatus(5, 2 * 1024 * 1024));
        Assert.Contains("5 項目", full);
        Assert.Contains("2 MB", full);
    }
}

public class UpdateCheckServiceTests
{
    [Fact]
    public void IsNewerVersion_ComparesSemanticVersionsAccurately()
    {
        Assert.True(UpdateCheckService.IsNewerVersion("1.5.0", "v1.6.0"));
        Assert.True(UpdateCheckService.IsNewerVersion("1.5.0", "1.5.1"));
        Assert.True(UpdateCheckService.IsNewerVersion("v1.5.0", "2.0"));
        Assert.False(UpdateCheckService.IsNewerVersion("1.5.0", "v1.5.0"));
        Assert.False(UpdateCheckService.IsNewerVersion("1.5.0", "1.5"));
        Assert.False(UpdateCheckService.IsNewerVersion("1.5.0", "1.4.9"));
    }
}

public class HelpServiceTests
{
    [Fact]
    public void TryExtractHelpHtml_ExtractsEmbeddedHelpWithoutInternalTerms()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"help_test_{Guid.NewGuid():N}.html");
        try
        {
            string? extracted = HelpService.TryExtractHelpHtml(tempPath);
            Assert.Equal(tempPath, extracted);
            Assert.True(File.Exists(tempPath));

            string html = File.ReadAllText(tempPath);
            Assert.Contains("HoverFan", html);
            Assert.DoesNotContain("小野会", html);
            Assert.DoesNotContain("院内", html);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}

public class PopularWebSitesServiceTests
{
    [Fact]
    public void Catalog_HasAround100UniqueSitesAcrossAllCategories_AndMatchesUrls()
    {
        Assert.True(PopularWebSitesService.AllSites.Count >= 100);

        int uniqueDomains = PopularWebSitesService.AllSites
            .Select(s => s.Domain.ToLowerInvariant())
            .Distinct()
            .Count();
        Assert.Equal(PopularWebSitesService.AllSites.Count, uniqueDomains);

        Assert.Equal("YouTube", PopularWebSitesService.FindByUrl("https://www.youtube.com/watch?v=dQw4w9WgXcQ")?.Title);
        Assert.Equal("YouTube", PopularWebSitesService.FindByUrl("https://youtu.be/dQw4w9WgXcQ")?.Title);
        Assert.Equal("Amazon.co.jp", PopularWebSitesService.FindByUrl("https://www.amazon.co.jp/dp/B000000000")?.Title);
        Assert.Equal("X (Twitter)", PopularWebSitesService.FindByUrl("https://twitter.com/home")?.Title);
        Assert.Equal("楽天市場", PopularWebSitesService.FindByUrl("https://item.rakuten.co.jp/shop/item/")?.Title);

        var site = PopularWebSitesService.AllSites[0];
        var icon = PopularWebSitesService.CreateBrandIcon(site);
        Assert.NotNull(icon);
        Assert.True(icon.IsFrozen);
    }
}

public class GroupItemSorterAndWindowsSettingsTests
{
    [Fact]
    public void GroupItemSorter_SortsByManualNameAscNameDescAndTypeThenName()
    {
        var items = new[]
        {
            new DockItem { Type = DockItemType.Url, Title = "YouTube", TargetPath = "https://youtube.com" },
            new DockItem { Type = DockItemType.App, Title = "Zoom", TargetPath = "zoom.exe" },
            new DockItem { Type = DockItemType.Folder, Title = "Docs", TargetPath = @"C:\Docs" },
            new DockItem { Type = DockItemType.App, Title = "Chrome", TargetPath = "chrome.exe" }
        };

        var manual = GroupItemSorter.Sort(items, GroupSortOrder.Manual);
        Assert.Equal(new[] { "YouTube", "Zoom", "Docs", "Chrome" }, manual.Select(i => i.Title).ToArray());

        var asc = GroupItemSorter.Sort(items, GroupSortOrder.NameAsc);
        Assert.Equal(new[] { "Chrome", "Docs", "YouTube", "Zoom" }, asc.Select(i => i.Title).ToArray());

        var desc = GroupItemSorter.Sort(items, GroupSortOrder.NameDesc);
        Assert.Equal(new[] { "Zoom", "YouTube", "Docs", "Chrome" }, desc.Select(i => i.Title).ToArray());

        var byType = GroupItemSorter.Sort(items, GroupSortOrder.TypeThenName);
        Assert.Equal(new[] { "Chrome", "Zoom", "Docs", "YouTube" }, byType.Select(i => i.Title).ToArray());
    }

    [Fact]
    public void WindowsSettingsQuickService_ProvidesQuickItemsAndIcons()
    {
        var quickItems = WindowsSettingsQuickService.BuildQuickDockItems();
        Assert.True(quickItems.Count >= 12);
        Assert.Contains(quickItems, x => x.TargetPath == "ms-settings:display");
        Assert.Contains(quickItems, x => x.TargetPath == "ms-settings:sound");
        Assert.Contains(quickItems, x => x.TargetPath == "ms-settings:windowsupdate");

        var icon = WindowsSettingsQuickService.TryGetQuickSettingIcon("ms-settings:display");
        Assert.NotNull(icon);
        Assert.True(icon!.IsFrozen);
    }

    [Fact]
    public void SystemTrayStatusService_FormatsClockDateBattery_AndCreatesStartIcon()
    {
        var dt = new DateTime(2026, 12, 22, 23, 8, 0);
        Assert.Equal("23:08", SystemTrayStatusService.FormatClockText(dt));
        Assert.Equal("12/22(火)", SystemTrayStatusService.FormatDateText(dt));
        Assert.Equal(string.Empty, SystemTrayStatusService.FormatBatteryText(hasBattery: false, percent: 100, isCharging: false));
        Assert.Equal("🔋85%", SystemTrayStatusService.FormatBatteryText(hasBattery: true, percent: 85, isCharging: false));
        Assert.Equal("⚡92%", SystemTrayStatusService.FormatBatteryText(hasBattery: true, percent: 92, isCharging: true));

        var startIcon = IconExtractor.CreateStartButtonIcon();
        Assert.NotNull(startIcon);
        Assert.True(startIcon.IsFrozen);
    }

    [Fact]
    public void RunningAppDetector_MatchesRunningAppsAndGroups()
    {
        var snap = new RunningAppSnapshot(
            new System.Collections.Generic.Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase)
            {
                ["chrome"] = new IntPtr(1234),
                ["code"] = new IntPtr(5678)
            },
            hasExplorerFolderWindow: false);

        var chromeItem = new DockItem { Type = DockItemType.App, Title = "Chrome", TargetPath = @"C:\Program Files\Google\Chrome\Application\chrome.exe" };
        var notepadItem = new DockItem { Type = DockItemType.App, Title = "メモ帳", TargetPath = @"C:\Windows\notepad.exe" };
        var explorerItem = new DockItem { Type = DockItemType.App, Title = "Explorer", TargetPath = @"C:\Windows\explorer.exe" };
        var groupWithRunning = new DockItem { Type = DockItemType.Group, Title = "開発", Children = { notepadItem, new DockItem { Type = DockItemType.App, Title = "VSCode", TargetPath = @"C:\code.exe" } } };

        Assert.True(RunningAppDetector.IsItemRunning(chromeItem, snap, out IntPtr hwnd));
        Assert.Equal(new IntPtr(1234), hwnd);
        Assert.False(RunningAppDetector.IsItemRunning(notepadItem, snap, out _));
        Assert.False(RunningAppDetector.IsItemRunning(explorerItem, snap, out _));
        Assert.True(RunningAppDetector.IsItemRunning(groupWithRunning, snap, out _));
        Assert.Equal(new[] { "VSCode" }, RunningAppDetector.GetRunningChildTitles(groupWithRunning, snap));

        // explorer.exe に shell: 引数がある項目（PC/ネットワーク/ゴミ箱）は通常のフォルダウィンドウ開閉で誤点灯しないこと
        var snapWithFolder = new RunningAppSnapshot(
            new System.Collections.Generic.Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase)
            {
                ["explorer_cabinet"] = new IntPtr(9999)
            },
            hasExplorerFolderWindow: true);
        var pcShortcut = new DockItem { Type = DockItemType.App, Title = "PC", TargetPath = @"C:\Windows\explorer.exe", Arguments = "shell:MyComputerFolder" };
        Assert.True(RunningAppDetector.IsItemRunning(explorerItem, snapWithFolder, out _));
        Assert.False(RunningAppDetector.IsItemRunning(pcShortcut, snapWithFolder, out _));
    }

    [Fact]
    public void DockThemePalette_ProvidesBrushesForAllThemesIncludingImac5Colors()
    {
        foreach (DockTheme theme in Enum.GetValues<DockTheme>())
        {
            Assert.NotNull(DockThemePalette.GetDockBackground(theme, 0.78));
            Assert.NotNull(DockThemePalette.GetDockBorderBrush(theme));
            Assert.NotNull(DockThemePalette.GetPopupBackground(theme));
        }
    }
}

public class RecentAndGroupTests
{
    [Fact]
    public void ExtractUncShareRoot_ParsesServerAndSharePath()
    {
        Assert.True(RecentItemsService.IsUncPath(@"\\192.168.1.10\share\docs\memo.pdf"));
        Assert.Equal(@"\\192.168.1.10\share", RecentItemsService.ExtractUncShareRoot(@"\\192.168.1.10\share\docs\memo.pdf"));
        Assert.Equal(@"\\nas01\public", RecentItemsService.ExtractUncShareRoot(@"\\nas01\public"));
        Assert.False(RecentItemsService.IsUncPath(@"C:\Users\Owner\Desktop"));
    }

    [Fact]
    public void GroupWithChildren_RoundTripsThroughConfigService()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "group_cfg_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var svc = new ConfigService(tempFile);
            DockConfig cfg = ConfigService.CreateDefaultConfig();
            var grp = new DockItem
            {
                Type = DockItemType.Group,
                Title = "院内Web",
                Children =
                {
                    new DockItem { Type = DockItemType.Url, Title = "マニュアル", TargetPath = "http://localhost/man/" },
                    new DockItem { Type = DockItemType.Url, Title = "ウォシュレット", TargetPath = "http://localhost/man/washlet/" }
                }
            };
            cfg.Items.Add(grp);
            cfg.ShowRecentStack = true;
            svc.Save(cfg);

            DockConfig loaded = svc.Load();
            DockItem? loadedGrp = loaded.Items.Find(x => x.Type == DockItemType.Group && x.Title == "院内Web");
            Assert.NotNull(loadedGrp);
            Assert.Equal(2, loadedGrp!.Children.Count);
            Assert.Equal("http://localhost/man/", loadedGrp.Children[0].TargetPath);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void StandardPreset_BuildsWindowsToolsWithoutInternalHospitalItems()
    {
        var fakeApps = new[]
        {
            new InstalledAppEntry { Title = "Excel", ShortcutPath = @"C:\fake\Excel.lnk" },
            new InstalledAppEntry { Title = "Word", ShortcutPath = @"C:\fake\Word.lnk" },
            new InstalledAppEntry { Title = "秀丸", ShortcutPath = @"C:\fake\Hidemaru.lnk" }
        };

        var items = DefaultPresetService.BuildStandardItems(fakeApps);

        DockItem? office = items.Find(x => x.Type == DockItemType.Group && x.Title == "MS Office");
        Assert.NotNull(office);
        Assert.Equal(2, office!.Children.Count);

        // 標準プリセットには院内専用ツール（小野会）が含まれないこと
        Assert.Null(items.Find(x => x.Title == "小野会"));

        DockItem? dev = items.Find(x => x.Type == DockItemType.Group && x.Title == "開発");
        Assert.NotNull(dev);
        Assert.Contains(dev!.Children, c => c.Title == "秀丸エディタ");

        Assert.NotNull(items.Find(x => x.Type == DockItemType.Group && x.Title == "設定・管理"));
        Assert.NotNull(items.Find(x => x.Type == DockItemType.Group && x.Title == "Classic"));
    }

    [Fact]
    public void HiddenHospitalPreset_AppendsOnokaiGroupWithoutDuplication()
    {
        var items = DefaultPresetService.BuildStandardItems(Array.Empty<InstalledAppEntry>());
        int addedFirst = DefaultPresetService.AppendInternalHospitalItems(items, Array.Empty<InstalledAppEntry>());
        int addedSecond = DefaultPresetService.AppendInternalHospitalItems(items, Array.Empty<InstalledAppEntry>());

        Assert.True(addedFirst >= 1);
        Assert.Equal(0, addedSecond);

        DockItem? onokai = items.Find(x => x.Type == DockItemType.Group && x.Title == "小野会");
        Assert.NotNull(onokai);
        Assert.Contains(onokai!.Children, c => c.TargetPath == "http://192.168.1.16/man/");
    }

    [Fact]
    public void DockLayoutCalculator_ShrinksThenEnablesScrollOnOverflow()
    {
        // 余裕あり: 設定サイズ維持・スクロール不要
        var normal = DockLayoutCalculator.Calculate(screenExtentDip: 1920, iconCount: 10, separatorCount: 1, baseIconSize: 48, maxMagnification: 1.65);
        Assert.Equal(48, normal.EffectiveIconSize);
        Assert.False(normal.NeedsScroll);

        // やや過多: 自動縮小してスクロール不要で収める
        var shrunk = DockLayoutCalculator.Calculate(screenExtentDip: 1280, iconCount: 24, separatorCount: 2, baseIconSize: 48, maxMagnification: 1.65);
        Assert.True(shrunk.EffectiveIconSize < 48 && shrunk.EffectiveIconSize >= DockLayoutCalculator.MinIconSize);
        Assert.False(shrunk.NeedsScroll);

        // 極端に大量: 最小サイズ(24px)固定＋スクロール有効
        var scroll = DockLayoutCalculator.Calculate(screenExtentDip: 1280, iconCount: 60, separatorCount: 2, baseIconSize: 48, maxMagnification: 1.65);
        Assert.Equal(DockLayoutCalculator.MinIconSize, scroll.EffectiveIconSize);
        Assert.True(scroll.NeedsScroll);
    }

    [Fact]
    public void IconExtractor_TrimsSmallTopLeftJumboIconToFullSize()
    {
        // 256x256透明キャンバスの左上48x48だけに描画された擬似JUMBOアイコンを作成
        int size = 256;
        int stride = size * 4;
        byte[] pixels = new byte[stride * size];
        for (int y = 0; y < 48; y++)
        {
            for (int x = 0; x < 48; x++)
            {
                int idx = y * stride + x * 4;
                pixels[idx + 0] = 255; // B
                pixels[idx + 1] = 120; // G
                pixels[idx + 2] = 40;  // R
                pixels[idx + 3] = 255; // A
            }
        }

        var raw = System.Windows.Media.Imaging.BitmapSource.Create(
            size, size, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, stride);

        var trimmed = IconExtractor.TrimSmallJumboCanvasIfNeeded(raw);
        Assert.InRange(trimmed.PixelWidth, 48, 52);
        Assert.InRange(trimmed.PixelHeight, 48, 52);
    }

    [Fact]
    public void ScreenEdgeMonitor_ExcludesCornersAndComputesFlickSpeed()
    {
        var screen = new System.Drawing.Rectangle(0, 0, 1920, 1080);

        // 右上の「×」ボタン付近(X=1900)と左上(X=50)は角除外で反応しない
        Assert.False(ScreenEdgeMonitor.IsCursorInTriggerZone(new System.Drawing.Point(1900, 0), screen, DockEdge.Top, excludeCorners: true));
        Assert.False(ScreenEdgeMonitor.IsCursorInTriggerZone(new System.Drawing.Point(50, 0), screen, DockEdge.Top, excludeCorners: true));

        // 中央付近の最上端(Y=1)は反応する
        Assert.True(ScreenEdgeMonitor.IsCursorInTriggerZone(new System.Drawing.Point(960, 1), screen, DockEdge.Top, excludeCorners: true));
        // 最上端から少し離れた位置(Y=10)は反応しない
        Assert.False(ScreenEdgeMonitor.IsCursorInTriggerZone(new System.Drawing.Point(960, 10), screen, DockEdge.Top, excludeCorners: true));

        // 25msで30px上端へ移動 = 1200 px/sec（フリック閾値650超過）
        double flickSpeed = ScreenEdgeMonitor.CalculateApproachSpeed(
            new System.Drawing.Point(960, 31),
            new System.Drawing.Point(960, 1),
            0.025,
            DockEdge.Top);
        Assert.True(flickSpeed >= ScreenEdgeMonitor.FlickSpeedThresholdPxPerSec);

        // ゆっくり移動 = 200 px/sec（閾値未満）
        double slowSpeed = ScreenEdgeMonitor.CalculateApproachSpeed(
            new System.Drawing.Point(960, 6),
            new System.Drawing.Point(960, 1),
            0.025,
            DockEdge.Top);
        Assert.True(slowSpeed < ScreenEdgeMonitor.FlickSpeedThresholdPxPerSec);
    }

    [Fact]
    public void GroupHoverStyle_DefaultsToFanAndPersistsListOrGrid()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "hover_style_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var svc = new ConfigService(tempFile);
            DockConfig cfg = svc.Load();
            Assert.Equal(GroupHoverStyle.Fan, cfg.GroupHoverStyle);

            cfg.GroupHoverStyle = GroupHoverStyle.List;
            svc.Save(cfg);
            Assert.Equal(GroupHoverStyle.List, svc.Load().GroupHoverStyle);

            cfg.GroupHoverStyle = GroupHoverStyle.Grid;
            svc.Save(cfg);
            Assert.Equal(GroupHoverStyle.Grid, svc.Load().GroupHoverStyle);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void ScreenEdgeMonitor_GetMonitorNativeResolution_ReturnsValidSize()
    {
        var primary = ScreenEdgeMonitor.GetTargetScreen(0);
        (int w, int h) = ScreenEdgeMonitor.GetMonitorNativeResolution(primary);
        Assert.True(w >= 640 && h >= 480);
    }

    [Fact]
    public void UpdateCheckService_GetCurrentVersionDisplay_FormatsV2Style()
    {
        string display = UpdateCheckService.GetCurrentVersionDisplay();
        Assert.Matches(@"^v2\.\d+(?:\.\d+)?$", display);
    }

    [Fact]
    public void FolderIconRenderer_RendersAllShapesAndColors_AndLabelsAreClean()
    {
        // 既存色＋2代目iMac 5色の背景色選択肢に括弧や絵文字が含まれないことを検証
        Assert.Contains(FolderIconRenderer.IconBackgroundChoices, c => c.Value == IconCandyColor.DarkGlass);
        Assert.Contains(FolderIconRenderer.IconBackgroundChoices, c => c.Value == IconCandyColor.LightGlass);
        Assert.Contains(FolderIconRenderer.IconBackgroundChoices, c => c.Value == IconCandyColor.Strawberry);
        Assert.Contains(FolderIconRenderer.IconBackgroundChoices, c => c.Value == IconCandyColor.Blueberry);
        Assert.Contains(FolderIconRenderer.IconBackgroundChoices, c => c.Value == IconCandyColor.Tangerine);
        Assert.Contains(FolderIconRenderer.IconBackgroundChoices, c => c.Value == IconCandyColor.Grape);
        Assert.Contains(FolderIconRenderer.IconBackgroundChoices, c => c.Value == IconCandyColor.Lime);

        foreach (var (_, label) in FolderIconRenderer.IconBackgroundChoices)
        {
            Assert.DoesNotContain("(", label);
            Assert.DoesNotContain("（", label);
        }

        foreach (var (color, _) in FolderIconRenderer.FolderColorChoices)
        {
            Assert.NotNull(FolderIconRenderer.GetIconBackgroundBrush(color));
            Assert.NotNull(FolderIconRenderer.GetIconBorderBrush(color));
            foreach (var (shape, _) in FolderIconRenderer.FolderShapeChoices)
            {
                var img = FolderIconRenderer.RenderFolderIcon(shape, color);
                Assert.NotNull(img);
                Assert.True(img.IsFrozen);
            }
        }
    }

    [Fact]
    public void ConfigService_RoundTripsV200IconBackgroundAndFolderCustomization()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "v200_cfg_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var svc = new ConfigService(tempFile);
            var cfg = new DockConfig
            {
                DefaultIconBackground = IconCandyColor.Blueberry,
                Items =
                {
                    new DockItem
                    {
                        Type = DockItemType.Folder,
                        Title = "共有書類",
                        TargetPath = @"C:\Shared\Docs",
                        IconBackgroundColor = IconCandyColor.Strawberry,
                        FolderColor = IconCandyColor.Tangerine,
                        FolderShape = FolderIconShape.Documents
                    }
                }
            };

            svc.Save(cfg);
            DockConfig loaded = svc.Load();

            Assert.Equal(IconCandyColor.Blueberry, loaded.DefaultIconBackground);
            Assert.Single(loaded.Items);
            DockItem folder = loaded.Items[0];
            Assert.Equal(IconCandyColor.Strawberry, folder.IconBackgroundColor);
            Assert.Equal(IconCandyColor.Tangerine, folder.FolderColor);
            Assert.Equal(FolderIconShape.Documents, folder.FolderShape);

            DockItem cloned = folder.Clone();
            Assert.Equal(folder.IconBackgroundColor, cloned.IconBackgroundColor);
            Assert.Equal(folder.FolderColor, cloned.FolderColor);
            Assert.Equal(folder.FolderShape, cloned.FolderShape);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void UpdateCheckService_ParseReleaseJson_ExtractsSetupExeAndSha256Assets()
    {
        const string sampleJson = """
        {
          "tag_name": "v2.1.0",
          "html_url": "https://github.com/pfutoz/MacDockLauncher/releases/tag/v2.1.0",
          "body": "自動アップデート機能を追加しました。",
          "assets": [
            {
              "name": "MacDockLauncher_Setup.exe",
              "browser_download_url": "https://example.com/MacDockLauncher_Setup.exe",
              "size": 65432100
            },
            {
              "name": "SHA256.txt",
              "browser_download_url": "https://example.com/SHA256.txt",
              "size": 128
            }
          ]
        }
        """;

        ParsedReleaseInfo? info = UpdateCheckService.ParseReleaseJson(sampleJson);
        Assert.NotNull(info);
        Assert.Equal("v2.1.0", info!.TagName);
        Assert.Equal("https://github.com/pfutoz/MacDockLauncher/releases/tag/v2.1.0", info.HtmlUrl);
        Assert.Equal("自動アップデート機能を追加しました。", info.Body);
        Assert.Equal("https://example.com/MacDockLauncher_Setup.exe", info.InstallerDownloadUrl);
        Assert.Equal("MacDockLauncher_Setup.exe", info.InstallerFileName);
        Assert.Equal(65432100L, info.InstallerSizeBytes);
        Assert.Equal("https://example.com/SHA256.txt", info.Sha256DownloadUrl);

        var result = new UpdateCheckResult(true, "2.0.0", "2.1.0", info.HtmlUrl!, info.InstallerDownloadUrl, info.InstallerFileName, info.InstallerSizeBytes, info.Sha256DownloadUrl, info.Body);
        Assert.True(result.CanAutoUpdate);
    }

    [Fact]
    public async System.Threading.Tasks.Task AutoUpdateService_Sha256ParseAndVerify_WorksCorrectly()
    {
        string tempExe = Path.Combine(Path.GetTempPath(), "upd_test_" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            byte[] fakePe = new byte[128];
            fakePe[0] = (byte)'M';
            fakePe[1] = (byte)'Z';
            fakePe[2] = 0x90;
            await File.WriteAllBytesAsync(tempExe, fakePe);

            Assert.True(AutoUpdateService.HasValidPeHeader(tempExe));

            string expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fakePe));
            string shaFileText = $"{expectedHash.ToLowerInvariant()}  MacDockLauncher_Setup.exe\r\n";

            Assert.True(AutoUpdateService.TryParseSha256Text(shaFileText, "MacDockLauncher_Setup.exe", out string? parsed));
            Assert.Equal(expectedHash, parsed);
            Assert.True(await AutoUpdateService.VerifySha256Async(tempExe, parsed!));
            Assert.False(await AutoUpdateService.VerifySha256Async(tempExe, new string('0', 64)));
        }
        finally
        {
            if (File.Exists(tempExe))
            {
                File.Delete(tempExe);
            }
        }
    }

    [Fact]
    public void AutoUpdateService_BuildInstallerArguments_SelectsScopeAndSilentFlags()
    {
        string userDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MacDockLauncher");
        string userArgs = AutoUpdateService.BuildInstallerArguments(userDir, silent: true);
        Assert.Contains("/VERYSILENT", userArgs);
        Assert.Contains("/AUTOUPDATE=1", userArgs);
        Assert.Contains("/CURRENTUSER", userArgs);
        Assert.Contains($"/DIR=\"{userDir}\"", userArgs);

        string pfDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MacDockLauncher");
        string allUsersArgs = AutoUpdateService.BuildInstallerArguments(pfDir, silent: true);
        Assert.Contains("/ALLUSERS", allUsersArgs);
        Assert.Contains("/AUTOUPDATE=1", allUsersArgs);
    }

    [Fact]
    public void ConfigService_RoundTripsAutoUpdateSettings()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "autoupd_cfg_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var svc = new ConfigService(tempFile);
            var cfg = new DockConfig
            {
                AutoUpdateMode = AutoUpdateMode.SilentAuto,
                SkippedUpdateVersion = "2.1.0"
            };
            svc.Save(cfg);

            DockConfig loaded = svc.Load();
            Assert.Equal(AutoUpdateMode.SilentAuto, loaded.AutoUpdateMode);
            Assert.Equal("2.1.0", loaded.SkippedUpdateVersion);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void DockToolTipHelper_TimingsAndFormatDetailText_WorkCorrectly()
    {
        Assert.Equal(430, DockToolTipHelper.InitialShowDelayMs);
        Assert.Equal(800, DockToolTipHelper.FullPathRevealDelayMs);
        Assert.Equal(@"C:\Tools\app.exe", DockToolTipHelper.FormatDetailText(@"C:\Tools\app.exe"));
        Assert.Equal("https://example.com/", DockToolTipHelper.FormatDetailText("https://example.com/"));
    }

    [Fact]
    public void ScreenEdgeMonitor_ResolveScreenIndex_HandlesReorderDisconnectAndReconnect()
    {
        var screens = new (string DeviceName, bool IsPrimary)[]
        {
            (@"\\.\DISPLAY2", false),
            (@"\\.\DISPLAY1", true),
            (@"\\.\DISPLAY3", false)
        };

        // デバイス名指定がある場合は、MonitorIndex がズレていても正しいモニタを選択
        Assert.Equal(2, ScreenEdgeMonitor.ResolveScreenIndex(screens, monitorIndex: 0, deviceName: @"\\.\DISPLAY3"));

        // 指定モニタが外れた場合はメインモニタ（Primary）へ安全にフォールバック
        var afterDisconnect = new (string DeviceName, bool IsPrimary)[]
        {
            (@"\\.\DISPLAY2", false),
            (@"\\.\DISPLAY1", true)
        };
        Assert.Equal(1, ScreenEdgeMonitor.ResolveScreenIndex(afterDisconnect, monitorIndex: 2, deviceName: @"\\.\DISPLAY3"));

        // 再接続されたら元のモニタへ自動復帰
        Assert.Equal(2, ScreenEdgeMonitor.ResolveScreenIndex(screens, monitorIndex: 2, deviceName: @"\\.\DISPLAY3"));

        // 旧設定（deviceName=null）は monitorIndex 互換
        Assert.Equal(0, ScreenEdgeMonitor.ResolveScreenIndex(screens, monitorIndex: 0, deviceName: null));
    }

    [Fact]
    public void ScreenEdgeMonitor_CalculateDockPhysicalPosition_StaysInsideMixedDpiTargetMonitor()
    {
        // 左サブモニタ（100% DPI, X=-2560, Y=-111, 2560x1440）
        var leftMon = new System.Drawing.Rectangle(-2560, -111, 2560, 1440);
        var posLeft = ScreenEdgeMonitor.CalculateDockPhysicalPosition(leftMon, 800, 140, 1.0, 1.0, DockEdge.Top);
        Assert.Equal(-2560 + (2560 - 800) / 2, posLeft.X);
        Assert.Equal(-111 - 10, posLeft.Y);

        // 右サブモニタ（100% DPI, X=3840, Y=0, 1920x1080）
        var rightMon = new System.Drawing.Rectangle(3840, 0, 1920, 1080);
        var posRight = ScreenEdgeMonitor.CalculateDockPhysicalPosition(rightMon, 800, 140, 1.0, 1.0, DockEdge.Top);
        Assert.Equal(3840 + (1920 - 800) / 2, posRight.X);
        Assert.Equal(-10, posRight.Y);

        // メイン4Kモニタ（125% DPI, X=0, Y=0, 3840x2160）
        var mainMon = new System.Drawing.Rectangle(0, 0, 3840, 2160);
        var posMain = ScreenEdgeMonitor.CalculateDockPhysicalPosition(mainMon, 800, 140, 1.25, 1.25, DockEdge.Top);
        Assert.Equal((3840 - 1000) / 2, posMain.X);
        Assert.Equal(-12, posMain.Y); // Math.Round(-10 * 1.25) = -12 (ToEven)
    }

    [Fact]
    public void InstalledAppsService_GetStartMenuApps_IncludesStoreAppsLikePaintOrNotepad()
    {
        var apps = InstalledAppsService.GetStartMenuApps();
        Assert.NotEmpty(apps);
        Assert.Contains(apps, a =>
            a.ShortcutPath.StartsWith(InstalledAppsService.ShellAppsFolderPrefix, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ConfigService_ShouldUseAppDataForBaseDir_ReturnsTrueForProgramFiles()
    {
        string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MacDockLauncher");
        Assert.True(ConfigService.ShouldUseAppDataForBaseDir(pf));

        string portable = Path.Combine(Path.GetTempPath(), "MacDockLauncher_Portable");
        Assert.False(ConfigService.ShouldUseAppDataForBaseDir(portable));
    }
}

