using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// Dockに並べるアイテム（アプリ・フォルダ・URL・グループ・特殊シェル）のアイコンを引っこ抜いてキャッシュする係やで。
/// <para>
/// Win32 API の SHGetFileInfo + SHGetImageList (SHIL_JUMBO: 256x256 → SHIL_EXTRALARGE: 48x48) で
/// なるべく高画質なアイコンを取ってくるで。256px非対応で左上に豆みたいにちっこく描かれたやつも自動で切り抜いたるわ！
/// </para>
/// </summary>
public static class IconExtractor
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource GetIcon(DockItem item)
    {
        if (item.Type == DockItemType.Group && string.IsNullOrWhiteSpace(item.CustomIconPath))
        {
            return CreateGroupIcon(item);
        }

        string cacheKey = $"{item.Type}|{item.CustomIconPath}|{item.TargetPath}|{item.Arguments}|{item.FolderColor}|{item.FolderShape}";
        if (Cache.TryGetValue(cacheKey, out ImageSource? cached))
        {
            return cached;
        }

        ImageSource icon = ResolveIcon(item);
        if (icon.CanFreeze)
        {
            icon.Freeze();
        }
        Cache[cacheKey] = icon;
        return icon;
    }

    public static ImageSource GetRecycleBinIcon(bool isFull)
    {
        string key = isFull ? "__RECYCLE_BIN_FULL__" : "__RECYCLE_BIN_EMPTY__";
        if (Cache.TryGetValue(key, out ImageSource? cached))
        {
            return cached;
        }

        ImageSource? icon = TryExtractStockIcon(isFull ? SIID_RECYCLERFULL : SIID_RECYCLER);
        icon ??= CreateVectorBadgeIcon("#475569", "#94A3B8", isFull ? "FULL" : "BIN");
        if (icon.CanFreeze)
        {
            icon.Freeze();
        }
        Cache[key] = icon;
        return icon;
    }

    private static ImageSource? TryExtractStockIcon(uint stockIconId)
    {
        try
        {
            var sii = new SHSTOCKICONINFO { cbSize = (uint)Marshal.SizeOf<SHSTOCKICONINFO>() };
            if (SHGetStockIconInfo(stockIconId, SHGSI_SYSICONINDEX, ref sii) == 0)
            {
                foreach (int shil in new[] { SHIL_JUMBO, SHIL_EXTRALARGE })
                {
                    Guid iidImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");
                    if (SHGetImageList(shil, ref iidImageList, out IImageList? imageList) == 0 && imageList is not null)
                    {
                        IntPtr hIcon = IntPtr.Zero;
                        try
                        {
                            if (imageList.GetIcon(sii.iSysImageIndex, ILD_TRANSPARENT, ref hIcon) == 0 && hIcon != IntPtr.Zero)
                            {
                                return ConvertHIconToImageSource(hIcon);
                            }
                        }
                        finally
                        {
                            if (hIcon != IntPtr.Zero)
                            {
                                DestroyIcon(hIcon);
                            }
                            Marshal.ReleaseComObject(imageList);
                        }
                    }
                }
            }

            var fallback = new SHSTOCKICONINFO { cbSize = (uint)Marshal.SizeOf<SHSTOCKICONINFO>() };
            if (SHGetStockIconInfo(stockIconId, SHGSI_ICON | SHGSI_LARGEICON, ref fallback) == 0 &&
                fallback.hIcon != IntPtr.Zero)
            {
                try
                {
                    return ConvertHIconToImageSource(fallback.hIcon);
                }
                finally
                {
                    DestroyIcon(fallback.hIcon);
                }
            }
        }
        catch
        {
            // フォールバックへ
        }

        return null;
    }

    public static ImageSource CreateStartButtonIcon()
    {
        const string key = "__WINDOWS_START_BUTTON__";
        if (Cache.TryGetValue(key, out ImageSource? cached))
        {
            return cached;
        }

        var group = new DrawingGroup();

        // Windows 11 風の鮮やかなブルー角丸ベース
        var bgBrush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#38BDF8"),
            (Color)ColorConverter.ConvertFromString("#0284C7"),
            45.0);
        group.Children.Add(new GeometryDrawing(
            bgBrush,
            new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 1.5),
            new RectangleGeometry(new Rect(4, 4, 56, 56), 15, 15)));

        // 上部のガラス光沢
        var gloss = new LinearGradientBrush(
            Color.FromArgb(80, 255, 255, 255),
            Color.FromArgb(0, 255, 255, 255),
            90.0);
        group.Children.Add(new GeometryDrawing(
            gloss,
            null,
            new RectangleGeometry(new Rect(6, 6, 52, 26), 13, 13)));

        // Windows 11 風の 4 ペインロゴ
        var panes = new GeometryGroup();
        panes.Children.Add(new RectangleGeometry(new Rect(17, 17, 13.5, 13.5), 2.5, 2.5));
        panes.Children.Add(new RectangleGeometry(new Rect(33.5, 17, 13.5, 13.5), 2.5, 2.5));
        panes.Children.Add(new RectangleGeometry(new Rect(17, 33.5, 13.5, 13.5), 2.5, 2.5));
        panes.Children.Add(new RectangleGeometry(new Rect(33.5, 33.5, 13.5, 13.5), 2.5, 2.5));
        group.Children.Add(new GeometryDrawing(Brushes.White, null, panes));

        var img = new DrawingImage(group);
        img.Freeze();
        Cache[key] = img;
        return img;
    }

    public static ImageSource CreateWindowsSettingsIcon()
    {
        const string key = "__WINDOWS_SETTINGS_HUB__";
        if (Cache.TryGetValue(key, out ImageSource? cached))
        {
            return cached;
        }

        var group = new DrawingGroup();

        // macOS / Win11 風メタリックブルーの角丸ベース
        var bgBrush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#3B82F6"),
            (Color)ColorConverter.ConvertFromString("#1E3A8A"),
            45.0);
        group.Children.Add(new GeometryDrawing(
            bgBrush,
            new Pen(new SolidColorBrush(Color.FromArgb(135, 255, 255, 255)), 1.6),
            new RectangleGeometry(new Rect(4, 4, 56, 56), 15, 15)));

        // 上部のガラス光沢
        var gloss = new LinearGradientBrush(
            Color.FromArgb(80, 255, 255, 255),
            Color.FromArgb(0, 255, 255, 255),
            90.0);
        group.Children.Add(new GeometryDrawing(
            gloss,
            null,
            new RectangleGeometry(new Rect(6, 6, 52, 26), 13, 13)));

        // ギアの歯（8本）＋外輪＋中央穴をベクター描画（4.5倍拡大してもくっきり）
        var gearGeo = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (int i = 0; i < 8; i++)
        {
            var tooth = new RectangleGeometry(new Rect(28.5, 13, 7, 38), 2.5, 2.5);
            tooth.Transform = new RotateTransform(i * 45.0, 32, 32);
            gearGeo.Children.Add(tooth);
        }
        gearGeo.Children.Add(new EllipseGeometry(new Point(32, 32), 14, 14));
        group.Children.Add(new GeometryDrawing(Brushes.White, null, gearGeo));

        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E3A8A")),
            null,
            new EllipseGeometry(new Point(32, 32), 6.5, 6.5)));

        var img = new DrawingImage(group);
        img.Freeze();
        Cache[key] = img;
        return img;
    }

    public static ImageSource CreateRecentStackIcon()
    {
        const string key = "__RECENT_STACK__";
        if (Cache.TryGetValue(key, out ImageSource? cached))
        {
            return cached;
        }

        var group = new DrawingGroup();
        // 後ろの重なりカード（Mac Stacks風）
        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromArgb(140, 148, 163, 184)),
            null,
            new RectangleGeometry(new Rect(10, 4, 44, 44), 10, 10)));
        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromArgb(190, 56, 189, 248)),
            null,
            new RectangleGeometry(new Rect(7, 8, 50, 46), 11, 11)));

        // 前面のメインカード
        var bgBrush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#38BDF8"),
            (Color)ColorConverter.ConvertFromString("#1D4ED8"),
            45.0);
        group.Children.Add(new GeometryDrawing(
            bgBrush,
            new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 1.5),
            new RectangleGeometry(new Rect(4, 12, 56, 48), 13, 13)));

        // 時計マーク（最近使った項目）
        var clockPen = new Pen(Brushes.White, 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        group.Children.Add(new GeometryDrawing(
            null,
            clockPen,
            new EllipseGeometry(new Point(32, 36), 13, 13)));

        var hands = new GeometryGroup();
        hands.Children.Add(new LineGeometry(new Point(32, 36), new Point(32, 28)));
        hands.Children.Add(new LineGeometry(new Point(32, 36), new Point(38, 39)));
        group.Children.Add(new GeometryDrawing(null, clockPen, hands));

        var img = new DrawingImage(group);
        img.Freeze();
        Cache[key] = img;
        return img;
    }

    private static ImageSource CreateGroupIcon(DockItem groupItem)
    {
        var group = new DrawingGroup();

        // Mac / iOS フォルダ風のすりガラス角丸ベース
        var bgBrush = new LinearGradientBrush(
            Color.FromArgb(205, 100, 116, 139),
            Color.FromArgb(225, 30, 41, 59),
            45.0);
        group.Children.Add(new GeometryDrawing(
            bgBrush,
            new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 1.6),
            new RectangleGeometry(new Rect(3, 3, 58, 58), 15, 15)));

        // グループ内の先頭最大4アイテムを2x2グリッドで描画
        var slots = new[]
        {
            new Rect(10, 10, 19, 19),
            new Rect(35, 10, 19, 19),
            new Rect(10, 35, 19, 19),
            new Rect(35, 35, 19, 19)
        };

        int count = 0;
        if (groupItem.Children is not null)
        {
            foreach (DockItem child in GroupItemSorter.Sort(groupItem.Children, groupItem.SortOrder))
            {
                if (child.Type == DockItemType.Separator || child.Type == DockItemType.Group)
                {
                    continue;
                }
                if (count >= 4)
                {
                    break;
                }

                ImageSource childIcon = GetIcon(child);
                group.Children.Add(new ImageDrawing(childIcon, slots[count]));
                count++;
            }
        }

        if (count == 0)
        {
            // 空グループ用のミニドット4つ
            var dotBrush = new SolidColorBrush(Color.FromArgb(160, 226, 232, 240));
            foreach (Rect r in slots)
            {
                group.Children.Add(new GeometryDrawing(dotBrush, null, new RectangleGeometry(new Rect(r.X + 3, r.Y + 3, 13, 13), 4, 4)));
            }
        }

        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    public static void ClearCache() => Cache.Clear();

    public static async Task<ImageSource?> FetchUrlFaviconAsync(DockItem item)
    {
        if (item.Type != DockItemType.Url ||
            !string.IsNullOrWhiteSpace(item.CustomIconPath) ||
            string.IsNullOrWhiteSpace(item.TargetPath))
        {
            return null;
        }

        int minPx = PopularWebSitesService.FindByUrl(item.TargetPath) is not null ? 64 : 0;
        ImageSource? fetched = await FaviconService.FetchAndCacheAsync(item.TargetPath, minPx).ConfigureAwait(false);
        if (fetched is not null)
        {
            string cacheKey = $"{item.Type}|{item.CustomIconPath}|{item.TargetPath}|{item.Arguments}|{item.FolderColor}|{item.FolderShape}";
            Cache[cacheKey] = fetched;
        }

        return fetched;
    }

    private static ImageSource ResolveIcon(DockItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.CustomIconPath) && File.Exists(item.CustomIconPath))
        {
            ImageSource? custom = TryLoadImageFile(item.CustomIconPath) ?? TryExtractShellIcon(item.CustomIconPath);
            if (custom is not null)
            {
                return custom;
            }
        }

        // フォルダショートカットで色または形・図案がカスタム設定されとる場合はベクター描画するで
        if (item.Type == DockItemType.Folder &&
            (item.FolderShape != FolderIconShape.SystemDefault || item.FolderColor != IconCandyColor.None))
        {
            return FolderIconRenderer.RenderFolderIcon(item.FolderShape, item.FolderColor);
        }

        if (item.Type == DockItemType.Url)
        {
            PopularWebSite? knownSite = PopularWebSitesService.FindByUrl(item.TargetPath);
            int minPx = knownSite is not null ? 64 : 0;

            ImageSource? cachedFavicon = FaviconService.TryLoadCachedFavicon(item.TargetPath, minPx);
            if (cachedFavicon is not null)
            {
                return cachedFavicon;
            }

            if (knownSite is not null)
            {
                return PopularWebSitesService.CreateBrandIcon(knownSite);
            }

            return CreateVectorBadgeIcon("#0284C7", "#38BDF8", "WEB");
        }

        // Windows クイック設定 URI（ms-settings:display 等）の専用高解像度アイコン
        if (item.TargetPath.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ||
            item.TargetPath.Equals("control.exe", StringComparison.OrdinalIgnoreCase))
        {
            ImageSource? quickIcon = WindowsSettingsQuickService.TryGetQuickSettingIcon(item.TargetPath);
            if (quickIcon is not null)
            {
                return quickIcon;
            }
            return CreateWindowsSettingsIcon();
        }

        if (!string.IsNullOrWhiteSpace(item.Arguments))
        {
            if (item.Arguments.Contains("MyComputerFolder", StringComparison.OrdinalIgnoreCase))
            {
                return CreateVectorBadgeIcon("#0F766E", "#2DD4BF", "PC");
            }
            if (item.Arguments.Contains("NetworkPlacesFolder", StringComparison.OrdinalIgnoreCase))
            {
                return CreateVectorBadgeIcon("#0369A1", "#38BDF8", "NET");
            }
            if (item.Arguments.Contains("RecycleBinFolder", StringComparison.OrdinalIgnoreCase))
            {
                return CreateVectorBadgeIcon("#475569", "#94A3B8", "BIN");
            }
        }

        // Windows 11 ストアアプリ / MSIX (shell:AppsFolder\<AUMID>) のネイティブ高解像度アイコン取得
        if (!string.IsNullOrWhiteSpace(item.TargetPath) &&
            item.TargetPath.StartsWith(InstalledAppsService.ShellAppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            ImageSource? appIcon = TryExtractShellItemImage(item.TargetPath, 256);
            if (appIcon is not null)
            {
                return appIcon;
            }
        }

        if (!string.IsNullOrWhiteSpace(item.TargetPath) &&
            (File.Exists(item.TargetPath) || Directory.Exists(item.TargetPath)))
        {
            ImageSource? extracted = TryExtractShellIcon(item.TargetPath);
            if (extracted is not null)
            {
                return extracted;
            }
        }

        return item.Type switch
        {
            DockItemType.Folder => CreateVectorBadgeIcon("#D97706", "#FBBF24", "DIR"),
            DockItemType.Url => CreateVectorBadgeIcon("#0284C7", "#38BDF8", "WEB"),
            _ => CreateVectorBadgeIcon("#475569", "#94A3B8", "APP")
        };
    }

    private static ImageSource? TryLoadImageFile(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".ico"))
        {
            return null;
        }

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.DecodePixelWidth = 128;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? TryExtractShellIcon(string path)
    {
        try
        {
            // まず超高解像度（256x256 JUMBO）→ 次に 48x48 ExtraLarge の順でシステムイメージリストから取得
            var shfi = new SHFILEINFO();
            uint flags = SHGFI_SYSICONINDEX;
            IntPtr res = SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf(shfi), flags);
            if (res != IntPtr.Zero)
            {
                foreach (int shil in new[] { SHIL_JUMBO, SHIL_EXTRALARGE })
                {
                    Guid iidImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");
                    if (SHGetImageList(shil, ref iidImageList, out IImageList? imageList) == 0 && imageList is not null)
                    {
                        IntPtr hIcon = IntPtr.Zero;
                        try
                        {
                            if (imageList.GetIcon(shfi.iIcon, ILD_TRANSPARENT, ref hIcon) == 0 && hIcon != IntPtr.Zero)
                            {
                                return ConvertHIconToImageSource(hIcon);
                            }
                        }
                        finally
                        {
                            if (hIcon != IntPtr.Zero)
                            {
                                DestroyIcon(hIcon);
                            }
                            Marshal.ReleaseComObject(imageList);
                        }
                    }
                }
            }

            // フォールバック: 標準の LargeIcon (32x32)
            var fallback = new SHFILEINFO();
            IntPtr hRes = SHGetFileInfo(path, 0, ref fallback, (uint)Marshal.SizeOf(fallback), SHGFI_ICON | SHGFI_LARGEICON);
            if (hRes != IntPtr.Zero && fallback.hIcon != IntPtr.Zero)
            {
                try
                {
                    return ConvertHIconToImageSource(fallback.hIcon);
                }
                finally
                {
                    DestroyIcon(fallback.hIcon);
                }
            }
        }
        catch
        {
            // フォールバックへ
        }

        return null;
    }

    private static ImageSource ConvertHIconToImageSource(IntPtr hIcon)
    {
        BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
            hIcon,
            Int32Rect.Empty,
            BitmapSizeOptions.FromEmptyOptions());

        BitmapSource normalized = TrimSmallJumboCanvasIfNeeded(source);
        if (normalized.CanFreeze)
        {
            normalized.Freeze();
        }
        return normalized;
    }

    /// <summary>
    /// Windows の SHIL_JUMBO (256x256) は、高解像度アイコンを持たないアプリの場合
    /// 256x256透明キャンバスの左上(32x32 / 48x48)に小さく描画して返す仕様があります。
    /// 非透明領域がキャンバスの半分未満しか使っていない場合は、実描画領域を正方形クロップして
    /// 他のアイコンと同じフルサイズで表示されるように補正します。
    /// </summary>
    public static BitmapSource TrimSmallJumboCanvasIfNeeded(BitmapSource source)
    {
        int w = source.PixelWidth;
        int h = source.PixelHeight;
        if (w < 64 || h < 64)
        {
            return source;
        }

        try
        {
            BitmapSource bgra = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            bgra.CopyPixels(pixels, stride, 0);

            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int y = 0; y < h; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < w; x++)
                {
                    byte alpha = pixels[rowOffset + (x * 4) + 3];
                    if (alpha > 8)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxX < minX || maxY < minY)
            {
                return source;
            }

            int contentW = maxX - minX + 1;
            int contentH = maxY - minY + 1;
            int maxContent = Math.Max(contentW, contentH);

            // 非透明領域がキャンバス幅の55%未満なら「JUMBO左上に小さく寄ったアイコン」と判定して切り抜く
            if (maxContent < Math.Min(w, h) * 0.55)
            {
                int side = Math.Min(Math.Min(w, h), maxContent + 2);
                int cx = minX + (contentW / 2);
                int cy = minY + (contentH / 2);
                int cropX = Math.Clamp(cx - (side / 2), 0, w - side);
                int cropY = Math.Clamp(cy - (side / 2), 0, h - side);

                var cropped = new CroppedBitmap(bgra, new Int32Rect(cropX, cropY, side, side));
                cropped.Freeze();
                return cropped;
            }
        }
        catch
        {
            // ピクセル解析失敗時はそのまま返す
        }

        return source;
    }

    private static ImageSource CreateVectorBadgeIcon(string primaryHex, string lightHex, string label)
    {
        var group = new DrawingGroup();

        var bgBrush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(lightHex),
            (Color)ColorConverter.ConvertFromString(primaryHex),
            45.0);

        group.Children.Add(new GeometryDrawing(
            bgBrush,
            new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1.5),
            new RectangleGeometry(new Rect(4, 4, 56, 56), 14, 14)));

        var text = new FormattedText(
            label,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            16,
            Brushes.White,
            1.0);

        var textGeo = text.BuildGeometry(new Point((64 - text.Width) / 2.0, (64 - text.Height) / 2.0));
        group.Children.Add(new GeometryDrawing(Brushes.White, null, textGeo));

        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const uint SHGSI_ICON = 0x000000100;
    private const uint SHGSI_LARGEICON = 0x000000000;
    private const uint SHGSI_SYSICONINDEX = 0x000004000;
    private const uint SIID_RECYCLER = 31;
    private const uint SIID_RECYCLERFULL = 32;
    private const int SHIL_EXTRALARGE = 0x2;
    private const int SHIL_JUMBO = 0x4;
    private const int ILD_TRANSPARENT = 0x00000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHSTOCKICONINFO
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetStockIconInfo(uint siid, uint uFlags, ref SHSTOCKICONINFO psii);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("shell32.dll", EntryPoint = "#727")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList? ppv);

    private static ImageSource? TryExtractShellItemImage(string parsingName, int sizePx)
    {
        try
        {
            Guid iidFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
            int hr = SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iidFactory, out IShellItemImageFactory? factory);
            if (hr != 0 || factory is null)
            {
                return null;
            }

            IntPtr hBitmap = IntPtr.Zero;
            try
            {
                var sz = new SIZE { cx = sizePx, cy = sizePx };
                hr = factory.GetImage(sz, SIIGBF_BIGGERSIZEOK | SIIGBF_ICONONLY, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero)
                {
                    hr = factory.GetImage(sz, SIIGBF_BIGGERSIZEOK, out hBitmap);
                }

                if (hr != 0 || hBitmap == IntPtr.Zero)
                {
                    return null;
                }

                BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                if (hBitmap != IntPtr.Zero)
                {
                    DeleteObject(hBitmap);
                }
                Marshal.ReleaseComObject(factory);
            }
        }
        catch
        {
            return null;
        }
    }

    private const uint SIIGBF_BIGGERSIZEOK = 0x00000001;
    private const uint SIIGBF_ICONONLY = 0x00000004;

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        out IShellItemImageFactory? ppv);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, uint flags, out IntPtr phbm);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [ComImport]
    [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
        int ReplaceIcon(int i, IntPtr hicon, ref int pi);
        int SetOverlayImage(int iImage, int iOverlay);
        int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
        int Draw(IntPtr pimldp);
        int Remove(int i);
        int GetIcon(int i, int flags, ref IntPtr picon);
    }
}

