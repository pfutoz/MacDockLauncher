using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using MacDockLauncher.Models;
using MacDockLauncher.Services;
using Forms = System.Windows.Forms;

namespace MacDockLauncher.Views;

/// <summary>
/// HoverFan: macOS Fan スタック風の美しい扇状カーブ＆浮遊ピルラベルで展開するウィンドウやで！
/// ・アイコンは Dock 本体より少し大きめ（1.15倍）で見やすくクリックしやすい
/// ・1列で収まるときはゆるやかな扇カーブ＋わずかな傾き＋先端の丸いアクションボタン
/// ・大量アイテム時は自動で 2列・3列… の整列表示へ切り替わるで！
/// </summary>
public partial class HoverStackWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const double PillMaxWidth = 176.0;
    private const double IconLabelGap = 10.0;

    private readonly DockConfig _config;
    private readonly double _iconSize;
    private readonly Action<DockItem> _onLaunchItem;
    private readonly Action? _onOpenFullView;
    private readonly string? _fullViewLabel;
    private readonly bool _closeOnDeactivate;
    private double? _rootIconCenterXInWindow;
    private bool _isClosing;
    private bool _isAnimatedOut;

    public string AnchorKey { get; }

    public event Action? PointerEntered;
    public event Action? PointerExited;

    public HoverStackWindow(
        DockConfig config,
        string anchorKey,
        double dockIconSize,
        Action<DockItem> onLaunchItem,
        Action? onOpenFullView = null,
        string? fullViewLabel = null,
        bool closeOnDeactivate = false)
    {
        InitializeComponent();
        _config = config;
        AnchorKey = anchorKey;
        _iconSize = HoverStackLayoutCalculator.CalculateFanIconSize(dockIconSize);
        _onLaunchItem = onLaunchItem;
        _onOpenFullView = onOpenFullView;
        _fullViewLabel = fullViewLabel;
        _closeOnDeactivate = closeOnDeactivate;

        if (_closeOnDeactivate)
        {
            ShowActivated = true;
            Deactivated += (_, _) =>
            {
                if (!_isClosing && !_isAnimatedOut)
                {
                    _ = Dispatcher.BeginInvoke(CloseSmoothly);
                }
            };
            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CloseSmoothly();
                }
            };
        }

        SourceInitialized += OnSourceInitialized;
        Closing += (_, _) => _isClosing = true;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        int extraFlags = _closeOnDeactivate ? WS_EX_TOOLWINDOW : (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | extraFlags);
    }

    public void ShowGroupItems(DockItem groupItem, FrameworkElement anchor)
    {
        List<DockItem> sorted = GroupItemSorter.Sort(groupItem.Children, groupItem.SortOrder);
        List<FanDisplayEntry> entries = sorted
            .Select(c => new FanDisplayEntry(c, c.Title, IsActionButton: false))
            .ToList();

        if (entries.Count == 0)
        {
            return;
        }

        if (_onOpenFullView is not null)
        {
            entries.Add(new FanDisplayEntry(null, _fullViewLabel ?? "編集ウィンドウで開く", IsActionButton: true));
        }

        GroupHoverStyle effectiveStyle = groupItem.HoverStyleOverride ?? _config.GroupHoverStyle;
        PopulateAndShow(entries, anchor, effectiveStyle);
    }

    public void ShowCustomItems(IReadOnlyList<DockItem> items, FrameworkElement anchor, GroupHoverStyle style)
    {
        List<FanDisplayEntry> entries = items
            .Select(c => new FanDisplayEntry(c, c.Title, IsActionButton: false))
            .ToList();

        if (entries.Count == 0)
        {
            return;
        }

        if (_onOpenFullView is not null)
        {
            entries.Add(new FanDisplayEntry(null, _fullViewLabel ?? "すべて開く", IsActionButton: true));
        }

        PopulateAndShow(entries, anchor, style);
    }

    public void ShowRecentItems(FrameworkElement anchor)
    {
        int maxPerCat = Math.Clamp(_config.RecentMaxCount, 4, 30);
        _ = Task.Run(() => RecentItemsService.GetRecentSnapshot(maxPerCat))
            .ContinueWith(t =>
            {
                if (_isClosing || t.IsFaulted || t.Result is null)
                {
                    return;
                }

                RecentSnapshot snap = t.Result;
                var merged = new List<RecentEntry>();
                merged.AddRange(snap.Files);
                merged.AddRange(snap.Servers);
                merged.AddRange(snap.Urls);
                merged.AddRange(snap.Apps);

                List<FanDisplayEntry> entries = merged
                    .OrderByDescending(r => r.LastAccessed)
                    .Take(32)
                    .Select(r => new FanDisplayEntry(r.ToDockItem(), r.Title, IsActionButton: false))
                    .ToList();

                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_isClosing || entries.Count == 0)
                    {
                        return;
                    }

                    if (_onOpenFullView is not null)
                    {
                        entries.Add(new FanDisplayEntry(null, _fullViewLabel ?? "履歴センターを開く", IsActionButton: true));
                    }

                    PopulateAndShow(entries, anchor, _config.GroupHoverStyle);
                });
            });
    }

    public void CloseSmoothly()
    {
        if (_isClosing || _isAnimatedOut)
        {
            return;
        }

        _isAnimatedOut = true;
        var fadeOut = new DoubleAnimation(RootGrid.Opacity, 0.0, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) => SafeCloseImmediate();
        RootGrid.BeginAnimation(OpacityProperty, fadeOut);
    }

    public void SafeCloseImmediate()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            Close();
        }
        catch (Exception ex)
        {
            DebugLogger.Error("HoverStackWindow.SafeCloseImmediate", ex);
        }
    }

    private void PopulateAndShow(List<FanDisplayEntry> entries, FrameworkElement anchor, GroupHoverStyle style)
    {
        double availableHeight = CalculateAvailableHeightDip(anchor);

        if (style == GroupHoverStyle.List)
        {
            BuildMacOsListView(entries, availableHeight);
        }
        else if (style == GroupHoverStyle.Grid)
        {
            BuildGridView(entries, availableHeight);
        }
        else
        {
            double stepY = _iconSize + 10.0;
            HoverStackLayout layout = HoverStackLayoutCalculator.Calculate(
                entries.Count,
                availableHeight,
                stepY,
                maxColumns: 5);

            bool labelsOnLeft = ShouldPlaceLabelsOnLeft(anchor);

            if (layout.ColumnCount == 1)
            {
                BuildCurvedFan(entries, stepY, labelsOnLeft);
            }
            else
            {
                BuildMultiColumnFan(entries, layout, labelsOnLeft);
            }
        }

        if (!IsVisible)
        {
            Show();
        }
        UpdateLayout();
        PositionNearAnchor(anchor);
        if (_closeOnDeactivate)
        {
            Activate();
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        RootGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
    }

    /// <summary>
    /// Mac OS X Stacks「リスト」風の縦長すりガラスパネルで描画するで！
    /// FANより落ち着いてて、アプリ名が読みやすく一発で選べる実用派モードや。
    /// </summary>
    private void BuildMacOsListView(List<FanDisplayEntry> entries, double availableHeight)
    {
        FanCanvas.Visibility = Visibility.Collapsed;
        FanCanvas.Children.Clear();
        ColumnsHost.Visibility = Visibility.Visible;
        ColumnsHost.Children.Clear();
        _rootIconCenterXInWindow = null;

        bool isLight = _config.Theme == DockTheme.LightGlass;
        Brush panelBg = isLight
            ? new SolidColorBrush(Color.FromArgb(238, 248, 250, 252))
            : new SolidColorBrush(Color.FromArgb(238, 22, 30, 46));
        Brush panelBorder = isLight
            ? new SolidColorBrush(Color.FromArgb(145, 148, 163, 184))
            : new SolidColorBrush(Color.FromArgb(95, 255, 255, 255));
        Brush normalFg = isLight
            ? new SolidColorBrush(Color.FromRgb(15, 23, 42))
            : new SolidColorBrush(Color.FromRgb(241, 245, 249));
        Brush hoverBg = new SolidColorBrush(Color.FromArgb(235, 37, 99, 235)); // macOS風ブルーハイライト
        Brush sepBrush = isLight
            ? new SolidColorBrush(Color.FromArgb(80, 148, 163, 184))
            : new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));

        var listStack = new StackPanel { Orientation = Orientation.Vertical };

        foreach (FanDisplayEntry entry in entries)
        {
            if (entry.IsActionButton && listStack.Children.Count > 0)
            {
                listStack.Children.Add(new Border
                {
                    Height = 1,
                    Background = sepBrush,
                    Margin = new Thickness(8, 4, 8, 4)
                });
            }

            var rowPanel = new DockPanel { LastChildFill = true };
            FrameworkElement iconEl;
            if (entry.IsActionButton)
            {
                iconEl = new TextBlock
                {
                    Text = "⊞",
                    FontSize = 15,
                    Width = 22,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = normalFg,
                    Margin = new Thickness(0, 0, 9, 0)
                };
            }
            else
            {
                var img = new Image
                {
                    Source = IconExtractor.GetIcon(entry.Item!),
                    Width = 22,
                    Height = 22,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 9, 0)
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (entry.Item!.Type == DockItemType.Url && string.IsNullOrWhiteSpace(entry.Item.CustomIconPath))
                {
                    DockItem captured = entry.Item;
                    _ = Task.Run(async () =>
                    {
                        ImageSource? fav = await IconExtractor.FetchUrlFaviconAsync(captured).ConfigureAwait(false);
                        if (fav is not null && !_isClosing)
                        {
                            _ = Dispatcher.BeginInvoke(() => { if (!_isClosing) img.Source = fav; });
                        }
                    });
                }
                iconEl = img;
            }

            var textBlock = new TextBlock
            {
                Text = entry.Title,
                FontSize = 12.5,
                FontWeight = entry.IsActionButton ? FontWeights.SemiBold : FontWeights.Medium,
                Foreground = normalFg,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            DockPanel.SetDock(iconEl, Dock.Left);
            rowPanel.Children.Add(iconEl);
            rowPanel.Children.Add(textBlock);

            var rowBorder = new Border
            {
                Child = rowPanel,
                Padding = new Thickness(9, 6, 11, 6),
                Margin = new Thickness(0, 1, 0, 1),
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            if (entry.Item is not null)
            {
                DockToolTipHelper.AttachTwoStageToolTip(rowBorder, entry.Title, entry.Item.TargetPath);
            }

            rowBorder.MouseEnter += (_, _) =>
            {
                rowBorder.Background = hoverBg;
                textBlock.Foreground = Brushes.White;
                if (iconEl is TextBlock tb) tb.Foreground = Brushes.White;
            };
            rowBorder.MouseLeave += (_, _) =>
            {
                rowBorder.Background = Brushes.Transparent;
                textBlock.Foreground = normalFg;
                if (iconEl is TextBlock tb) tb.Foreground = normalFg;
            };
            rowBorder.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (entry.IsActionButton)
                {
                    SafeCloseImmediate();
                    _onOpenFullView?.Invoke();
                }
                else if (entry.Item is not null)
                {
                    SafeCloseImmediate();
                    _onLaunchItem(entry.Item);
                }
            };

            listStack.Children.Add(rowBorder);
        }

        var scroll = new ScrollViewer
        {
            Content = listStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Clamp(availableHeight - 32.0, 180.0, 500.0)
        };

        var frame = new Border
        {
            Child = scroll,
            Width = 264,
            Background = panelBg,
            BorderBrush = panelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(6),
            Margin = new Thickness(8),
            Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = 0.42,
                Color = Colors.Black
            }
        };

        ColumnsHost.Children.Add(frame);
    }

    /// <summary>
    /// すりガラス角丸パネルの中にアイコン＋ラベルを整列させるグリッド表示やで！
    /// </summary>
    private void BuildGridView(List<FanDisplayEntry> entries, double availableHeight)
    {
        FanCanvas.Visibility = Visibility.Collapsed;
        FanCanvas.Children.Clear();
        ColumnsHost.Visibility = Visibility.Visible;
        ColumnsHost.Children.Clear();
        _rootIconCenterXInWindow = null;

        bool isLight = _config.Theme == DockTheme.LightGlass;
        Brush panelBg = isLight
            ? new SolidColorBrush(Color.FromArgb(238, 248, 250, 252))
            : new SolidColorBrush(Color.FromArgb(238, 22, 30, 46));
        Brush panelBorder = isLight
            ? new SolidColorBrush(Color.FromArgb(145, 148, 163, 184))
            : new SolidColorBrush(Color.FromArgb(95, 255, 255, 255));
        Brush normalFg = isLight
            ? new SolidColorBrush(Color.FromRgb(15, 23, 42))
            : new SolidColorBrush(Color.FromRgb(241, 245, 249));
        Brush hoverBg = isLight
            ? new SolidColorBrush(Color.FromArgb(190, 219, 234, 254))
            : new SolidColorBrush(Color.FromArgb(75, 255, 255, 255));

        int cols = Math.Clamp((int)Math.Ceiling(Math.Sqrt(entries.Count)), 2, 4);
        const double tileW = 86.0;
        var wrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Width = cols * tileW
        };

        foreach (FanDisplayEntry entry in entries)
        {
            var stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (entry.IsActionButton)
            {
                stack.Children.Add(new Border
                {
                    Width = 42,
                    Height = 42,
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(Color.FromArgb(60, 56, 189, 248)),
                    Child = new TextBlock
                    {
                        Text = "⊞",
                        FontSize = 22,
                        Foreground = normalFg,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }
            else
            {
                var img = new Image
                {
                    Source = IconExtractor.GetIcon(entry.Item!),
                    Width = 42,
                    Height = 42,
                    Stretch = Stretch.Uniform
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (entry.Item!.Type == DockItemType.Url && string.IsNullOrWhiteSpace(entry.Item.CustomIconPath))
                {
                    DockItem captured = entry.Item;
                    _ = Task.Run(async () =>
                    {
                        ImageSource? fav = await IconExtractor.FetchUrlFaviconAsync(captured).ConfigureAwait(false);
                        if (fav is not null && !_isClosing)
                        {
                            _ = Dispatcher.BeginInvoke(() => { if (!_isClosing) img.Source = fav; });
                        }
                    });
                }
                stack.Children.Add(img);
            }

            stack.Children.Add(new TextBlock
            {
                Text = entry.Title,
                Foreground = normalFg,
                FontSize = 11,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = tileW - 10,
                Margin = new Thickness(0, 5, 0, 0)
            });

            var tile = new Border
            {
                Width = tileW - 6,
                Padding = new Thickness(3, 8, 3, 8),
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = stack
            };
            if (entry.Item is not null)
            {
                DockToolTipHelper.AttachTwoStageToolTip(tile, entry.Title, entry.Item.TargetPath);
            }

            tile.MouseEnter += (_, _) => tile.Background = hoverBg;
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (entry.IsActionButton)
                {
                    SafeCloseImmediate();
                    _onOpenFullView?.Invoke();
                }
                else if (entry.Item is not null)
                {
                    SafeCloseImmediate();
                    _onLaunchItem(entry.Item);
                }
            };

            wrap.Children.Add(tile);
        }

        var scroll = new ScrollViewer
        {
            Content = wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Clamp(availableHeight - 32.0, 200.0, 460.0)
        };

        var frame = new Border
        {
            Child = scroll,
            Background = panelBg,
            BorderBrush = panelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(10),
            Margin = new Thickness(8),
            Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = 0.42,
                Color = Colors.Black
            }
        };

        ColumnsHost.Children.Add(frame);
    }

    /// <summary>
    /// 単列展開: macOS Fan 風のゆるやかな扇カーブ＋傾き＋浮遊ピルラベルで描画します。
    /// </summary>
    private void BuildCurvedFan(List<FanDisplayEntry> entries, double stepY, bool labelsOnLeft)
    {
        ColumnsHost.Visibility = Visibility.Collapsed;
        ColumnsHost.Children.Clear();
        FanCanvas.Visibility = Visibility.Visible;
        FanCanvas.Children.Clear();

        bool expandDownward = _config.Edge != DockEdge.Bottom;
        bool curveLeft = labelsOnLeft;
        int count = entries.Count;

        double rowWidth = PillMaxWidth + IconLabelGap + _iconSize + 16.0;
        double curvePad = 54.0;
        double canvasW = rowWidth + curvePad * 2.0;
        double canvasH = (count * stepY) + 34.0;

        FanCanvas.Width = canvasW;
        FanCanvas.Height = canvasH;

        // 根元アイテムの基準位置（上配置なら上端、下配置なら下端）
        double baseRowLeft = curveLeft ? (canvasW - rowWidth - 18.0) : 18.0;
        double baseRowTop = expandDownward ? 10.0 : (canvasH - stepY - 10.0);

        // 根元アイコンの中心 X 座標を記録してアンカーアイコンとピタッと縦揃えする
        double iconCenterInRow = labelsOnLeft
            ? (PillMaxWidth + IconLabelGap + _iconSize * 0.5 + 8.0)
            : (_iconSize * 0.5 + 8.0);
        _rootIconCenterXInWindow = 6.0 + baseRowLeft + iconCenterInRow;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        for (int i = 0; i < count; i++)
        {
            FanItemPose pose = HoverStackLayoutCalculator.CalculateFanItemPose(
                i, count, stepY, expandDownward, curveLeft);

            FrameworkElement rowEl = CreateFanRowElement(entries[i], labelsOnLeft, rowWidth, out ScaleTransform hoverScale);

            var rotTx = new RotateTransform(0.0);
            var entryScale = new ScaleTransform(0.72, 0.72);
            var slideTx = new TranslateTransform(0.0, 0.0);
            var txGroup = new TransformGroup();
            txGroup.Children.Add(entryScale);
            txGroup.Children.Add(hoverScale);
            txGroup.Children.Add(rotTx);
            txGroup.Children.Add(slideTx);

            rowEl.RenderTransformOrigin = labelsOnLeft ? new Point(0.85, 0.5) : new Point(0.15, 0.5);
            rowEl.RenderTransform = txGroup;
            rowEl.Opacity = 0.0;

            Canvas.SetLeft(rowEl, baseRowLeft);
            Canvas.SetTop(rowEl, baseRowTop);
            // 根元側が手前に来るように ZIndex 設定
            Panel.SetZIndex(rowEl, count - i);
            FanCanvas.Children.Add(rowEl);

            // 扇が付け根からヌルッと開くアニメーション
            TimeSpan begin = TimeSpan.FromMilliseconds(Math.Min(150, i * 16));
            TimeSpan dur = TimeSpan.FromMilliseconds(240);

            slideTx.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0.0, pose.OffsetX, dur) { BeginTime = begin, EasingFunction = ease });
            slideTx.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, pose.OffsetY, dur) { BeginTime = begin, EasingFunction = ease });
            rotTx.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0.0, pose.AngleDeg, dur) { BeginTime = begin, EasingFunction = ease });
            entryScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.72, 1.0, dur) { BeginTime = begin, EasingFunction = ease });
            entryScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.72, 1.0, dur) { BeginTime = begin, EasingFunction = ease });
            rowEl.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { BeginTime = begin, EasingFunction = ease });
        }
    }

    /// <summary>
    /// 多列展開（2列・3列…）: 大量アイテム時はピル同士が重ならないよう傾き0°の美しい浮遊列へ自動切替します。
    /// </summary>
    private void BuildMultiColumnFan(List<FanDisplayEntry> entries, HoverStackLayout layout, bool labelsOnLeft)
    {
        FanCanvas.Visibility = Visibility.Collapsed;
        FanCanvas.Children.Clear();
        ColumnsHost.Visibility = Visibility.Visible;
        ColumnsHost.Children.Clear();
        _rootIconCenterXInWindow = null;

        bool expandDownward = _config.Edge != DockEdge.Bottom;
        double compactPillW = 148.0;
        double rowWidth = compactPillW + IconLabelGap + _iconSize + 14.0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        int idx = 0;
        for (int col = 0; col < layout.ColumnCount; col++)
        {
            var colPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = col > 0 ? new Thickness(8, 0, 0, 0) : new Thickness(0),
                ClipToBounds = false
            };

            for (int r = 0; r < layout.RowsPerColumn && idx < entries.Count; r++)
            {
                FrameworkElement rowEl = CreateFanRowElement(entries[idx], labelsOnLeft, rowWidth, out ScaleTransform hoverScale, compactPillW);
                var entrySlide = new TranslateTransform(0, expandDownward ? -14.0 : 14.0);
                var entryScale = new ScaleTransform(0.84, 0.84);
                var txGroup = new TransformGroup();
                txGroup.Children.Add(entryScale);
                txGroup.Children.Add(hoverScale);
                txGroup.Children.Add(entrySlide);

                rowEl.RenderTransformOrigin = new Point(0.5, 0.5);
                rowEl.RenderTransform = txGroup;
                rowEl.Margin = new Thickness(0, 3, 0, 3);
                rowEl.Opacity = 0.0;
                colPanel.Children.Add(rowEl);

                TimeSpan begin = TimeSpan.FromMilliseconds(Math.Min(160, idx * 10));
                TimeSpan dur = TimeSpan.FromMilliseconds(200);
                entrySlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(expandDownward ? -14.0 : 14.0, 0.0, dur) { BeginTime = begin, EasingFunction = ease });
                entryScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.84, 1.0, dur) { BeginTime = begin, EasingFunction = ease });
                entryScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.84, 1.0, dur) { BeginTime = begin, EasingFunction = ease });
                rowEl.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160)) { BeginTime = begin, EasingFunction = ease });

                idx++;
            }

            ColumnsHost.Children.Add(colPanel);
        }
    }

    private FrameworkElement CreateFanRowElement(
        FanDisplayEntry entry,
        bool labelsOnLeft,
        double rowWidth,
        out ScaleTransform hoverScale,
        double? customPillMaxWidth = null)
    {
        double pillMaxW = customPillMaxWidth ?? PillMaxWidth;
        bool isLight = _config.Theme == DockTheme.LightGlass;

        Brush pillBg = isLight
            ? new SolidColorBrush(Color.FromArgb(228, 248, 250, 252))
            : new SolidColorBrush(Color.FromArgb(215, 24, 34, 48));
        Brush pillBorderNormal = isLight
            ? new SolidColorBrush(Color.FromArgb(145, 148, 163, 184))
            : new SolidColorBrush(Color.FromArgb(115, 226, 232, 240));
        Brush pillBorderHover = new SolidColorBrush(Color.FromRgb(56, 189, 248));
        Brush pillFg = isLight
            ? new SolidColorBrush(Color.FromRgb(15, 23, 42))
            : new SolidColorBrush(Color.FromRgb(248, 250, 252));

        var pillText = new TextBlock
        {
            Text = entry.Title,
            Foreground = pillFg,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = pillMaxW - 20.0,
            VerticalAlignment = VerticalAlignment.Center
        };

        var pillBorder = new Border
        {
            Background = pillBg,
            BorderBrush = pillBorderNormal,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = labelsOnLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Effect = new DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 2,
                Opacity = 0.36,
                Color = Colors.Black
            },
            Child = pillText
        };

        FrameworkElement iconVisual = entry.IsActionButton
            ? CreateActionCircleVisual()
            : CreateAppIconVisual(entry.Item!);

        var grid = new Grid
        {
            Width = rowWidth,
            Height = _iconSize + 6.0,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand
        };
        if (entry.Item is not null)
        {
            DockToolTipHelper.AttachTwoStageToolTip(grid, entry.Title, entry.Item.TargetPath);
        }

        if (labelsOnLeft)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pillMaxW) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconLabelGap) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_iconSize + 12.0) });

            Grid.SetColumn(pillBorder, 0);
            Grid.SetColumn(iconVisual, 2);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_iconSize + 12.0) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconLabelGap) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pillMaxW) });

            Grid.SetColumn(iconVisual, 0);
            Grid.SetColumn(pillBorder, 2);
        }

        grid.Children.Add(pillBorder);
        grid.Children.Add(iconVisual);

        hoverScale = new ScaleTransform(1.0, 1.0);
        ScaleTransform capturedHover = hoverScale;
        var hoverEase = new CubicEase { EasingMode = EasingMode.EaseOut };

        grid.MouseEnter += (_, _) =>
        {
            pillBorder.BorderBrush = pillBorderHover;
            capturedHover.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.09, TimeSpan.FromMilliseconds(110)) { EasingFunction = hoverEase });
            capturedHover.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.09, TimeSpan.FromMilliseconds(110)) { EasingFunction = hoverEase });
        };
        grid.MouseLeave += (_, _) =>
        {
            pillBorder.BorderBrush = pillBorderNormal;
            capturedHover.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(120)) { EasingFunction = hoverEase });
            capturedHover.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(120)) { EasingFunction = hoverEase });
        };

        grid.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SafeCloseImmediate();
            if (entry.IsActionButton)
            {
                _onOpenFullView?.Invoke();
            }
            else if (entry.Item is not null)
            {
                _onLaunchItem(entry.Item);
            }
        };

        return grid;
    }

    private FrameworkElement CreateAppIconVisual(DockItem item)
    {
        var img = new Image
        {
            Source = IconExtractor.GetIcon(item),
            Width = _iconSize,
            Height = _iconSize,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect
            {
                BlurRadius = 14,
                ShadowDepth = 3,
                Opacity = 0.48,
                Color = Colors.Black
            }
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        if (item.Type == DockItemType.Url && string.IsNullOrWhiteSpace(item.CustomIconPath))
        {
            _ = Task.Run(async () =>
            {
                ImageSource? fav = await IconExtractor.FetchUrlFaviconAsync(item).ConfigureAwait(false);
                if (fav is not null && !_isClosing)
                {
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        if (!_isClosing)
                        {
                            img.Source = fav;
                        }
                    });
                }
            });
        }

        return img;
    }

    private FrameworkElement CreateActionCircleVisual()
    {
        double circleSize = Math.Max(38.0, Math.Round(_iconSize * 0.88));
        var arrow = new TextBlock
        {
            Text = "↗",
            Foreground = Brushes.White,
            FontSize = Math.Max(18.0, circleSize * 0.44),
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -2, 0, 0)
        };

        return new Border
        {
            Width = circleSize,
            Height = circleSize,
            CornerRadius = new CornerRadius(circleSize / 2.0),
            Background = new SolidColorBrush(Color.FromArgb(220, 71, 95, 118)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(170, 226, 232, 240)),
            BorderThickness = new Thickness(1.4),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 3,
                Opacity = 0.45,
                Color = Colors.Black
            },
            Child = arrow
        };
    }

    private bool ShouldPlaceLabelsOnLeft(FrameworkElement anchor)
    {
        if (_config.Edge == DockEdge.Left)
        {
            return false;
        }
        if (_config.Edge == DockEdge.Right)
        {
            return true;
        }

        try
        {
            Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double sx = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
            Point pt = anchor.PointToScreen(new Point(anchor.ActualWidth / 2.0, 0));
            double centerX = pt.X / sx;
            double scrLeft = screen.WorkingArea.Left / sx;
            double scrWidth = screen.WorkingArea.Width / sx;
            return centerX > scrLeft + (scrWidth * 0.36);
        }
        catch
        {
            return true;
        }
    }

    private double CalculateAvailableHeightDip(FrameworkElement anchor)
    {
        Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double sy = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        double scrTop = screen.WorkingArea.Top / sy;
        double scrBottom = screen.WorkingArea.Bottom / sy;
        double scrHeight = Math.Max(260.0, scrBottom - scrTop);

        try
        {
            Point anchorScreen = anchor.PointToScreen(new Point(0, 0));
            double aTop = anchorScreen.Y / sy;
            double aH = anchor.ActualHeight;

            double rawAvail = _config.Edge switch
            {
                DockEdge.Top => (scrBottom - (aTop + aH)) - 56.0,
                DockEdge.Bottom => (aTop - scrTop) - 56.0,
                _ => scrHeight - 80.0
            };

            return Math.Clamp(rawAvail, 180.0, scrHeight - 60.0);
        }
        catch
        {
            return Math.Max(240.0, scrHeight * 0.78);
        }
    }

    private void PositionNearAnchor(FrameworkElement anchor)
    {
        Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        double scrLeft = screen.WorkingArea.Left / sx;
        double scrTop = screen.WorkingArea.Top / sy;
        double scrRight = screen.WorkingArea.Right / sx;
        double scrBottom = screen.WorkingArea.Bottom / sy;

        Point anchorScreen = anchor.PointToScreen(new Point(0, 0));
        double aLeft = anchorScreen.X / sx;
        double aTop = anchorScreen.Y / sy;
        double aW = anchor.ActualWidth;
        double aH = anchor.ActualHeight;
        double anchorCenterX = aLeft + (aW / 2.0);

        double w = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double h = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        double left = _rootIconCenterXInWindow.HasValue
            ? anchorCenterX - _rootIconCenterXInWindow.Value
            : aLeft + (aW - w) / 2.0;
        double top = aTop + (aH - h) / 2.0;

        switch (_config.Edge)
        {
            case DockEdge.Top:
                top = aTop + aH - 2;
                break;
            case DockEdge.Bottom:
                top = aTop - h + 2;
                break;
            case DockEdge.Left:
                left = aLeft + aW - 2;
                break;
            case DockEdge.Right:
                left = aLeft - w + 2;
                break;
        }

        Left = Math.Clamp(left, scrLeft + 4, Math.Max(scrLeft + 4, scrRight - w - 4));
        Top = Math.Clamp(top, scrTop + 4, Math.Max(scrTop + 4, scrBottom - h - 4));
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e) => PointerEntered?.Invoke();

    private void Window_MouseLeave(object sender, MouseEventArgs e) => PointerExited?.Invoke();

    private sealed record FanDisplayEntry(DockItem? Item, string Title, bool IsActionButton);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
