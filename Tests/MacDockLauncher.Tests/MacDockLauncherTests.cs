using System;
using System.IO;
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
}

