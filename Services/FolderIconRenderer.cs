using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using MacDockLauncher.Models;

namespace MacDockLauncher.Services;

/// <summary>
/// 2代目 iMac G3（5色キャンディカラー）＋既存カラーのアイコン背景ブラシ生成と、
/// ディレクトリショートカット用のカスタムフォルダアイコン（色×形・図案）をベクター描画する係やで。
/// 4.5倍に拡大してもドットが潰れへんように全部 WPF の GeometryDrawing でくっきり描くで！
/// </summary>
public static class FolderIconRenderer
{
    /// <summary>
    /// アイコン背景色として選択できるカラー一覧（既存色＋iMac 5色）やで。
    /// 色の前にアイコンを置かず、カッコ付解説も入れへんシンプル表記にしとるで。
    /// </summary>
    public static IReadOnlyList<(IconCandyColor Value, string Label)> IconBackgroundChoices { get; } = new[]
    {
        (IconCandyColor.None, "なし"),
        (IconCandyColor.DarkGlass, "ダークグラス"),
        (IconCandyColor.LightGlass, "ライトグラス"),
        (IconCandyColor.Strawberry, "ストロベリー"),
        (IconCandyColor.Blueberry, "ブルーベリー"),
        (IconCandyColor.Tangerine, "タンジェリン"),
        (IconCandyColor.Grape, "グレープ"),
        (IconCandyColor.Lime, "ライム")
    };

    /// <summary>
    /// フォルダの色として選択できるカラー一覧やで。
    /// </summary>
    public static IReadOnlyList<(IconCandyColor Value, string Label)> FolderColorChoices { get; } = new[]
    {
        (IconCandyColor.None, "標準"),
        (IconCandyColor.Strawberry, "ストロベリー"),
        (IconCandyColor.Blueberry, "ブルーベリー"),
        (IconCandyColor.Tangerine, "タンジェリン"),
        (IconCandyColor.Grape, "グレープ"),
        (IconCandyColor.Lime, "ライム"),
        (IconCandyColor.Gold, "ゴールド"),
        (IconCandyColor.Slate, "スレート"),
        (IconCandyColor.DarkGlass, "ダークグラス"),
        (IconCandyColor.LightGlass, "ライトグラス")
    };

    /// <summary>
    /// フォルダの形・図案の選択肢一覧やで。
    /// </summary>
    public static IReadOnlyList<(FolderIconShape Value, string Label)> FolderShapeChoices { get; } = new[]
    {
        (FolderIconShape.SystemDefault, "標準"),
        (FolderIconShape.ClassicFolder, "クラシックフォルダ"),
        (FolderIconShape.RoundedFolder, "丸フォルダ"),
        (FolderIconShape.Documents, "書類"),
        (FolderIconShape.Cloud, "クラウド"),
        (FolderIconShape.Gear, "設定"),
        (FolderIconShape.Star, "お気に入り"),
        (FolderIconShape.Download, "ダウンロード"),
        (FolderIconShape.Image, "画像"),
        (FolderIconShape.Code, "コード"),
        (FolderIconShape.Music, "音楽"),
        (FolderIconShape.Archive, "アーカイブ")
    };

    public static string GetColorLabel(IconCandyColor color) => color switch
    {
        IconCandyColor.None => "なし",
        IconCandyColor.DarkGlass => "ダークグラス",
        IconCandyColor.LightGlass => "ライトグラス",
        IconCandyColor.Strawberry => "ストロベリー",
        IconCandyColor.Blueberry => "ブルーベリー",
        IconCandyColor.Tangerine => "タンジェリン",
        IconCandyColor.Grape => "グレープ",
        IconCandyColor.Lime => "ライム",
        IconCandyColor.Gold => "ゴールド",
        IconCandyColor.Slate => "スレート",
        _ => "なし"
    };

    public static string GetShapeLabel(FolderIconShape shape) => shape switch
    {
        FolderIconShape.SystemDefault => "標準",
        FolderIconShape.ClassicFolder => "クラシックフォルダ",
        FolderIconShape.RoundedFolder => "丸フォルダ",
        FolderIconShape.Documents => "書類",
        FolderIconShape.Cloud => "クラウド",
        FolderIconShape.Gear => "設定",
        FolderIconShape.Star => "お気に入り",
        FolderIconShape.Download => "ダウンロード",
        FolderIconShape.Image => "画像",
        FolderIconShape.Code => "コード",
        FolderIconShape.Music => "音楽",
        FolderIconShape.Archive => "アーカイブ",
        _ => "標準"
    };

    /// <summary>
    /// アイコンスロットの背景（角丸タイル）に塗るキャンディガラスブラシを返すで。
    /// </summary>
    public static Brush GetIconBackgroundBrush(IconCandyColor color)
    {
        if (color == IconCandyColor.None)
        {
            return Brushes.Transparent;
        }

        var (top, bottom) = color switch
        {
            IconCandyColor.DarkGlass => (Color.FromArgb(175, 30, 41, 59), Color.FromArgb(205, 15, 23, 42)),
            IconCandyColor.LightGlass => (Color.FromArgb(205, 248, 250, 252), Color.FromArgb(185, 226, 232, 240)),
            IconCandyColor.Strawberry => (Color.FromArgb(215, 244, 63, 134), Color.FromArgb(225, 190, 24, 93)),
            IconCandyColor.Blueberry => (Color.FromArgb(215, 59, 130, 246), Color.FromArgb(225, 29, 78, 216)),
            IconCandyColor.Tangerine => (Color.FromArgb(215, 249, 115, 22), Color.FromArgb(225, 194, 65, 12)),
            IconCandyColor.Grape => (Color.FromArgb(215, 139, 92, 246), Color.FromArgb(225, 91, 33, 182)),
            IconCandyColor.Lime => (Color.FromArgb(215, 132, 204, 22), Color.FromArgb(225, 77, 124, 15)),
            IconCandyColor.Gold => (Color.FromArgb(215, 250, 204, 21), Color.FromArgb(225, 202, 138, 4)),
            IconCandyColor.Slate => (Color.FromArgb(215, 100, 116, 139), Color.FromArgb(225, 51, 65, 85)),
            _ => (Colors.Transparent, Colors.Transparent)
        };

        var brush = new LinearGradientBrush(top, bottom, 90.0);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// アイコンスロットの枠線（ハイライト縁取り）ブラシを返すで。
    /// </summary>
    public static Brush GetIconBorderBrush(IconCandyColor color)
    {
        if (color == IconCandyColor.None)
        {
            return Brushes.Transparent;
        }

        Color borderColor = color switch
        {
            IconCandyColor.DarkGlass => Color.FromArgb(110, 255, 255, 255),
            IconCandyColor.LightGlass => Color.FromArgb(150, 148, 163, 184),
            IconCandyColor.Strawberry => Color.FromArgb(160, 251, 207, 232),
            IconCandyColor.Blueberry => Color.FromArgb(160, 186, 230, 253),
            IconCandyColor.Tangerine => Color.FromArgb(160, 254, 215, 170),
            IconCandyColor.Grape => Color.FromArgb(160, 221, 214, 254),
            IconCandyColor.Lime => Color.FromArgb(160, 217, 249, 157),
            IconCandyColor.Gold => Color.FromArgb(160, 254, 240, 138),
            IconCandyColor.Slate => Color.FromArgb(150, 203, 213, 225),
            _ => Colors.Transparent
        };

        var brush = new SolidColorBrush(borderColor);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// 指定された色と形・図案でカスタムフォルダアイコン（64x64 座標系のベクター DrawingImage）を生成するで。
    /// </summary>
    public static ImageSource RenderFolderIcon(FolderIconShape shape, IconCandyColor color)
    {
        var (tabHex, bodyLightHex, bodyDarkHex, glyphColor) = GetFolderPalette(color);

        var group = new DrawingGroup();

        // 透明な64x64枠を敷いておくとアスペクト比が常に正方形で安定するで
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 64, 64))));

        bool isRounded = shape == FolderIconShape.RoundedFolder;
        double cornerR = isRounded ? 10.0 : 5.0;

        // 1. 背面タブ付きフォルダ本体
        var tabBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(tabHex));
        var tabGeo = Geometry.Parse(isRounded
            ? "M 6,16 C 6,11 10,9 14,9 L 25,9 C 28,9 30,11 32,14 L 54,14 C 58,14 60,17 60,21 L 60,46 C 60,51 56,55 51,55 L 13,55 C 8,55 6,51 6,46 Z"
            : "M 5,15 C 5,11 8,9 12,9 L 24,9 C 27,9 29,11 31,14 L 55,14 C 58,14 60,16 60,19 L 60,49 C 60,53 57,55 53,55 L 11,55 C 7,55 5,53 5,49 Z");
        group.Children.Add(new GeometryDrawing(tabBrush, null, tabGeo));

        // 2. 前面フォルダポケット（グラデーション＋光沢ハイライト）
        var bodyBrush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(bodyLightHex),
            (Color)ColorConverter.ConvertFromString(bodyDarkHex),
            90.0);
        var borderPen = new Pen(new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), 1.2);
        var frontRect = new RectangleGeometry(new Rect(5, 19, 55, 36), cornerR, cornerR);
        group.Children.Add(new GeometryDrawing(bodyBrush, borderPen, frontRect));

        // 上部のうっすらガラス光沢
        var glossBrush = new LinearGradientBrush(
            Color.FromArgb(85, 255, 255, 255),
            Color.FromArgb(0, 255, 255, 255),
            90.0);
        group.Children.Add(new GeometryDrawing(
            glossBrush,
            null,
            new RectangleGeometry(new Rect(6.5, 20.5, 52, 13), Math.Max(3, cornerR - 1.5), Math.Max(3, cornerR - 1.5))));

        // 3. 図案（グリフ）を前面ポケットの中央に重ねるで
        AddOverlayGlyph(group, shape, glyphColor);

        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    private static (string TabHex, string BodyLightHex, string BodyDarkHex, Color GlyphColor) GetFolderPalette(IconCandyColor color) => color switch
    {
        IconCandyColor.Strawberry => ("#BE185D", "#FB7185", "#E11D48", Colors.White),
        IconCandyColor.Blueberry => ("#1D4ED8", "#60A5FA", "#2563EB", Colors.White),
        IconCandyColor.Tangerine => ("#C2410C", "#FB923C", "#EA580C", Colors.White),
        IconCandyColor.Grape => ("#5B21B6", "#A78BFA", "#7C3AED", Colors.White),
        IconCandyColor.Lime => ("#4D7C0F", "#A3E635", "#65A30D", Colors.White),
        IconCandyColor.Gold => ("#B45309", "#FDE047", "#EAB308", Color.FromRgb(120, 53, 15)),
        IconCandyColor.Slate => ("#334155", "#94A3B8", "#475569", Colors.White),
        IconCandyColor.DarkGlass => ("#0F172A", "#475569", "#1E293B", Colors.White),
        IconCandyColor.LightGlass => ("#94A3B8", "#F8FAFC", "#CBD5E1", Color.FromRgb(51, 65, 85)),
        // None / 標準は爽やかなブルー系フォルダ
        _ => ("#1D4ED8", "#60A5FA", "#2563EB", Colors.White)
    };

    private static void AddOverlayGlyph(DrawingGroup group, FolderIconShape shape, Color glyphColor)
    {
        if (shape is FolderIconShape.SystemDefault or FolderIconShape.ClassicFolder or FolderIconShape.RoundedFolder)
        {
            return;
        }

        var fillBrush = new SolidColorBrush(Color.FromArgb(230, glyphColor.R, glyphColor.G, glyphColor.B));
        var strokePen = new Pen(fillBrush, 2.4)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };

        switch (shape)
        {
            case FolderIconShape.Documents:
            {
                // 書類ページ＋横線3本
                var docOutline = Geometry.Parse("M 24,25 L 35,25 L 40,30 L 40,48 L 24,48 Z");
                group.Children.Add(new GeometryDrawing(null, strokePen, docOutline));
                var lines = new GeometryGroup();
                lines.Children.Add(new LineGeometry(new Point(27.5, 34), new Point(36.5, 34)));
                lines.Children.Add(new LineGeometry(new Point(27.5, 39), new Point(36.5, 39)));
                lines.Children.Add(new LineGeometry(new Point(27.5, 44), new Point(33.5, 44)));
                group.Children.Add(new GeometryDrawing(null, strokePen, lines));
                break;
            }
            case FolderIconShape.Cloud:
            {
                // 共有・クラウドシルエット
                var cloud = Geometry.Parse("M 23,45 C 18.5,45 16,41.8 16,38.5 C 16,35.4 18.4,32.8 21.6,32.4 C 22.8,28.2 26.6,25.5 31.2,25.5 C 36.2,25.5 40.2,29.0 40.9,33.5 C 44.2,34.0 46.5,36.6 46.5,39.5 C 46.5,42.8 43.8,45 40.2,45 Z");
                group.Children.Add(new GeometryDrawing(fillBrush, null, cloud));
                break;
            }
            case FolderIconShape.Gear:
            {
                // 設定ギア（8枚歯＋中心穴）
                var gear = new GeometryGroup { FillRule = FillRule.Nonzero };
                for (int i = 0; i < 8; i++)
                {
                    var tooth = new RectangleGeometry(new Rect(30.5, 25.5, 3.0, 23.0), 1.2, 1.2);
                    tooth.Transform = new RotateTransform(i * 45.0, 32, 37);
                    gear.Children.Add(tooth);
                }
                gear.Children.Add(new EllipseGeometry(new Point(32, 37), 8.2, 8.2));
                var combined = new CombinedGeometry(GeometryCombineMode.Exclude, gear, new EllipseGeometry(new Point(32, 37), 3.6, 3.6));
                group.Children.Add(new GeometryDrawing(fillBrush, null, combined));
                break;
            }
            case FolderIconShape.Star:
            {
                // お気に入り星マーク
                var star = Geometry.Parse("M 32,25 L 35.1,32.1 L 42.8,32.8 L 36.9,37.8 L 38.7,45.5 L 32,41.4 L 25.3,45.5 L 27.1,37.8 L 21.2,32.8 L 28.9,32.1 Z");
                group.Children.Add(new GeometryDrawing(fillBrush, null, star));
                break;
            }
            case FolderIconShape.Download:
            {
                // 下矢印＋トレイ
                var dl = new GeometryGroup();
                dl.Children.Add(new LineGeometry(new Point(32, 26), new Point(32, 41)));
                dl.Children.Add(Geometry.Parse("M 26,35.5 L 32,41.5 L 38,35.5"));
                dl.Children.Add(Geometry.Parse("M 22,42 L 22,46.5 L 42,46.5 L 42,42"));
                group.Children.Add(new GeometryDrawing(null, strokePen, dl));
                break;
            }
            case FolderIconShape.Image:
            {
                // 額縁＋山＋太陽
                group.Children.Add(new GeometryDrawing(null, strokePen, new RectangleGeometry(new Rect(21, 27, 22, 19), 2.5, 2.5)));
                group.Children.Add(new GeometryDrawing(fillBrush, null, new EllipseGeometry(new Point(27, 32.5), 2.2, 2.2)));
                var mountain = Geometry.Parse("M 23,44.5 L 29.5,37.5 L 34,41.5 L 37.5,36 L 41.5,44.5 Z");
                group.Children.Add(new GeometryDrawing(fillBrush, null, mountain));
                break;
            }
            case FolderIconShape.Code:
            {
                // < / > コードブラケット
                var code = new GeometryGroup();
                code.Children.Add(Geometry.Parse("M 26,31 L 20.5,37 L 26,43"));
                code.Children.Add(Geometry.Parse("M 38,31 L 43.5,37 L 38,43"));
                code.Children.Add(new LineGeometry(new Point(34, 29), new Point(30, 45)));
                group.Children.Add(new GeometryDrawing(null, strokePen, code));
                break;
            }
            case FolderIconShape.Music:
            {
                // 音符（連桁八分音符）
                var noteStem = Geometry.Parse("M 28,43 L 28,29 L 40,26.5 L 40,40.5");
                group.Children.Add(new GeometryDrawing(null, strokePen, noteStem));
                group.Children.Add(new GeometryDrawing(fillBrush, null, new EllipseGeometry(new Point(25.5, 43.5), 3.3, 2.5)));
                group.Children.Add(new GeometryDrawing(fillBrush, null, new EllipseGeometry(new Point(37.5, 41.0), 3.3, 2.5)));
                break;
            }
            case FolderIconShape.Archive:
            {
                // ジッパー付きアーカイブボックス
                group.Children.Add(new GeometryDrawing(null, strokePen, new RectangleGeometry(new Rect(23, 26, 18, 21), 2.5, 2.5)));
                var zip = new GeometryGroup();
                zip.Children.Add(new LineGeometry(new Point(32, 27), new Point(32, 30)));
                zip.Children.Add(new LineGeometry(new Point(32, 33), new Point(32, 36)));
                zip.Children.Add(new RectangleGeometry(new Rect(29.5, 38.5, 5, 5), 1, 1));
                group.Children.Add(new GeometryDrawing(fillBrush, strokePen, zip));
                break;
            }
        }
    }
}

