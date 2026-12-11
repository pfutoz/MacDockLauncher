using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using MacDockLauncher.Models;
using MacDockLauncher.Services;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace MacDockLauncher.Views;

/// <summary>
/// Mac Dock風のメインランチャーウィンドウです。
/// <para>
/// 主な役割:
/// ・画面4辺（上/下/左/右）への配置とDPIスケーリングを考慮した座標計算
/// ・画面端マウスオーバーでのスライド出現／離脱時の自動収納アニメーション
/// ・16ms補間による滑らかなMac風アイコン拡大（Magnification）
/// ・アイテム数超過時の自動縮小スケーリング＋マウスホイールスクロール回避策
/// ・外部ファイル／URLのドラッグ＆ドロップ登録、およびDock内ドラッグ並び替え
/// ・Alt+Tab一覧から隠すための Win32 WS_EX_TOOLWINDOW 拡張スタイル適用
/// </para>
/// </summary>
public partial class DockWindow : Window
{
    private const string ReorderFormat = "MacDockLauncher.ReorderItem";
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private readonly ConfigService _configService;
    private readonly Action _openSettingsAction;
    private readonly Action _exitAction;
    private readonly ScreenEdgeMonitor _edgeMonitor;
    private readonly DispatcherTimer _animTimer;
    private readonly List<DockItemVisual> _visuals = new();

    private DockConfig _config;
    private DockLayoutMetrics _layoutMetrics = new(48.0, 1.65, 1600.0, false);
    private bool _isShown;
    private bool _isAnimatingOut;
    private bool _isDraggingInternal;
    private enum DropZoneMode
    {
        None,
        InsertBefore,
        InsertAfter,
        GroupMerge
    }

    private Point _dragStartPoint;
    private DockItem? _dragCandidate;
    private Border? _dragSourceBorder;
    private Border? _dropHighlightBorder;
    private DropZoneMode _dropZoneMode = DropZoneMode.None;
    private Drawing.Point? _lastCursorPhysical;
    private DockPopupWindow? _activePopup;
    private RecentCenterWindow? _recentWindow;

    public DockWindow(
        ConfigService configService,
        DockConfig config,
        Action openSettingsAction,
        Action exitAction)
    {
        InitializeComponent();

        _configService = configService;
        _config = config;
        _openSettingsAction = openSettingsAction;
        _exitAction = exitAction;

        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) =>
        {
            if (IsVisible)
            {
                RepositionWindow();
            }
        };

        _edgeMonitor = new ScreenEdgeMonitor(
            () => _config,
            () => _isShown,
            GetDockPhysicalBounds);
        _edgeMonitor.RequestShow += ShowDock;
        _edgeMonitor.RequestHide += HideDock;
        _edgeMonitor.CursorMoved += OnGlobalCursorMoved;

        _animTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _animTimer.Tick += OnAnimationTick;

        ApplyConfig(_config, showImmediately: false);
        _edgeMonitor.Start();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // Alt+Tab に表示されないツールウィンドウ属性を設定
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
    }

    public void ShowInitialPeek()
    {
        ShowDock();
        if (!_config.AlwaysVisible)
        {
            var peekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
            peekTimer.Tick += (_, _) =>
            {
                peekTimer.Stop();
                if (!_config.AlwaysVisible && !_edgeMonitor.IsPaused && !IsMouseOver)
                {
                    HideDock();
                }
            };
            peekTimer.Start();
        }
    }

    public void SetMonitorPaused(bool paused)
    {
        _edgeMonitor.IsPaused = paused;
    }

    public void ApplyConfig(DockConfig config, bool showImmediately)
    {
        _config = config;
        ApplyTheme();
        RebuildItems();

        if (showImmediately || _config.AlwaysVisible)
        {
            ShowDock();
        }
        else if (_isShown)
        {
            UpdateLayout();
            RepositionWindow();
        }
    }

    public void ShowDock()
    {
        _isAnimatingOut = false;
        if (!IsVisible)
        {
            Visibility = Visibility.Visible;
            Show();
        }

        UpdateLayout();
        RepositionWindow();

        if (!_isShown)
        {
            _isShown = true;
            AnimateSlide(show: true);
        }

        if (!_animTimer.IsEnabled)
        {
            _animTimer.Start();
        }
    }

    public void HideDock()
    {
        if (!_isShown || _isAnimatingOut || _config.AlwaysVisible || _isDraggingInternal)
        {
            return;
        }

        _isAnimatingOut = true;
        _isShown = false;
        _lastCursorPhysical = null;
        AnimateSlide(show: false);
    }

    public void CloseCleanly()
    {
        _animTimer.Stop();
        _edgeMonitor.Dispose();
        Close();
    }

    private void ApplyTheme()
    {
        byte alpha = (byte)Math.Round(Math.Clamp(_config.BackgroundOpacity, 0.25, 0.98) * 255);
        if (_config.Theme == DockTheme.LightGlass)
        {
            DockBorder.Background = new SolidColorBrush(Color.FromArgb(alpha, 248, 250, 252));
            DockBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(120, 148, 163, 184));
        }
        else
        {
            DockBorder.Background = new SolidColorBrush(Color.FromArgb(alpha, 22, 32, 50));
            DockBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255));
        }
    }

    private void RebuildItems()
    {
        ItemsPanel.Children.Clear();
        _visuals.Clear();

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        ItemsPanel.Orientation = isHorizontal ? Orientation.Horizontal : Orientation.Vertical;

        // 対象ディスプレイの主軸幅（高さ）に基づき、画面に収まる実効アイコンサイズ＆スクロール要否を算出
        UpdateLayoutMetrics();
        ApplyScrollViewportConstraints(isHorizontal);

        if (_config.Items.Count == 0)
        {
            var hint = new TextBlock
            {
                Text = "ここにアプリ・フォルダをドロップ",
                Foreground = _config.Theme == DockTheme.LightGlass ? Brushes.DimGray : Brushes.LightGray,
                FontSize = 12,
                Margin = new Thickness(12, 8, 12, 8),
                VerticalAlignment = VerticalAlignment.Center
            };
            ItemsPanel.Children.Add(hint);
            return;
        }

        foreach (DockItem item in _config.Items)
        {
            if (item.Type == DockItemType.Separator)
            {
                UIElement sep = CreateSeparatorVisual(item, isHorizontal);
                ItemsPanel.Children.Add(sep);
                continue;
            }

            DockItemVisual visual = CreateItemVisual(item, isHorizontal);
            _visuals.Add(visual);
            ItemsPanel.Children.Add(visual.Container);
        }

        // 今のMacのDock風: 右端（下端）に区切り線＋「最近使ったファイル・サーバー」スタックを常設
        if (_config.ShowRecentStack)
        {
            if (_config.Items.Count > 0)
            {
                ItemsPanel.Children.Add(CreateStaticDivider(isHorizontal));
            }

            DockItemVisual recentVisual = CreateRecentStackVisual(isHorizontal);
            _visuals.Add(recentVisual);
            ItemsPanel.Children.Add(recentVisual.Container);
        }

        UpdateLayout();
        if (IsVisible)
        {
            RepositionWindow();
        }
    }

    private UIElement CreateStaticDivider(bool isHorizontal)
    {
        Brush sepBrush = _config.Theme == DockTheme.LightGlass
            ? new SolidColorBrush(Color.FromArgb(120, 100, 116, 139))
            : new SolidColorBrush(Color.FromArgb(110, 226, 232, 240));

        return new Rectangle
        {
            Fill = sepBrush,
            RadiusX = 1,
            RadiusY = 1,
            Width = isHorizontal ? 2 : _layoutMetrics.EffectiveIconSize * 0.72,
            Height = isHorizontal ? _layoutMetrics.EffectiveIconSize * 0.72 : 2,
            Margin = isHorizontal ? new Thickness(7, 4, 7, 4) : new Thickness(4, 7, 4, 7),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
    }

    private DockItemVisual CreateRecentStackVisual(bool isHorizontal)
    {
        double baseSize = _layoutMetrics.EffectiveIconSize;
        var dummyItem = new DockItem { Id = "__RECENT_STACK__", Type = DockItemType.Group, Title = "最近使ったファイル・サーバー" };

        var img = new Image
        {
            Source = IconExtractor.CreateRecentStackIcon(),
            Width = baseSize,
            Height = baseSize,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        var container = new Border
        {
            Child = img,
            Padding = new Thickness(4),
            Margin = isHorizontal ? new Thickness(3, 0, 3, 0) : new Thickness(0, 3, 0, 3),
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = CreateStyledToolTip("最近使ったファイル・サーバー"),
            RenderTransform = new TranslateTransform(0, 0),
            HorizontalAlignment = _config.Edge switch
            {
                DockEdge.Left => HorizontalAlignment.Left,
                DockEdge.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center
            },
            VerticalAlignment = _config.Edge switch
            {
                DockEdge.Top => VerticalAlignment.Top,
                DockEdge.Bottom => VerticalAlignment.Bottom,
                _ => VerticalAlignment.Center
            }
        };

        container.MouseLeftButtonUp += (_, _) => OpenRecentPopup(container);
        return new DockItemVisual(dummyItem, container, img, baseSize);
    }

    private UIElement CreateSeparatorVisual(DockItem item, bool isHorizontal)
    {
        Brush sepBrush = _config.Theme == DockTheme.LightGlass
            ? new SolidColorBrush(Color.FromArgb(110, 100, 116, 139))
            : new SolidColorBrush(Color.FromArgb(100, 226, 232, 240));

        var rect = new Rectangle
        {
            Fill = sepBrush,
            RadiusX = 1,
            RadiusY = 1,
            Width = isHorizontal ? 2 : _layoutMetrics.EffectiveIconSize * 0.72,
            Height = isHorizontal ? _layoutMetrics.EffectiveIconSize * 0.72 : 2,
            Margin = isHorizontal ? new Thickness(6, 4, 6, 4) : new Thickness(4, 6, 4, 6),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Tag = item,
            Cursor = Cursors.Hand
        };

        rect.ContextMenu = BuildSeparatorContextMenu(item);
        return rect;
    }

    private DockItemVisual CreateItemVisual(DockItem item, bool isHorizontal)
    {
        double baseSize = _layoutMetrics.EffectiveIconSize;
        var img = new Image
        {
            Source = IconExtractor.GetIcon(item),
            Width = baseSize,
            Height = baseSize,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        // URLアイテムはバックグラウンドでファビコンを自動取得して差し替え
        if (item.Type == DockItemType.Url && string.IsNullOrWhiteSpace(item.CustomIconPath))
        {
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                ImageSource? favicon = await IconExtractor.FetchUrlFaviconAsync(item).ConfigureAwait(false);
                if (favicon is not null)
                {
                    _ = Dispatcher.BeginInvoke(() => img.Source = favicon);
                }
            });
        }

        var container = new Border
        {
            Child = img,
            Padding = new Thickness(4),
            Margin = isHorizontal ? new Thickness(3, 0, 3, 0) : new Thickness(0, 3, 0, 3),
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Tag = item,
            ToolTip = CreateStyledToolTip(item.Title),
            RenderTransform = new TranslateTransform(0, 0),
            HorizontalAlignment = _config.Edge switch
            {
                DockEdge.Left => HorizontalAlignment.Left,
                DockEdge.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center
            },
            VerticalAlignment = _config.Edge switch
            {
                DockEdge.Top => VerticalAlignment.Top,
                DockEdge.Bottom => VerticalAlignment.Bottom,
                _ => VerticalAlignment.Center
            }
        };

        container.ContextMenu = BuildItemContextMenu(item);
        container.PreviewMouseLeftButtonDown += ItemContainer_PreviewMouseLeftButtonDown;
        container.PreviewMouseMove += ItemContainer_PreviewMouseMove;
        container.MouseLeftButtonUp += ItemContainer_MouseLeftButtonUp;
        container.DragOver += ItemContainer_DragOver;
        container.DragLeave += ItemContainer_DragLeave;
        container.Drop += ItemContainer_Drop;
        container.AllowDrop = true;

        return new DockItemVisual(item, container, img, baseSize);
    }

    private static ToolTip CreateStyledToolTip(string text)
    {
        return new ToolTip
        {
            Content = text,
            Background = new SolidColorBrush(Color.FromArgb(235, 15, 23, 42)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 5, 10, 5),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold
        };
    }

    private void OnGlobalCursorMoved(Drawing.Point cursorPhysical)
    {
        _lastCursorPhysical = cursorPhysical;
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        if (!_isShown || _visuals.Count == 0)
        {
            if (!_isShown && !_isAnimatingOut)
            {
                _animTimer.Stop();
            }
            return;
        }

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        double? localMouseAxis = null;

        if (_lastCursorPhysical.HasValue && _config.EnableMagnification)
        {
            try
            {
                Point localPt = ItemsPanel.PointFromScreen(new Point(_lastCursorPhysical.Value.X, _lastCursorPhysical.Value.Y));
                double margin = 28;
                bool insidePanel = localPt.X >= -margin && localPt.X <= ItemsPanel.ActualWidth + margin &&
                                   localPt.Y >= -margin && localPt.Y <= ItemsPanel.ActualHeight + margin;
                if (insidePanel)
                {
                    localMouseAxis = isHorizontal ? localPt.X : localPt.Y;
                }
            }
            catch
            {
                // ウィンドウ未描画タイミングは無視
            }
        }

        double[] centers = new double[_visuals.Count];
        for (int i = 0; i < _visuals.Count; i++)
        {
            Border b = _visuals[i].Container;
            Point pos = b.TranslatePoint(new Point(b.ActualWidth / 2.0, b.ActualHeight / 2.0), ItemsPanel);
            centers[i] = isHorizontal ? pos.X : pos.Y;
        }

        double[] targetSizes = MagnificationCalculator.CalculateSizes(
            centers,
            localMouseAxis,
            _layoutMetrics.EffectiveIconSize,
            _layoutMetrics.EffectiveMaxMagnification,
            _config.EnableMagnification);

        bool anyChanged = false;
        const double lerpFactor = 0.26;
        for (int i = 0; i < _visuals.Count; i++)
        {
            DockItemVisual v = _visuals[i];
            double next = v.CurrentSize + (targetSizes[i] - v.CurrentSize) * lerpFactor;
            if (Math.Abs(next - targetSizes[i]) < 0.25)
            {
                next = targetSizes[i];
            }

            if (Math.Abs(next - v.CurrentSize) >= 0.1)
            {
                v.CurrentSize = next;
                v.Image.Width = next;
                v.Image.Height = next;
                anyChanged = true;
            }
        }

        // 同期UpdateLayout()は毎フレームのレイアウト再入・フリーズ原因になるため呼ばない。
        // サイズ変化後の位置補正は WPF の SizeChanged イベントで自然に実行される。
        _ = anyChanged;
    }

    private void AnimateSlide(bool show)
    {
        double offset = Math.Max(ActualWidth, ActualHeight) + 24;
        if (offset < 80)
        {
            offset = 120;
        }

        DependencyProperty prop = _config.Edge is DockEdge.Top or DockEdge.Bottom
            ? TranslateTransform.YProperty
            : TranslateTransform.XProperty;

        double hiddenVal = _config.Edge switch
        {
            DockEdge.Top => -offset,
            DockEdge.Bottom => offset,
            DockEdge.Left => -offset,
            DockEdge.Right => offset,
            _ => -offset
        };

        var anim = new DoubleAnimation
        {
            From = show ? hiddenVal : 0,
            To = show ? 0 : hiddenVal,
            Duration = TimeSpan.FromMilliseconds(show ? 190 : 210),
            EasingFunction = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn }
        };

        if (!show)
        {
            anim.Completed += (_, _) =>
            {
                if (_isAnimatingOut)
                {
                    _isAnimatingOut = false;
                    Visibility = Visibility.Hidden;
                    ResetIconSizesImmediate();
                    _animTimer.Stop();
                }
            };
        }

        SlideTransform.BeginAnimation(TranslateTransform.XProperty, null);
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SlideTransform.X = 0;
        SlideTransform.Y = 0;
        SlideTransform.BeginAnimation(prop, anim);
    }

    private void ResetIconSizesImmediate()
    {
        double baseSize = _layoutMetrics.EffectiveIconSize;
        foreach (DockItemVisual v in _visuals)
        {
            v.CurrentSize = baseSize;
            v.Image.Width = baseSize;
            v.Image.Height = baseSize;
        }
    }

    /// <summary>
    /// 現在のディスプレイサイズとアイテム数から、画面内へ収めるための実効アイコンサイズ・スクロール要否を算出します。
    /// </summary>
    private void UpdateLayoutMetrics()
    {
        Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double scaleY = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        double screenExtent = isHorizontal
            ? screen.Bounds.Width / scaleX
            : screen.Bounds.Height / scaleY;

        int iconCount = _config.Items.Count(x => x.Type != DockItemType.Separator) + (_config.ShowRecentStack ? 1 : 0);
        int sepCount = _config.Items.Count(x => x.Type == DockItemType.Separator) + (_config.ShowRecentStack && _config.Items.Count > 0 ? 1 : 0);

        _layoutMetrics = DockLayoutCalculator.Calculate(
            screenExtent,
            iconCount,
            sepCount,
            _config.BaseIconSize,
            _config.MaxMagnification);
    }

    /// <summary>
    /// アイコンが画面端をはみ出さないよう ScrollViewer の最大幅・最大高さを画面の92%に制限します。
    /// </summary>
    private void ApplyScrollViewportConstraints(bool isHorizontal)
    {
        double maxExtent = Math.Max(200.0, _layoutMetrics.MaxContainerExtent - 40.0);
        if (isHorizontal)
        {
            DockScrollViewer.MaxWidth = maxExtent;
            DockScrollViewer.MaxHeight = double.PositiveInfinity;
        }
        else
        {
            DockScrollViewer.MaxWidth = double.PositiveInfinity;
            DockScrollViewer.MaxHeight = maxExtent;
        }
    }

    /// <summary>
    /// アイコンが大量登録されてスクロールが必要な場合、マウスホイールで横（または縦）へ滑らかにスクロールします。
    /// </summary>
    private void DockScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_layoutMetrics.NeedsScroll)
        {
            return;
        }

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        double step = -e.Delta * 0.65;
        if (isHorizontal)
        {
            DockScrollViewer.ScrollToHorizontalOffset(DockScrollViewer.HorizontalOffset + step);
        }
        else
        {
            DockScrollViewer.ScrollToVerticalOffset(DockScrollViewer.VerticalOffset + step);
        }
        e.Handled = true;
    }

    private void RepositionWindow()
    {
        Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double scaleY = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        double scrLeft = screen.Bounds.Left / scaleX;
        double scrTop = screen.Bounds.Top / scaleY;
        double scrW = screen.Bounds.Width / scaleX;
        double scrH = screen.Bounds.Height / scaleY;

        double winW = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double winH = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        const double edgeGap = -10.0; // RootGrid の影マージン(18px)を吸収して端から約8pxに配置

        switch (_config.Edge)
        {
            case DockEdge.Top:
                Left = scrLeft + (scrW - winW) / 2.0;
                Top = scrTop + edgeGap;
                break;
            case DockEdge.Bottom:
                Left = scrLeft + (scrW - winW) / 2.0;
                Top = scrTop + scrH - winH - edgeGap;
                break;
            case DockEdge.Left:
                Left = scrLeft + edgeGap;
                Top = scrTop + (scrH - winH) / 2.0;
                break;
            case DockEdge.Right:
                Left = scrLeft + scrW - winW - edgeGap;
                Top = scrTop + (scrH - winH) / 2.0;
                break;
        }
    }

    private Drawing.Rectangle GetDockPhysicalBounds()
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double scaleY = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        return new Drawing.Rectangle(
            (int)Math.Round(Left * scaleX),
            (int)Math.Round(Top * scaleY),
            (int)Math.Round(ActualWidth * scaleX),
            (int)Math.Round(ActualHeight * scaleY));
    }

    // --- クリック起動 & バウンスアニメーション ---

    private void ItemContainer_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is DockItem item)
        {
            _dragStartPoint = e.GetPosition(this);
            _dragCandidate = item;
        }
    }

    private void ItemContainer_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null || _isDraggingInternal)
        {
            return;
        }

        Point current = e.GetPosition(this);
        if (Math.Abs(current.X - _dragStartPoint.X) > 7 || Math.Abs(current.Y - _dragStartPoint.Y) > 7)
        {
            _isDraggingInternal = true;
            _edgeMonitor.IsPaused = true;
            _dragSourceBorder = sender as Border;
            if (_dragSourceBorder is not null)
            {
                // ドラッグ元のアイコンを半透明にして移動中であることを視覚化
                _dragSourceBorder.Opacity = 0.4;
            }

            try
            {
                var data = new DataObject(ReorderFormat, _dragCandidate.Id);
                DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move);
            }
            finally
            {
                ClearDropHighlight();
                if (_dragSourceBorder is not null)
                {
                    _dragSourceBorder.Opacity = 1.0;
                    _dragSourceBorder = null;
                }
                _isDraggingInternal = false;
                _dragCandidate = null;
                _edgeMonitor.IsPaused = false;
            }
        }
    }

    private void ItemContainer_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingInternal)
        {
            return;
        }

        if (sender is Border border && border.Tag is DockItem item)
        {
            _dragCandidate = null;
            if (item.Type == DockItemType.Group)
            {
                OpenGroupPopup(item, border);
                return;
            }

            PlayBounceAnimation(border);
            try
            {
                ItemLauncher.Launch(item);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"「{item.Title}」の起動に失敗しました。\n{ex.Message}",
                    "起動エラー",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }

    private void PlayBounceAnimation(Border target)
    {
        if (target.RenderTransform is not TranslateTransform tt)
        {
            return;
        }

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        double delta = _config.Edge switch
        {
            DockEdge.Top => 10,
            DockEdge.Bottom => -10,
            DockEdge.Left => 10,
            DockEdge.Right => -10,
            _ => -10
        };

        var anim = new DoubleAnimation
        {
            From = 0,
            To = delta,
            Duration = TimeSpan.FromMilliseconds(110),
            AutoReverse = true,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };

        tt.BeginAnimation(isHorizontal ? TranslateTransform.YProperty : TranslateTransform.XProperty, anim);
    }

    // --- ドラッグ＆ドロップ（外部登録 & 内部並び替え） ---

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(ReorderFormat) || e.Data.GetDataPresent(DockPopupWindow.ExtractFromGroupFormat))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
        else if (e.Data.GetDataPresent(DataFormats.FileDrop) ||
                 e.Data.GetDataPresent(DataFormats.UnicodeText) ||
                 e.Data.GetDataPresent(DataFormats.Text))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }
    }

    private void ItemContainer_DragOver(object sender, DragEventArgs e)
    {
        Window_DragOver(sender, e);

        // グループポップアップからの取り出しドラッグ中: 挿入位置のシアンラインを表示
        if (e.Data.GetDataPresent(DockPopupWindow.ExtractFromGroupFormat) &&
            sender is Border extractTargetBorder)
        {
            bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
            Point pt = e.GetPosition(extractTargetBorder);
            double extent = isHorizontal ? extractTargetBorder.ActualWidth : extractTargetBorder.ActualHeight;
            double pos = isHorizontal ? pt.X : pt.Y;
            DropZoneMode mode = (extent > 0 && pos >= extent / 2.0)
                ? DropZoneMode.InsertAfter
                : DropZoneMode.InsertBefore;
            ShowDropHighlight(extractTargetBorder, isHorizontal, mode);
            return;
        }

        // 内部ドラッグ中: 端28%は「並び替え（シアン線）」、中央44%は「グループ化（ゴールド全周枠）」として明確に区別する
        if (e.Data.GetDataPresent(ReorderFormat) && sender is Border targetBorder && targetBorder.Tag is DockItem targetItem)
        {
            string? sourceId = e.Data.GetData(ReorderFormat) as string;
            DockItem? sourceItem = string.IsNullOrEmpty(sourceId)
                ? null
                : _config.Items.FirstOrDefault(x => x.Id == sourceId);

            if (sourceItem is not null && sourceItem.Id != targetItem.Id)
            {
                bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
                Point pt = e.GetPosition(targetBorder);
                double extent = isHorizontal ? targetBorder.ActualWidth : targetBorder.ActualHeight;
                double pos = isHorizontal ? pt.X : pt.Y;
                double ratio = extent > 0 ? pos / extent : 0.5;

                // グループ同士の入れ子は防止し、通常アイテムを他アイテムまたは既存グループの中央へ重ねた場合のみグループ化モード
                bool canGroupMerge = sourceItem.Type != DockItemType.Group &&
                                     sourceItem.Type != DockItemType.Separator &&
                                     targetItem.Type != DockItemType.Separator;

                DropZoneMode mode;
                if (canGroupMerge && ratio >= 0.28 && ratio <= 0.72)
                {
                    mode = DropZoneMode.GroupMerge;
                }
                else
                {
                    mode = ratio < 0.5 ? DropZoneMode.InsertBefore : DropZoneMode.InsertAfter;
                }

                ShowDropHighlight(targetBorder, isHorizontal, mode);
            }
            else
            {
                ClearDropHighlight();
            }
        }
    }

    private void ItemContainer_DragLeave(object sender, DragEventArgs e)
    {
        if (ReferenceEquals(sender, _dropHighlightBorder))
        {
            ClearDropHighlight();
        }
    }

    private void ShowDropHighlight(Border targetBorder, bool isHorizontal, DropZoneMode mode)
    {
        if (!ReferenceEquals(_dropHighlightBorder, targetBorder))
        {
            ClearDropHighlight();
            _dropHighlightBorder = targetBorder;
        }

        _dropZoneMode = mode;

        if (mode == DropZoneMode.GroupMerge)
        {
            // グループ化: アイコン全体を包むゴールド（アンバー）の全周フォルダ枠＋淡い発光背景
            targetBorder.Background = new SolidColorBrush(Color.FromArgb(85, 251, 191, 36));
            targetBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11));
            targetBorder.BorderThickness = new Thickness(2.5);
        }
        else
        {
            // 並び替え: 挿入側の辺だけに鮮やかなシアンブルーのラインを表示
            bool insertAfter = mode == DropZoneMode.InsertAfter;
            targetBorder.Background = Brushes.Transparent;
            targetBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            targetBorder.BorderThickness = isHorizontal
                ? (insertAfter ? new Thickness(0, 0, 3.5, 0) : new Thickness(3.5, 0, 0, 0))
                : (insertAfter ? new Thickness(0, 0, 0, 3.5) : new Thickness(0, 3.5, 0, 0));
        }
    }

    private void ClearDropHighlight()
    {
        if (_dropHighlightBorder is not null)
        {
            _dropHighlightBorder.Background = Brushes.Transparent;
            _dropHighlightBorder.BorderBrush = Brushes.Transparent;
            _dropHighlightBorder.BorderThickness = new Thickness(0);
            _dropHighlightBorder = null;
        }
        _dropZoneMode = DropZoneMode.None;
    }

    private void ItemContainer_Drop(object sender, DragEventArgs e)
    {
        DropZoneMode mode = _dropZoneMode;
        ClearDropHighlight();

        // グループポップアップからDockアイコン上へのドロップ: グループから取り出して指定位置へ挿入
        if (e.Data.GetDataPresent(DockPopupWindow.ExtractFromGroupFormat) &&
            sender is FrameworkElement extractTargetFe &&
            extractTargetFe.Tag is DockItem insertAnchor)
        {
            string? payload = e.Data.GetData(DockPopupWindow.ExtractFromGroupFormat) as string;
            if (TryExtractFromGroup(payload, insertAnchor, mode == DropZoneMode.InsertAfter))
            {
                e.Effects = DragDropEffects.Move;
            }
            e.Handled = true;
            return;
        }

        if (e.Data.GetDataPresent(ReorderFormat) &&
            sender is FrameworkElement fe &&
            fe.Tag is DockItem targetItem)
        {
            string? sourceId = e.Data.GetData(ReorderFormat) as string;
            if (!string.IsNullOrEmpty(sourceId) && sourceId != targetItem.Id)
            {
                int srcIdx = _config.Items.FindIndex(x => x.Id == sourceId);
                int dstIdx = _config.Items.FindIndex(x => x.Id == targetItem.Id);
                if (srcIdx >= 0 && dstIdx >= 0)
                {
                    DockItem moved = _config.Items[srcIdx];

                    // ① 中央ゾーンへドロップ: グループ化（既存グループへ追加 または 2つをまとめて新規グループ作成）
                    if (mode == DropZoneMode.GroupMerge && moved.Type != DockItemType.Group)
                    {
                        if (targetItem.Type == DockItemType.Group)
                        {
                            _config.Items.RemoveAt(srcIdx);
                            targetItem.Children.Add(moved);
                            SaveAndRefresh();
                        }
                        else
                        {
                            // 新規グループ作成は非同期で名前入力ダイアログを開き、誤操作時もキャンセル可能にする
                            DockItem capturedMoved = moved;
                            DockItem capturedTarget = targetItem;
                            _ = Dispatcher.BeginInvoke(() => MergeIntoNewGroup(capturedMoved, capturedTarget));
                        }
                        e.Handled = true;
                        return;
                    }

                    // ② 端ゾーンへドロップ: 正確な前後位置へ並び替え
                    _config.Items.RemoveAt(srcIdx);
                    int newDst = _config.Items.FindIndex(x => x.Id == targetItem.Id);
                    int insertIdx = mode == DropZoneMode.InsertAfter ? newDst + 1 : newDst;
                    insertIdx = Math.Clamp(insertIdx, 0, _config.Items.Count);
                    _config.Items.Insert(insertIdx, moved);
                    SaveAndRefresh();
                }
            }
            e.Handled = true;
            return;
        }

        // 外部ファイル/URLをグループアイコンへ直接ドロップした場合はグループ内に追加
        if (sender is FrameworkElement targetFe &&
            targetFe.Tag is DockItem targetGroup &&
            targetGroup.Type == DockItemType.Group)
        {
            bool addedToGroup = false;
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (string file in files)
                {
                    DockItem? dropped = DropClassifier.FromFileSystemPath(file);
                    if (dropped is not null)
                    {
                        targetGroup.Children.Add(dropped);
                        addedToGroup = true;
                    }
                }
            }
            else if (e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text))
            {
                string? text = e.Data.GetData(DataFormats.UnicodeText) as string
                               ?? e.Data.GetData(DataFormats.Text) as string;
                DockItem? urlItem = DropClassifier.FromUrlText(text ?? string.Empty);
                if (urlItem is not null)
                {
                    targetGroup.Children.Add(urlItem);
                    addedToGroup = true;
                }
            }

            if (addedToGroup)
            {
                SaveAndRefresh();
                e.Handled = true;
                return;
            }
        }

        Window_Drop(sender, e);
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DockPopupWindow.ExtractFromGroupFormat))
        {
            string? payload = e.Data.GetData(DockPopupWindow.ExtractFromGroupFormat) as string;
            if (TryExtractFromGroup(payload, insertAnchor: null, insertAfter: true))
            {
                e.Effects = DragDropEffects.Move;
            }
            e.Handled = true;
            return;
        }

        if (e.Data.GetDataPresent(ReorderFormat))
        {
            e.Handled = true;
            return;
        }

        bool added = false;
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (string file in files)
                {
                    DockItem? item = DropClassifier.FromFileSystemPath(file);
                    if (item is not null)
                    {
                        _config.Items.Add(item);
                        added = true;
                    }
                }
            }
        }
        else if (e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text))
        {
            string? text = e.Data.GetData(DataFormats.UnicodeText) as string
                           ?? e.Data.GetData(DataFormats.Text) as string;
            DockItem? urlItem = DropClassifier.FromUrlText(text ?? string.Empty);
            if (urlItem is not null)
            {
                _config.Items.Add(urlItem);
                added = true;
            }
        }

        if (added)
        {
            SaveAndRefresh();
        }
        e.Handled = true;
    }

    // --- コンテキストメニュー ---

    private ContextMenu BuildItemContextMenu(DockItem item)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = false;

        if (item.Type == DockItemType.Group)
        {
            var openGrp = new MenuItem { Header = "グループを開く" };
            openGrp.Click += (_, _) =>
            {
                DockItemVisual? v = _visuals.FirstOrDefault(x => x.Item.Id == item.Id);
                if (v is not null)
                {
                    OpenGroupPopup(item, v.Container);
                }
            };
            menu.Items.Add(openGrp);

            var renameGrp = new MenuItem { Header = "グループ名を変更..." };
            renameGrp.Click += (_, _) => RenameGroup(item);
            menu.Items.Add(renameGrp);

            menu.Items.Add(new Separator());

            var delGrp = new MenuItem { Header = "グループを削除" };
            delGrp.Click += (_, _) =>
            {
                _config.Items.Remove(item);
                SaveAndRefresh();
            };
            menu.Items.Add(delGrp);
            return menu;
        }

        var openItem = new MenuItem { Header = "開く" };
        openItem.Click += (_, _) => LaunchSafely(item, forceAdmin: false);
        menu.Items.Add(openItem);

        if (item.Type == DockItemType.App)
        {
            var adminItem = new MenuItem { Header = "管理者として実行" };
            adminItem.Click += (_, _) => LaunchSafely(item, forceAdmin: true);
            menu.Items.Add(adminItem);
        }

        if (item.Type is DockItemType.App or DockItemType.Folder &&
            !item.TargetPath.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            var expItem = new MenuItem { Header = "📂 エクスプローラーで開く" };
            expItem.Click += (_, _) => OpenInExplorerSafely(item.TargetPath);
            menu.Items.Add(expItem);
        }

        menu.Items.Add(new Separator());

        var editItem = new MenuItem { Header = "編集..." };
        editItem.Click += (_, _) => EditItem(item);
        menu.Items.Add(editItem);

        // グループへ移動サブメニュー
        var moveGroupMenu = new MenuItem { Header = "グループへ移動" };
        List<DockItem> groups = _config.Items.Where(x => x.Type == DockItemType.Group).ToList();
        foreach (DockItem grp in groups)
        {
            DockItem capturedGrp = grp;
            var grpOpt = new MenuItem { Header = $"📁 {grp.Title}" };
            grpOpt.Click += (_, _) =>
            {
                _config.Items.Remove(item);
                capturedGrp.Children.Add(item);
                SaveAndRefresh();
            };
            moveGroupMenu.Items.Add(grpOpt);
        }
        if (groups.Count > 0)
        {
            moveGroupMenu.Items.Add(new Separator());
        }
        var newGrpAndMove = new MenuItem { Header = "+ 新しいグループを作成して入れる..." };
        newGrpAndMove.Click += (_, _) => CreateGroupWithInitialItem(item);
        moveGroupMenu.Items.Add(newGrpAndMove);
        menu.Items.Add(moveGroupMenu);

        var addSepItem = new MenuItem { Header = "後ろに区切り線を追加" };
        addSepItem.Click += (_, _) =>
        {
            int idx = _config.Items.IndexOf(item);
            if (idx >= 0)
            {
                _config.Items.Insert(idx + 1, new DockItem { Type = DockItemType.Separator, Title = "区切り線" });
                SaveAndRefresh();
            }
        };
        menu.Items.Add(addSepItem);

        var deleteItem = new MenuItem { Header = "Dockから削除" };
        deleteItem.Click += (_, _) =>
        {
            _config.Items.Remove(item);
            SaveAndRefresh();
        };
        menu.Items.Add(deleteItem);

        return menu;
    }

    private ContextMenu BuildSeparatorContextMenu(DockItem item)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = false;

        var del = new MenuItem { Header = "この区切り線を削除" };
        del.Click += (_, _) =>
        {
            _config.Items.Remove(item);
            SaveAndRefresh();
        };
        menu.Items.Add(del);
        return menu;
    }

    private void DockBorder_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Image)
        {
            return;
        }

        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = false;

        var edgeRoot = new MenuItem { Header = "配置位置" };
        foreach (DockEdge edge in Enum.GetValues<DockEdge>())
        {
            var edgeOpt = new MenuItem
            {
                Header = edge switch
                {
                    DockEdge.Top => "上端 (Top)",
                    DockEdge.Bottom => "下端 (Bottom)",
                    DockEdge.Left => "左端 (Left)",
                    DockEdge.Right => "右端 (Right)",
                    _ => edge.ToString()
                },
                IsChecked = _config.Edge == edge
            };
            DockEdge captured = edge;
            edgeOpt.Click += (_, _) =>
            {
                _config.Edge = captured;
                SaveAndRefresh();
            };
            edgeRoot.Items.Add(edgeOpt);
        }
        menu.Items.Add(edgeRoot);

        var pinItem = new MenuItem { Header = "常に表示（ピン留め）", IsChecked = _config.AlwaysVisible };
        pinItem.Click += (_, _) =>
        {
            _config.AlwaysVisible = !_config.AlwaysVisible;
            SaveAndRefresh();
        };
        menu.Items.Add(pinItem);

        menu.Items.Add(new Separator());

        var addUrl = new MenuItem { Header = "URLを追加..." };
        addUrl.Click += (_, _) => AddNewItem(DockItemType.Url);
        menu.Items.Add(addUrl);

        var addGroup = new MenuItem { Header = "📁 グループを追加..." };
        addGroup.Click += (_, _) => CreateGroupWithInitialItem(null);
        menu.Items.Add(addGroup);

        var addSep = new MenuItem { Header = "区切り線を追加" };
        addSep.Click += (_, _) =>
        {
            _config.Items.Add(new DockItem { Type = DockItemType.Separator, Title = "区切り線" });
            SaveAndRefresh();
        };
        menu.Items.Add(addSep);

        var toggleRecent = new MenuItem
        {
            Header = "🕒 最近使ったファイル・サーバーを表示",
            IsChecked = _config.ShowRecentStack
        };
        toggleRecent.Click += (_, _) =>
        {
            _config.ShowRecentStack = !_config.ShowRecentStack;
            SaveAndRefresh();
        };
        menu.Items.Add(toggleRecent);

        menu.Items.Add(new Separator());

        var settingsItem = new MenuItem { Header = "設定..." };
        settingsItem.Click += (_, _) => _openSettingsAction();
        menu.Items.Add(settingsItem);

        var exitItem = new MenuItem { Header = "終了" };
        exitItem.Click += (_, _) => _exitAction();
        menu.Items.Add(exitItem);

        menu.IsOpen = true;
        e.Handled = true;
    }

    private void EditItem(DockItem item)
    {
        _edgeMonitor.IsPaused = true;
        try
        {
            var dlg = new ItemEditDialog(item) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                int idx = _config.Items.IndexOf(item);
                if (idx >= 0)
                {
                    _config.Items[idx] = dlg.ResultItem;
                    IconExtractor.ClearCache();
                    SaveAndRefresh();
                }
            }
        }
        finally
        {
            _edgeMonitor.IsPaused = false;
        }
    }

    private void AddNewItem(DockItemType type)
    {
        _edgeMonitor.IsPaused = true;
        try
        {
            var dlg = new ItemEditDialog(new DockItem { Type = type }) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _config.Items.Add(dlg.ResultItem);
                SaveAndRefresh();
            }
        }
        finally
        {
            _edgeMonitor.IsPaused = false;
        }
    }

    private static void LaunchSafely(DockItem item, bool forceAdmin)
    {
        try
        {
            ItemLauncher.Launch(item, forceAdmin);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"起動に失敗しました。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void OpenInExplorerSafely(string targetPath)
    {
        try
        {
            ItemLauncher.OpenInExplorer(targetPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"エクスプローラーで開けませんでした。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenGroupPopup(DockItem groupItem, FrameworkElement anchor)
    {
        _activePopup?.SafeClose();
        _edgeMonitor.IsPaused = true;

        _activePopup = DockPopupWindow.CreateForGroup(
            _config,
            groupItem,
            onConfigMutated: SaveAndRefresh,
            onPinToDock: item =>
            {
                _config.Items.Add(item);
                SaveAndRefresh();
            });
        _activePopup.Closed += (_, _) =>
        {
            _activePopup = null;
            _edgeMonitor.IsPaused = false;
        };
        _activePopup.ShowNearAnchor(anchor);
    }

    private void OpenRecentPopup(FrameworkElement anchor)
    {
        if (_recentWindow is { IsVisible: true })
        {
            _recentWindow.LoadDataAsync();
            _recentWindow.Activate();
            return;
        }

        _recentWindow = new RecentCenterWindow(
            _config,
            onPinToDock: item =>
            {
                _config.Items.Add(item);
                SaveAndRefresh();
            });
        _recentWindow.Closed += (_, _) => _recentWindow = null;
        _recentWindow.Show();
        _recentWindow.Activate();
    }

    /// <summary>
    /// グループポップアップからドラッグされた子アイテムを元グループから取り出し、Dockルートへ挿入します。
    /// </summary>
    private bool TryExtractFromGroup(string? payload, DockItem? insertAnchor, bool insertAfter)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        string[] parts = payload.Split('|');
        if (parts.Length != 2)
        {
            return false;
        }

        DockItem? group = _config.Items.FirstOrDefault(x => x.Type == DockItemType.Group && x.Id == parts[0]);
        DockItem? child = group?.Children.FirstOrDefault(c => c.Id == parts[1]);
        if (group is null || child is null)
        {
            return false;
        }

        group.Children.Remove(child);

        if (insertAnchor is not null)
        {
            int anchorIdx = _config.Items.IndexOf(insertAnchor);
            if (anchorIdx >= 0)
            {
                int insertIdx = insertAfter ? anchorIdx + 1 : anchorIdx;
                insertIdx = Math.Clamp(insertIdx, 0, _config.Items.Count);
                _config.Items.Insert(insertIdx, child);
            }
            else
            {
                _config.Items.Add(child);
            }
        }
        else
        {
            _config.Items.Add(child);
        }

        SaveAndRefresh();
        return true;
    }

    /// <summary>
    /// 2つの通常アイコンを重ねてドロップした際に、新規グループを作成して両方をまとめます。
    /// </summary>
    private void MergeIntoNewGroup(DockItem draggedItem, DockItem targetItem)
    {
        _edgeMonitor.IsPaused = true;
        try
        {
            string? name = PromptText(
                "新しいグループを作成",
                $"「{targetItem.Title}」と「{draggedItem.Title}」をまとめるグループ名を入力してください。",
                "新しいグループ");
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            int targetIdx = _config.Items.IndexOf(targetItem);
            if (targetIdx < 0 || !_config.Items.Contains(draggedItem))
            {
                return;
            }

            var newGroup = new DockItem
            {
                Type = DockItemType.Group,
                Title = name.Trim(),
                Children = new List<DockItem> { targetItem, draggedItem }
            };

            _config.Items.Remove(draggedItem);
            int insertIdx = _config.Items.IndexOf(targetItem);
            _config.Items.Remove(targetItem);
            insertIdx = Math.Clamp(insertIdx, 0, _config.Items.Count);
            _config.Items.Insert(insertIdx, newGroup);

            SaveAndRefresh();
        }
        finally
        {
            _edgeMonitor.IsPaused = false;
        }
    }

    private void CreateGroupWithInitialItem(DockItem? initialChild)
    {
        _edgeMonitor.IsPaused = true;
        try
        {
            string? name = PromptText("新しいグループ名", "グループ名を入力してください（例：院内Web、よく使うツール）", "新しいグループ");
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var group = new DockItem
            {
                Type = DockItemType.Group,
                Title = name.Trim()
            };

            if (initialChild is not null)
            {
                int idx = _config.Items.IndexOf(initialChild);
                _config.Items.Remove(initialChild);
                group.Children.Add(initialChild);
                if (idx >= 0 && idx <= _config.Items.Count)
                {
                    _config.Items.Insert(idx, group);
                }
                else
                {
                    _config.Items.Add(group);
                }
            }
            else
            {
                _config.Items.Add(group);
            }

            SaveAndRefresh();
        }
        finally
        {
            _edgeMonitor.IsPaused = false;
        }
    }

    private void RenameGroup(DockItem group)
    {
        _edgeMonitor.IsPaused = true;
        try
        {
            string? name = PromptText("グループ名の変更", "新しいグループ名を入力してください", group.Title);
            if (!string.IsNullOrWhiteSpace(name))
            {
                group.Title = name.Trim();
                SaveAndRefresh();
            }
        }
        finally
        {
            _edgeMonitor.IsPaused = false;
        }
    }

    private string? PromptText(string title, string message, string defaultText)
    {
        var win = new Window
        {
            Title = title,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            Background = new SolidColorBrush(Color.FromRgb(248, 250, 252))
        };

        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock { Text = message, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        var box = new TextBox { Text = defaultText, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 14) };
        box.SelectAll();
        stack.Children.Add(box);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "キャンセル", IsCancel = true, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        var okBtn = new Button { Content = "OK", IsDefault = true, Padding = new Thickness(16, 5, 16, 5) };
        okBtn.Click += (_, _) => { win.DialogResult = true; win.Close(); };
        btns.Children.Add(cancelBtn);
        btns.Children.Add(okBtn);
        stack.Children.Add(btns);

        win.Content = stack;
        win.Loaded += (_, _) => box.Focus();
        return win.ShowDialog() == true ? box.Text : null;
    }

    private void SaveAndRefresh()
    {
        _configService.Save(_config);
        ApplyTheme();
        RebuildItems();
    }

    private sealed class DockItemVisual
    {
        public DockItem Item { get; }
        public Border Container { get; }
        public Image Image { get; }
        public double CurrentSize { get; set; }

        public DockItemVisual(DockItem item, Border container, Image image, double baseSize)
        {
            Item = item;
            Container = container;
            Image = image;
            CurrentSize = baseSize;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}

