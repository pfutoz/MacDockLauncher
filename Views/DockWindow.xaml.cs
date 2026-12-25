using System;
using System.Collections.Generic;
using System.Diagnostics;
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
/// Mac Dock風のメインランチャーウィンドウ（このアプリの主役やで！）。
/// <para>
/// 主な仕事:
/// ・画面4辺（上/下/左/右）へのピタッと配置とDPIスケーリング対応
/// ・画面端から加速して飛び出す＆吸い込まれる気持ちええスライドアニメーション
/// ・WPF DirectXの垂直同期(VSync)に完全同期したGPU拡大アニメーション（背景バーは固定高さでアイコンだけ飛び出すで！）
/// ・アイコン増えすぎたときの自動縮小＋ホイールスクロール回避策
/// ・外部ファイル／URLのドラッグ＆ドロップ登録、シアン線(移動) vs ゴールド枠(グループ化)の3ゾーン整理
/// ・Alt+Tab一覧に邪魔に出てこんようにする Win32 WS_EX_TOOLWINDOW 設定と Ctrl+Shift+D 瞬間召喚
/// </para>
/// </summary>
public partial class DockWindow : Window
{
    private const string ReorderFormat = "MacDockLauncher.ReorderItem";
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID_TOGGLE = 0x4D44; // "MD"
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint VK_D = 0x44;

    private readonly ConfigService _configService;
    private readonly Action _openSettingsAction;
    private readonly Action _exitAction;
    private readonly ScreenEdgeMonitor _edgeMonitor;
    private readonly List<DockSlot> _slots = new();
    private readonly Stopwatch _renderClock = new();

    private DockConfig _config;
    private DockLayoutMetrics _layoutMetrics = new(48.0, 1.65, 1600.0, false);
    private double _restBarLength = 200.0;
    private double _restItemsLength = 200.0;
    private double _barThickness = 72.0;
    private double _currentMaxScale = 1.0;
    private double? _smoothedMouseAxis;
    private double _lastRenderSec;
    private bool _isRenderingHooked;
    private bool _isHotkeyRegistered;
    private HwndSource? _hwndSource;
    private bool _isShown;
    private bool _isAnimatingOut;
    private bool _isDraggingInternal;
    private bool _isPreviewMode;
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
    private DockPopupWindow? _activePopup;
    private RecentCenterWindow? _recentWindow;
    private HoverStackWindow? _hoverStackWindow;
    private readonly DispatcherTimer _hoverOpenTimer;

    /// <summary>Dock側でグループ化・並び替え・追加削除が行われた際にApp・SettingsWindowへ最新Itemsを通知するイベントやで</summary>
    public event Action<List<DockItem>>? ItemsChangedOnDock;
    private readonly DispatcherTimer _hoverCloseTimer;
    private readonly DispatcherTimer _updateCheckTimer;
    private readonly DispatcherTimer _trayClockTimer;
    private readonly DispatcherTimer _runningAppsTimer;
    private bool _isRefreshingRunningApps;
    private string? _pendingHoverKey;
    private Action? _pendingHoverAction;
    private Image? _recycleBinImage;
    private Border? _recycleBinContainer;
    private RotateTransform? _analogHourRot;
    private RotateTransform? _analogMinuteRot;
    private RotateTransform? _analogSecondRot;
    private Border? _analogClockPill;
    private TextBlock? _trayNetText;
    private TextBlock? _trayBatteryText;
    private DragRemoveBadgeWindow? _dragRemoveBadge;
    private bool _dragShouldRemoveOnDrop;
    private bool _dragWasCancelled;
    private bool _internalDragHandledByDock;
    private Drawing.Point _lastDragCursorPhysical;
    private string _updateTargetUrl = UpdateCheckService.RepoUrl;
    private bool _hasUpdateAvailable;
    private readonly Action<UpdateCheckResult>? _openUpdateDialogAction;
    private UpdateCheckResult? _latestUpdateResult;
    private string? _promptedUpdateVersion;
    private bool _isSilentUpdating;

    public DockWindow(
        ConfigService configService,
        DockConfig config,
        Action openSettingsAction,
        Action exitAction,
        Action<UpdateCheckResult>? openUpdateDialogAction = null)
    {
        InitializeComponent();

        _configService = configService;
        _config = config;
        _openSettingsAction = openSettingsAction;
        _exitAction = exitAction;
        _openUpdateDialogAction = openUpdateDialogAction;

        SourceInitialized += OnSourceInitialized;

        _edgeMonitor = new ScreenEdgeMonitor(
            () => _config,
            () => _isShown,
            GetDockPhysicalBounds);
        _edgeMonitor.RequestShow += ShowDock;
        _edgeMonitor.RequestHide += HideDock;

        ApplyConfig(_config, showImmediately: false);
        _edgeMonitor.Start();

        _hoverOpenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _hoverOpenTimer.Tick += (_, _) =>
        {
            _hoverOpenTimer.Stop();
            Action? action = _pendingHoverAction;
            _pendingHoverAction = null;
            if (!_isDraggingInternal && _isShown && !_isAnimatingOut)
            {
                action?.Invoke();
            }
        };

        _hoverCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _hoverCloseTimer.Tick += (_, _) =>
        {
            _hoverCloseTimer.Stop();
            CloseHoverStackSmoothly();
        };

        DockVersionText.Text = UpdateCheckService.GetCurrentVersionDisplay();
        _updateCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        _updateCheckTimer.Tick += (_, _) => _ = CheckGitHubUpdateAsync();
        _updateCheckTimer.Start();
        _ = System.Threading.Tasks.Task.Delay(2200).ContinueWith(_ => _ = CheckGitHubUpdateAsync());

        _trayClockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _trayClockTimer.Tick += (_, _) => RefreshSystemTrayStatus();

        _runningAppsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _runningAppsTimer.Tick += (_, _) => RefreshRunningDotsAsync();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // Alt+Tab に表示されないツールウィンドウ属性を設定
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);

        // グローバルホットキー (Ctrl+Shift+D) 用のメッセージフックを登録
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
        UpdateGlobalHotkeyRegistration();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID_TOGGLE)
        {
            handled = true;
            ToggleDockByHotkey();
        }
        return IntPtr.Zero;
    }

    private void UpdateGlobalHotkeyRegistration()
    {
        if (_hwndSource is null)
        {
            return;
        }

        IntPtr hwnd = _hwndSource.Handle;
        if (_config.EnableGlobalHotkey && !_isHotkeyRegistered)
        {
            _isHotkeyRegistered = RegisterHotKey(hwnd, HOTKEY_ID_TOGGLE, MOD_CONTROL | MOD_SHIFT, VK_D);
        }
        else if (!_config.EnableGlobalHotkey && _isHotkeyRegistered)
        {
            UnregisterHotKey(hwnd, HOTKEY_ID_TOGGLE);
            _isHotkeyRegistered = false;
        }
    }

    private void ToggleDockByHotkey()
    {
        if (_isShown && !_isAnimatingOut)
        {
            if (!_config.AlwaysVisible)
            {
                HideDock();
            }
        }
        else
        {
            ShowDock();
        }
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

    public void SetPreviewMode(bool enabled)
    {
        _isPreviewMode = enabled;
        _edgeMonitor.IsPaused = enabled;
        if (enabled)
        {
            ShowDock();
        }
    }

    public void ApplyPreviewConfig(DockConfig previewConfig, bool visualOnly = false)
    {
        _config = previewConfig;
        ApplyTheme();
        if (!visualOnly)
        {
            RebuildItems();
        }
        ShowDock();
    }

    public void ApplyConfig(DockConfig config, bool showImmediately)
    {
        _config = config;
        ApplyTheme();
        RebuildItems();
        UpdateGlobalHotkeyRegistration();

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

        StartVSyncRendering();
        RefreshRecycleBinIconAsync();
        RefreshRunningDotsAsync();
        _runningAppsTimer.Start();
        if (_config.ShowSystemTray)
        {
            RefreshSystemTrayStatus();
            _trayClockTimer.Start();
        }
    }

    public void HideDock()
    {
        if (!_isShown || _isAnimatingOut || _config.AlwaysVisible || _isDraggingInternal || _isPreviewMode || _hoverStackWindow is { IsVisible: true })
        {
            return;
        }

        _trayClockTimer.Stop();
        _runningAppsTimer.Stop();

        _isAnimatingOut = true;
        _isShown = false;
        _smoothedMouseAxis = null;
        AnimateSlide(show: false);
    }

    public void CloseCleanly()
    {
        if (_isHotkeyRegistered && _hwndSource is not null)
        {
            UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID_TOGGLE);
            _isHotkeyRegistered = false;
        }
        _hwndSource?.RemoveHook(WndProc);
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _updateCheckTimer.Stop();
        _trayClockTimer.Stop();
        _runningAppsTimer.Stop();
        CloseHoverStackImmediate();
        HideDragRemoveBadge();
        StopVSyncRendering();
        _edgeMonitor.Dispose();
        Close();
    }

    private void StartVSyncRendering()
    {
        if (_isRenderingHooked)
        {
            return;
        }
        _renderClock.Restart();
        _lastRenderSec = 0.0;
        CompositionTarget.Rendering += OnCompositionTargetRendering;
        _isRenderingHooked = true;
    }

    private void StopVSyncRendering()
    {
        if (!_isRenderingHooked)
        {
            return;
        }
        CompositionTarget.Rendering -= OnCompositionTargetRendering;
        _renderClock.Stop();
        _isRenderingHooked = false;
    }

    private void ApplyTheme()
    {
        DockBorder.Background = DockThemePalette.GetDockBackground(_config.Theme, _config.BackgroundOpacity);
        DockBorder.BorderBrush = DockThemePalette.GetDockBorderBrush(_config.Theme);

        if (_config.Theme == DockTheme.LightGlass)
        {
            DockSettingsGear.Foreground = new SolidColorBrush(Color.FromArgb(175, 71, 85, 105));
            if (!_hasUpdateAvailable)
            {
                DockVersionText.Foreground = new SolidColorBrush(Color.FromArgb(145, 71, 85, 105));
            }
        }
        else
        {
            DockSettingsGear.Foreground = new SolidColorBrush(Color.FromArgb(195, 241, 245, 249));
            if (!_hasUpdateAvailable)
            {
                DockVersionText.Foreground = new SolidColorBrush(Color.FromArgb(175, 241, 245, 249));
            }
        }
    }

    private void RebuildItems()
    {
        ItemsPanel.Children.Clear();
        _slots.Clear();
        _recycleBinImage = null;
        _recycleBinContainer = null;
        _analogHourRot = null;
        _analogMinuteRot = null;
        _analogSecondRot = null;
        _analogClockPill = null;
        _trayNetText = null;
        _trayBatteryText = null;

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        ItemsPanel.Orientation = isHorizontal ? Orientation.Horizontal : Orientation.Vertical;

        // 対象ディスプレイの主軸幅（高さ）に基づき、画面に収まる実効アイコンサイズ＆スクロール要否を算出
        UpdateLayoutMetrics();
        ApplyTwoLayerLayoutAlignment(isHorizontal);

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
            ConfigureFixedCanvasWindow(isHorizontal, restItemsLength: 220.0);
            return;
        }

        // 一番左（縦配置時は一番上）: Windows スタートボタン
        if (_config.ShowStartButton)
        {
            DockSlot startSlot = CreateStartButtonSlot(isHorizontal);
            _slots.Add(startSlot);
            ItemsPanel.Children.Add(startSlot.Element);

            if (_config.Items.Count > 0 || _config.ShowWindowsSettings || _config.ShowRecycleBin || _config.ShowRecentStack || _config.ShowSystemTray)
            {
                DockSlot startDiv = CreateStaticDividerSlot(isHorizontal);
                _slots.Add(startDiv);
                ItemsPanel.Children.Add(startDiv.Element);
            }
        }

        foreach (DockItem item in _config.Items)
        {
            if (item.Type == DockItemType.Separator)
            {
                DockSlot sepSlot = CreateSeparatorSlot(item, isHorizontal);
                _slots.Add(sepSlot);
                ItemsPanel.Children.Add(sepSlot.Element);
                continue;
            }

            DockSlot iconSlot = CreateItemSlot(item, isHorizontal);
            _slots.Add(iconSlot);
            ItemsPanel.Children.Add(iconSlot.Element);
        }

        // 今のMacのDock風: 右端（下端）に区切り線＋「Windowsの設定（右から3番目）」＋「ごみ箱（右から2番目）」＋「最近使った項目（一番右）」を常設
        if (_config.ShowWindowsSettings || _config.ShowRecycleBin || _config.ShowRecentStack)
        {
            if (_config.Items.Count > 0)
            {
                DockSlot divSlot = CreateStaticDividerSlot(isHorizontal);
                _slots.Add(divSlot);
                ItemsPanel.Children.Add(divSlot.Element);
            }

            if (_config.ShowWindowsSettings)
            {
                DockSlot winSetSlot = CreateWindowsSettingsSlot(isHorizontal);
                _slots.Add(winSetSlot);
                ItemsPanel.Children.Add(winSetSlot.Element);
            }

            if (_config.ShowRecycleBin)
            {
                DockSlot binSlot = CreateRecycleBinSlot(isHorizontal);
                _slots.Add(binSlot);
                ItemsPanel.Children.Add(binSlot.Element);
            }

            if (_config.ShowRecentStack)
            {
                DockSlot recentSlot = CreateRecentStackSlot(isHorizontal);
                _slots.Add(recentSlot);
                ItemsPanel.Children.Add(recentSlot.Element);
            }
        }

        // 一番右（縦配置時は一番下）: Windows 通知領域・システムトレイ（隠れトレイ▲ / ネットワーク・バッテリー / 時計・日付）
        if (_config.ShowSystemTray)
        {
            if (_slots.Count > 0)
            {
                DockSlot trayDiv = CreateStaticDividerSlot(isHorizontal);
                _slots.Add(trayDiv);
                ItemsPanel.Children.Add(trayDiv.Element);
            }

            DockSlot traySlot = CreateSystemTraySlot(isHorizontal);
            _slots.Add(traySlot);
            ItemsPanel.Children.Add(traySlot.Element);
        }

        // 未拡大時の静止中心座標(RestCenter)と全体長を事前計算（フィードバック発振ゼロの要）
        double cursor = 0.0;
        foreach (DockSlot slot in _slots)
        {
            slot.RestCenter = cursor + slot.BaseSlotLength * 0.5;
            cursor += slot.BaseSlotLength;
        }

        ConfigureFixedCanvasWindow(isHorizontal, restItemsLength: cursor);
        UpdateLayout();
        if (IsVisible)
        {
            RepositionWindow();
        }
    }

    /// <summary>
    /// 2層構造（固定背景バー＋前面アイコン層）の配置アライメントを辺ごとに設定します。
    /// 背景バーの高さ（左右配置時は幅）は基本アイコンサイズ分で完全固定し、アイコンだけが飛び出します。
    /// </summary>
    private void ApplyTwoLayerLayoutAlignment(bool isHorizontal)
    {
        double baseSize = _layoutMetrics.EffectiveIconSize;
        _barThickness = baseSize + 24.0;
        const double iconInsetFromEdge = 8.0;

        switch (_config.Edge)
        {
            case DockEdge.Top:
                DockBorder.HorizontalAlignment = HorizontalAlignment.Center;
                DockBorder.VerticalAlignment = VerticalAlignment.Top;
                DockCornerOverlay.HorizontalAlignment = HorizontalAlignment.Center;
                DockCornerOverlay.VerticalAlignment = VerticalAlignment.Top;
                ItemsPanel.HorizontalAlignment = HorizontalAlignment.Center;
                ItemsPanel.VerticalAlignment = VerticalAlignment.Top;
                ItemsPanel.Margin = new Thickness(0, iconInsetFromEdge, 0, 0);
                break;
            case DockEdge.Bottom:
                DockBorder.HorizontalAlignment = HorizontalAlignment.Center;
                DockBorder.VerticalAlignment = VerticalAlignment.Bottom;
                DockCornerOverlay.HorizontalAlignment = HorizontalAlignment.Center;
                DockCornerOverlay.VerticalAlignment = VerticalAlignment.Bottom;
                ItemsPanel.HorizontalAlignment = HorizontalAlignment.Center;
                ItemsPanel.VerticalAlignment = VerticalAlignment.Bottom;
                ItemsPanel.Margin = new Thickness(0, 0, 0, iconInsetFromEdge);
                break;
            case DockEdge.Left:
                DockBorder.HorizontalAlignment = HorizontalAlignment.Left;
                DockBorder.VerticalAlignment = VerticalAlignment.Center;
                DockCornerOverlay.HorizontalAlignment = HorizontalAlignment.Left;
                DockCornerOverlay.VerticalAlignment = VerticalAlignment.Center;
                ItemsPanel.HorizontalAlignment = HorizontalAlignment.Left;
                ItemsPanel.VerticalAlignment = VerticalAlignment.Center;
                ItemsPanel.Margin = new Thickness(iconInsetFromEdge, 0, 0, 0);
                break;
            case DockEdge.Right:
                DockBorder.HorizontalAlignment = HorizontalAlignment.Right;
                DockBorder.VerticalAlignment = VerticalAlignment.Center;
                DockCornerOverlay.HorizontalAlignment = HorizontalAlignment.Right;
                DockCornerOverlay.VerticalAlignment = VerticalAlignment.Center;
                ItemsPanel.HorizontalAlignment = HorizontalAlignment.Right;
                ItemsPanel.VerticalAlignment = VerticalAlignment.Center;
                ItemsPanel.Margin = new Thickness(0, 0, iconInsetFromEdge, 0);
                break;
        }

        ScrollOffsetTransform.X = 0;
        ScrollOffsetTransform.Y = 0;
        _ = isHorizontal;
    }

    /// <summary>
    /// 拡大オーバーハング分を事前確保した固定ウィンドウサイズと背景バー静止サイズを設定します。
    /// アニメーション中にOSウィンドウサイズを変えないことでDWMテクスチャ再確保とガビガビを根絶します。
    /// </summary>
    private void ConfigureFixedCanvasWindow(bool isHorizontal, double restItemsLength)
    {
        _restItemsLength = restItemsLength;
        double baseSize = _layoutMetrics.EffectiveIconSize;
        double maxMag = _config.EnableMagnification ? _layoutMetrics.EffectiveMaxMagnification : 1.0;
        double maxIconSize = (baseSize + 8.0) * maxMag;

        // 背景バーの静止サイズ（交差軸は常に _barThickness で完全固定）
        const double barSidePadding = 24.0;
        double barLen = Math.Min(_layoutMetrics.MaxContainerExtent, restItemsLength + barSidePadding);
        _restBarLength = Math.Max(120.0, barLen);

        DockBarScale.ScaleX = 1.0;
        DockBarScale.ScaleY = 1.0;
        DockOverlayScale.ScaleX = 1.0;
        DockOverlayScale.ScaleY = 1.0;

        if (isHorizontal)
        {
            DockBorder.Width = _restBarLength;
            DockBorder.Height = _barThickness;
            DockCornerOverlay.Width = _restBarLength;
            DockCornerOverlay.Height = _barThickness;
        }
        else
        {
            DockBorder.Width = _barThickness;
            DockBorder.Height = _restBarLength;
            DockCornerOverlay.Width = _barThickness;
            DockCornerOverlay.Height = _restBarLength;
        }

        // 拡大時にアイコンがバーの外側へ完全に飛び出せる十分な固定透明キャンバスを確保
        Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double scaleY = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;
        double screenMain = isHorizontal ? screen.Bounds.Width / scaleX : screen.Bounds.Height / scaleY;

        double expandMargin = _config.EnableMagnification ? Math.Max(96.0, (maxMag - 1.0) * baseSize * 3.4) : 40.0;
        double fixedMain = Math.Min(screenMain, _restBarLength + expandMargin + 36.0);
        // RootGrid Margin(18*2=36) + iconInset(8) + 最大拡大アイコン + 余裕(24)
        double fixedCross = Math.Ceiling(Math.Max(_barThickness, maxIconSize + 32.0) + 44.0);

        if (isHorizontal)
        {
            Width = Math.Ceiling(fixedMain);
            Height = fixedCross;
        }
        else
        {
            Width = fixedCross;
            Height = Math.Ceiling(fixedMain);
        }
    }

    private Point GetEdgeTransformOrigin() => _config.Edge switch
    {
        DockEdge.Top => new Point(0.5, 0.0),
        DockEdge.Bottom => new Point(0.5, 1.0),
        DockEdge.Left => new Point(0.0, 0.5),
        DockEdge.Right => new Point(1.0, 0.5),
        _ => new Point(0.5, 0.5)
    };

    private DockSlot CreateStaticDividerSlot(bool isHorizontal)
    {
        Brush sepBrush = _config.Theme == DockTheme.LightGlass
            ? new SolidColorBrush(Color.FromArgb(120, 100, 116, 139))
            : new SolidColorBrush(Color.FromArgb(110, 226, 232, 240));

        var offsetTx = new TranslateTransform(0, 0);
        var rect = new Rectangle
        {
            Fill = sepBrush,
            RadiusX = 1,
            RadiusY = 1,
            Width = isHorizontal ? 2 : _layoutMetrics.EffectiveIconSize * 0.72,
            Height = isHorizontal ? _layoutMetrics.EffectiveIconSize * 0.72 : 2,
            Margin = isHorizontal ? new Thickness(7, 4, 7, 4) : new Thickness(4, 7, 4, 7),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            RenderTransform = offsetTx
        };

        return new DockSlot(null, rect, isIcon: false, baseSlotLength: 16.0, new ScaleTransform(1, 1), offsetTx, new TranslateTransform(0, 0));
    }

    private DockSlot CreateRecentStackSlot(bool isHorizontal)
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

        var scaleTx = new ScaleTransform(1.0, 1.0);
        var offsetTx = new TranslateTransform(0, 0);
        var bounceTx = new TranslateTransform(0, 0);
        var txGroup = new TransformGroup();
        txGroup.Children.Add(scaleTx);
        txGroup.Children.Add(offsetTx);
        txGroup.Children.Add(bounceTx);

        var container = new Border
        {
            Child = img,
            Padding = new Thickness(4),
            Margin = isHorizontal ? new Thickness(3, 0, 3, 0) : new Thickness(0, 3, 0, 3),
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = CreateStyledToolTip("最近使ったファイル・サーバー"),
            RenderTransformOrigin = GetEdgeTransformOrigin(),
            RenderTransform = txGroup,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        container.ContextMenu = BuildRecentStackContextMenu(container);
        container.MouseEnter += (_, _) => ScheduleHoverStackOpen("__RECENT_STACK__", () => OpenRecentHoverStack(container));
        container.MouseLeave += (_, _) => ScheduleHoverStackClose();
        container.MouseLeftButtonUp += (_, _) =>
        {
            CloseHoverStackImmediate();
            OpenRecentPopup(container);
        };
        return new DockSlot(dummyItem, container, isIcon: true, baseSlotLength: baseSize + 14.0, scaleTx, offsetTx, bounceTx);
    }

    private ContextMenu BuildRecentStackContextMenu(FrameworkElement anchor)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = _isPreviewMode;

        var openRecent = new MenuItem { Header = "🕒 最近使った項目を開く" };
        openRecent.Click += (_, _) =>
        {
            CloseHoverStackImmediate();
            OpenRecentPopup(anchor);
        };
        menu.Items.Add(openRecent);

        menu.Items.Add(new Separator());

        var hideRecent = new MenuItem { Header = "👁️ Dockから履歴アイコンを非表示" };
        hideRecent.Click += (_, _) =>
        {
            CloseHoverStackImmediate();
            _config.ShowRecentStack = false;
            SaveAndRefresh();
        };
        menu.Items.Add(hideRecent);

        var openSettings = new MenuItem { Header = "⚙️ Dockの設定..." };
        openSettings.Click += (_, _) => _openSettingsAction();
        menu.Items.Add(openSettings);

        return menu;
    }

    private DockSlot CreateStartButtonSlot(bool isHorizontal)
    {
        double baseSize = _layoutMetrics.EffectiveIconSize;
        var dummyItem = new DockItem { Id = "__START_BUTTON__", Type = DockItemType.App, Title = "スタート" };

        var img = new Image
        {
            Source = IconExtractor.CreateStartButtonIcon(),
            Width = baseSize,
            Height = baseSize,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        var scaleTx = new ScaleTransform(1.0, 1.0);
        var offsetTx = new TranslateTransform(0, 0);
        var bounceTx = new TranslateTransform(0, 0);
        var txGroup = new TransformGroup();
        txGroup.Children.Add(scaleTx);
        txGroup.Children.Add(offsetTx);
        txGroup.Children.Add(bounceTx);

        var container = new Border
        {
            Child = img,
            Padding = new Thickness(4),
            Margin = isHorizontal ? new Thickness(3, 0, 3, 0) : new Thickness(0, 3, 0, 3),
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = CreateStyledToolTip("スタート（左クリックでスタートメニュー / 右クリックで電源・管理メニュー）"),
            RenderTransformOrigin = GetEdgeTransformOrigin(),
            RenderTransform = txGroup,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        container.ContextMenu = BuildStartButtonContextMenu();
        container.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseHoverStackImmediate();
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && container.ContextMenu is not null)
            {
                container.ContextMenu.PlacementTarget = container;
                container.ContextMenu.IsOpen = true;
                return;
            }

            SystemTrayStatusService.OpenStartMenu();
        };

        return new DockSlot(dummyItem, container, isIcon: true, baseSlotLength: baseSize + 14.0, scaleTx, offsetTx, bounceTx);
    }

    private ContextMenu BuildStartButtonContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = _isPreviewMode;

        var openStart = new MenuItem { Header = "🪟 スタートメニューを開く" };
        openStart.Click += (_, _) => SystemTrayStatusService.OpenStartMenu();
        menu.Items.Add(openStart);

        var openWinX = new MenuItem { Header = "⚡ クイックリンク (Win + X)" };
        openWinX.Click += (_, _) => SystemTrayStatusService.OpenPowerUserMenu();
        menu.Items.Add(openWinX);

        var openSearch = new MenuItem { Header = "🔍 Windows 検索 (Win + S)" };
        openSearch.Click += (_, _) => SystemTrayStatusService.OpenWindowsSearch();
        menu.Items.Add(openSearch);

        menu.Items.Add(new Separator());

        var taskMgr = new MenuItem { Header = "📊 タスクマネージャー" };
        taskMgr.Click += (_, _) => LaunchSafely(new DockItem { Type = DockItemType.App, Title = "タスクマネージャー", TargetPath = "taskmgr.exe" }, forceAdmin: false);
        menu.Items.Add(taskMgr);

        var terminal = new MenuItem { Header = "💻 ターミナル / PowerShell" };
        terminal.Click += (_, _) => LaunchSafely(new DockItem { Type = DockItemType.App, Title = "PowerShell", TargetPath = "powershell.exe" }, forceAdmin: false);
        menu.Items.Add(terminal);

        var lockPc = new MenuItem { Header = "🔒 PC をロック" };
        lockPc.Click += (_, _) => SystemTrayStatusService.LockPC();
        menu.Items.Add(lockPc);

        menu.Items.Add(new Separator());

        var hideStart = new MenuItem { Header = "👁️ Dockからスタートボタンを非表示" };
        hideStart.Click += (_, _) =>
        {
            _config.ShowStartButton = false;
            SaveAndRefresh();
        };
        menu.Items.Add(hideStart);

        var openSettings = new MenuItem { Header = "⚙️ Dockの設定..." };
        openSettings.Click += (_, _) => _openSettingsAction();
        menu.Items.Add(openSettings);

        return menu;
    }

    private DockSlot CreateSystemTraySlot(bool isHorizontal)
    {
        bool isLight = _config.Theme == DockTheme.LightGlass;
        Brush fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
        Brush subFg = isLight ? new SolidColorBrush(Color.FromRgb(71, 85, 105)) : new SolidColorBrush(Color.FromRgb(203, 213, 225));
        Brush pillHover = isLight ? new SolidColorBrush(Color.FromArgb(140, 203, 213, 225)) : new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));

        SystemTraySnapshot snap = SystemTrayStatusService.GetSnapshot();

        var chevronBtn = CreateTrayMiniPill(
            new TextBlock { Text = "▲", Foreground = subFg, FontSize = 10, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center },
            "隠れているインジケーター（システムトレイ）を開く (Win + B)",
            pillHover,
            SystemTrayStatusService.FocusSystemTray);

        _trayNetText = new TextBlock
        {
            Text = snap.IsNetworkConnected ? "📶" : "🚫",
            Foreground = fg,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        _trayBatteryText = new TextBlock
        {
            Text = snap.BatteryText,
            Foreground = fg,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = snap.HasBattery ? Visibility.Visible : Visibility.Collapsed
        };

        var statusStack = new StackPanel
        {
            Orientation = isHorizontal ? Orientation.Horizontal : Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        statusStack.Children.Add(_trayNetText);
        statusStack.Children.Add(_trayBatteryText);

        var quickSettingsBtn = CreateTrayMiniPill(
            statusStack,
            "クイック設定を開く（音量・Wi-Fi・Bluetooth）(Win + A)",
            pillHover,
            SystemTrayStatusService.OpenQuickSettings);

        // 3. リアルタイム描画アナログ時計（クリックで通知センター＆カレンダー Win+N）
        double dialSize = Math.Clamp(_layoutMetrics.EffectiveIconSize * 0.92, 32.0, 54.0);
        UIElement analogClock = CreateAnalogClockFace(dialSize, isLight);
        _analogClockPill = CreateTrayMiniPill(
            analogClock,
            $"{snap.ClockText}  {snap.DateText}\nクリックで通知センター・カレンダーを開く (Win + N)",
            pillHover,
            SystemTrayStatusService.OpenNotificationCenter);
        _analogClockPill.Padding = new Thickness(3);

        var host = new StackPanel
        {
            Orientation = isHorizontal ? Orientation.Horizontal : Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        host.Children.Add(chevronBtn);
        host.Children.Add(quickSettingsBtn);
        host.Children.Add(_analogClockPill);

        var offsetTx = new TranslateTransform(0, 0);
        var container = new Border
        {
            Child = host,
            Padding = isHorizontal ? new Thickness(4, 2, 6, 2) : new Thickness(2, 4, 2, 4),
            Margin = isHorizontal ? new Thickness(2, 0, 4, 0) : new Thickness(0, 2, 0, 4),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            RenderTransform = offsetTx,
            ContextMenu = BuildSystemTrayContextMenu()
        };

        RefreshSystemTrayStatus();

        double slotLength = isHorizontal
            ? (snap.HasBattery ? dialSize + 106.0 : dialSize + 66.0)
            : (snap.HasBattery ? dialSize + 64.0 : dialSize + 48.0);

        return new DockSlot(null, container, isIcon: false, baseSlotLength: slotLength, new ScaleTransform(1, 1), offsetTx, new TranslateTransform(0, 0));
    }

    private UIElement CreateAnalogClockFace(double size, bool isLight)
    {
        double c = size / 2.0;
        double r = c - 1.5;

        Brush dialBg = isLight
            ? new SolidColorBrush(Color.FromArgb(245, 255, 255, 255))
            : new SolidColorBrush(Color.FromArgb(240, 15, 23, 42));
        Brush bezelBrush = isLight
            ? new SolidColorBrush(Color.FromArgb(190, 71, 85, 105))
            : new SolidColorBrush(Color.FromArgb(190, 148, 163, 184));
        Brush majorTickBrush = isLight
            ? new SolidColorBrush(Color.FromRgb(15, 23, 42))
            : new SolidColorBrush(Color.FromRgb(241, 245, 249));
        Brush minorTickBrush = isLight
            ? new SolidColorBrush(Color.FromArgb(130, 71, 85, 105))
            : new SolidColorBrush(Color.FromArgb(130, 148, 163, 184));
        Brush handBrush = isLight
            ? new SolidColorBrush(Color.FromRgb(15, 23, 42))
            : Brushes.White;
        Brush secondBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));

        var canvas = new Canvas
        {
            Width = size,
            Height = size,
            SnapsToDevicePixels = false
        };

        // 文字盤ベース
        var dial = new Ellipse
        {
            Width = size - 2,
            Height = size - 2,
            Fill = dialBg,
            Stroke = bezelBrush,
            StrokeThickness = 1.5
        };
        Canvas.SetLeft(dial, 1);
        Canvas.SetTop(dial, 1);
        canvas.Children.Add(dial);

        // 12時間分の目盛り（12・3・6・9時は太め）
        for (int i = 0; i < 12; i++)
        {
            bool isQuarter = (i % 3) == 0;
            double tickLen = isQuarter ? Math.Max(3.2, r * 0.22) : Math.Max(1.8, r * 0.12);
            var tick = new Line
            {
                X1 = c,
                Y1 = c - r + 2.2,
                X2 = c,
                Y2 = c - r + 2.2 + tickLen,
                Stroke = isQuarter ? majorTickBrush : minorTickBrush,
                StrokeThickness = isQuarter ? 1.6 : 0.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                RenderTransform = new RotateTransform(i * 30.0, c, c)
            };
            canvas.Children.Add(tick);
        }

        // 時針
        _analogHourRot = new RotateTransform(0, c, c);
        var hourHand = new Line
        {
            X1 = c,
            Y1 = c + r * 0.12,
            X2 = c,
            Y2 = c - r * 0.48,
            Stroke = handBrush,
            StrokeThickness = Math.Max(2.0, size * 0.062),
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = _analogHourRot
        };
        canvas.Children.Add(hourHand);

        // 分針
        _analogMinuteRot = new RotateTransform(0, c, c);
        var minuteHand = new Line
        {
            X1 = c,
            Y1 = c + r * 0.14,
            X2 = c,
            Y2 = c - r * 0.70,
            Stroke = handBrush,
            StrokeThickness = Math.Max(1.5, size * 0.044),
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = _analogMinuteRot
        };
        canvas.Children.Add(minuteHand);

        // 赤い秒針（スイス時計・macOS Clock風）
        _analogSecondRot = new RotateTransform(0, c, c);
        var secondHand = new Line
        {
            X1 = c,
            Y1 = c + r * 0.22,
            X2 = c,
            Y2 = c - r * 0.76,
            Stroke = secondBrush,
            StrokeThickness = 1.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = _analogSecondRot
        };
        canvas.Children.Add(secondHand);

        // 中心ピン
        double pin = Math.Max(3.0, size * 0.09);
        var centerPin = new Ellipse
        {
            Width = pin,
            Height = pin,
            Fill = secondBrush
        };
        Canvas.SetLeft(centerPin, c - pin / 2.0);
        Canvas.SetTop(centerPin, c - pin / 2.0);
        canvas.Children.Add(centerPin);

        return canvas;
    }

    private static Border CreateTrayMiniPill(UIElement child, string tooltip, Brush hoverBrush, Action onClick)
    {
        var pill = new Border
        {
            Child = child,
            Padding = new Thickness(5, 4, 5, 4),
            Margin = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = CreateStyledToolTip(tooltip)
        };
        pill.MouseEnter += (_, _) => pill.Background = hoverBrush;
        pill.MouseLeave += (_, _) => pill.Background = Brushes.Transparent;
        pill.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return pill;
    }

    private ContextMenu BuildSystemTrayContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = _isPreviewMode;

        var openNotif = new MenuItem { Header = "🔔 通知センター・カレンダー (Win + N)" };
        openNotif.Click += (_, _) => SystemTrayStatusService.OpenNotificationCenter();
        menu.Items.Add(openNotif);

        var openQuick = new MenuItem { Header = "🎛 クイック設定 (Win + A)" };
        openQuick.Click += (_, _) => SystemTrayStatusService.OpenQuickSettings();
        menu.Items.Add(openQuick);

        var openHidden = new MenuItem { Header = "▲ 隠れているインジケーター (Win + B)" };
        openHidden.Click += (_, _) => SystemTrayStatusService.FocusSystemTray();
        menu.Items.Add(openHidden);

        menu.Items.Add(new Separator());

        var dateSettings = new MenuItem { Header = "🕒 日付と時刻の設定" };
        dateSettings.Click += (_, _) => LaunchSafely(new DockItem { Type = DockItemType.App, Title = "日付と時刻", TargetPath = "ms-settings:dateandtime" }, forceAdmin: false);
        menu.Items.Add(dateSettings);

        var netSettings = new MenuItem { Header = "📶 ネットワークとインターネット" };
        netSettings.Click += (_, _) => LaunchSafely(new DockItem { Type = DockItemType.App, Title = "ネットワーク", TargetPath = "ms-settings:network-status" }, forceAdmin: false);
        menu.Items.Add(netSettings);

        var soundSettings = new MenuItem { Header = "🔊 サウンド設定" };
        soundSettings.Click += (_, _) => LaunchSafely(new DockItem { Type = DockItemType.App, Title = "サウンド", TargetPath = "ms-settings:sound" }, forceAdmin: false);
        menu.Items.Add(soundSettings);

        menu.Items.Add(new Separator());

        var hideTray = new MenuItem { Header = "👁️ Dockから通知領域・時計を非表示" };
        hideTray.Click += (_, _) =>
        {
            _config.ShowSystemTray = false;
            SaveAndRefresh();
        };
        menu.Items.Add(hideTray);

        var openSettings = new MenuItem { Header = "⚙️ Dockの設定..." };
        openSettings.Click += (_, _) => _openSettingsAction();
        menu.Items.Add(openSettings);

        return menu;
    }

    private void RefreshSystemTrayStatus()
    {
        if (!_config.ShowSystemTray)
        {
            return;
        }

        DateTime now = DateTime.Now;
        if (_analogHourRot is not null)
        {
            _analogHourRot.Angle = ((now.Hour % 12) + (now.Minute / 60.0)) * 30.0;
        }
        if (_analogMinuteRot is not null)
        {
            _analogMinuteRot.Angle = (now.Minute + (now.Second / 60.0)) * 6.0;
        }
        if (_analogSecondRot is not null)
        {
            _analogSecondRot.Angle = now.Second * 6.0;
        }

        // ネットワーク・バッテリー・ツールチップは毎5秒（または初回）更新して負荷を極小に保つ
        if (now.Second % 5 == 0 || _analogClockPill?.ToolTip is null)
        {
            SystemTraySnapshot snap = SystemTrayStatusService.GetSnapshot();
            if (_analogClockPill is not null)
            {
                _analogClockPill.ToolTip = CreateStyledToolTip($"{now:HH:mm:ss}  {snap.DateText}\nクリックで通知センター・カレンダーを開く (Win + N)");
            }
            if (_trayNetText is not null)
            {
                _trayNetText.Text = snap.IsNetworkConnected ? "📶" : "🚫";
            }
            if (_trayBatteryText is not null)
            {
                _trayBatteryText.Text = snap.BatteryText;
                _trayBatteryText.Visibility = snap.HasBattery ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    private DockSlot CreateWindowsSettingsSlot(bool isHorizontal)
    {
        double baseSize = _layoutMetrics.EffectiveIconSize;
        var dummyItem = new DockItem { Id = "__WINDOWS_SETTINGS__", Type = DockItemType.App, Title = "Windows の設定", TargetPath = "ms-settings:" };

        var img = new Image
        {
            Source = IconExtractor.CreateWindowsSettingsIcon(),
            Width = baseSize,
            Height = baseSize,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        var scaleTx = new ScaleTransform(1.0, 1.0);
        var offsetTx = new TranslateTransform(0, 0);
        var bounceTx = new TranslateTransform(0, 0);
        var txGroup = new TransformGroup();
        txGroup.Children.Add(scaleTx);
        txGroup.Children.Add(offsetTx);
        txGroup.Children.Add(bounceTx);

        var container = new Border
        {
            Child = img,
            Padding = new Thickness(4),
            Margin = isHorizontal ? new Thickness(3, 0, 3, 0) : new Thickness(0, 3, 0, 3),
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = CreateStyledToolTip("Windows の設定（左クリックでよく使う設定メニュー / 右クリックで管理ツール）"),
            RenderTransformOrigin = GetEdgeTransformOrigin(),
            RenderTransform = txGroup,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        container.ContextMenu = BuildWindowsSettingsContextMenu();
        container.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && container.ContextMenu is not null)
            {
                CloseHoverStackImmediate();
                container.ContextMenu.PlacementTarget = container;
                container.ContextMenu.IsOpen = true;
                return;
            }

            if (_hoverStackWindow is { IsVisible: true } && _hoverStackWindow.AnchorKey == "__WINDOWS_SETTINGS__")
            {
                CloseHoverStackImmediate();
                return;
            }

            OpenWindowsSettingsQuickStack(container);
        };

        return new DockSlot(dummyItem, container, isIcon: true, baseSlotLength: baseSize + 14.0, scaleTx, offsetTx, bounceTx);
    }

    private ContextMenu BuildWindowsSettingsContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = _isPreviewMode;

        void AddQuickTool(string header, string target)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => LaunchSafely(new DockItem { Type = DockItemType.App, Title = header, TargetPath = target }, forceAdmin: false);
            menu.Items.Add(mi);
        }

        AddQuickTool("⚙️ Windows 設定を開く", "ms-settings:");
        AddQuickTool("🔧 コントロールパネル", "control.exe");
        AddQuickTool("💻 デバイスマネージャー", "devmgmt.msc");
        AddQuickTool("📊 タスクマネージャー", "taskmgr.exe");

        menu.Items.Add(new Separator());

        var hideWinSet = new MenuItem { Header = "👁️ DockからWindows設定を非表示" };
        hideWinSet.Click += (_, _) =>
        {
            CloseHoverStackImmediate();
            _config.ShowWindowsSettings = false;
            SaveAndRefresh();
        };
        menu.Items.Add(hideWinSet);

        var openSettings = new MenuItem { Header = "⚙️ Dockの設定..." };
        openSettings.Click += (_, _) => _openSettingsAction();
        menu.Items.Add(openSettings);

        return menu;
    }

    private DockSlot CreateRecycleBinSlot(bool isHorizontal)
    {
        double baseSize = _layoutMetrics.EffectiveIconSize;
        var dummyItem = new DockItem { Id = "__RECYCLE_BIN__", Type = DockItemType.Folder, Title = "ごみ箱" };
        RecycleBinStatus status = RecycleBinService.QueryStatus();

        var img = new Image
        {
            Source = IconExtractor.GetRecycleBinIcon(status.IsFull),
            Width = baseSize,
            Height = baseSize,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        var scaleTx = new ScaleTransform(1.0, 1.0);
        var offsetTx = new TranslateTransform(0, 0);
        var bounceTx = new TranslateTransform(0, 0);
        var txGroup = new TransformGroup();
        txGroup.Children.Add(scaleTx);
        txGroup.Children.Add(offsetTx);
        txGroup.Children.Add(bounceTx);

        var container = new Border
        {
            Child = img,
            Padding = new Thickness(4),
            Margin = isHorizontal ? new Thickness(3, 0, 3, 0) : new Thickness(0, 3, 0, 3),
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            AllowDrop = true,
            ToolTip = CreateStyledToolTip(RecycleBinService.FormatTooltip(status)),
            RenderTransformOrigin = GetEdgeTransformOrigin(),
            RenderTransform = txGroup,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        _recycleBinImage = img;
        _recycleBinContainer = container;

        container.ContextMenu = BuildRecycleBinContextMenu();
        container.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseHoverStackImmediate();
            try
            {
                RecycleBinService.OpenRecycleBin();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"ごみ箱を開けませんでした。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        container.DragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(ReorderFormat))
            {
                e.Effects = DragDropEffects.Move;
                container.Background = new SolidColorBrush(Color.FromArgb(85, 239, 68, 68));
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        };

        container.DragLeave += (_, _) => container.Background = Brushes.Transparent;

        container.Drop += (_, e) =>
        {
            container.Background = Brushes.Transparent;
            if (e.Data.GetDataPresent(ReorderFormat))
            {
                _internalDragHandledByDock = true;
                string? sourceId = e.Data.GetData(ReorderFormat) as string;
                DockItem? removed = string.IsNullOrEmpty(sourceId)
                    ? null
                    : _config.Items.FirstOrDefault(x => x.Id == sourceId);
                if (removed is not null)
                {
                    _config.Items.Remove(removed);
                    Drawing.Point pt = ScreenEdgeMonitor.GetCursorPhysicalPosition();
                    PoofEffectWindow.PlayAtScreenPoint(pt.X, pt.Y);
                    SaveAndRefresh();
                    e.Effects = DragDropEffects.Move;
                }
                e.Handled = true;
                return;
            }

            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    RecycleBinService.MoveToRecycleBin(files, hwnd);
                    RefreshRecycleBinIconAsync();
                });
                e.Effects = DragDropEffects.Move;
            }
            e.Handled = true;
        };

        return new DockSlot(dummyItem, container, isIcon: true, baseSlotLength: baseSize + 14.0, scaleTx, offsetTx, bounceTx);
    }

    private ContextMenu BuildRecycleBinContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            _edgeMonitor.IsPaused = true;
            RefreshRecycleBinIconAsync();
            RecycleBinStatus st = RecycleBinService.QueryStatus();
            if (menu.Items.Count > 1 && menu.Items[1] is MenuItem emptyItem)
            {
                emptyItem.IsEnabled = st.IsFull;
            }
        };
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = _isPreviewMode;

        var openBin = new MenuItem { Header = "ごみ箱を開く" };
        openBin.Click += (_, _) => RecycleBinService.OpenRecycleBin();
        menu.Items.Add(openBin);

        var emptyBin = new MenuItem { Header = "🗑️ ゴミ箱を空にする..." };
        emptyBin.Click += (_, _) => EmptyRecycleBinSafely();
        menu.Items.Add(emptyBin);

        var propsBin = new MenuItem { Header = "プロパティ" };
        propsBin.Click += (_, _) => RecycleBinService.OpenProperties(new WindowInteropHelper(this).Handle);
        menu.Items.Add(propsBin);

        menu.Items.Add(new Separator());

        var hideBin = new MenuItem { Header = "Dockからごみ箱を非表示" };
        hideBin.Click += (_, _) =>
        {
            _config.ShowRecycleBin = false;
            SaveAndRefresh();
        };
        menu.Items.Add(hideBin);

        var openSettings = new MenuItem { Header = "⚙️ Dockの設定..." };
        openSettings.Click += (_, _) => _openSettingsAction();
        menu.Items.Add(openSettings);

        return menu;
    }

    private void EmptyRecycleBinSafely()
    {
        _edgeMonitor.IsPaused = true;
        try
        {
            // STA (UI) スレッド＋IntPtr.Zero で呼び出すことで Windows 標準の確認ダイアログが確実に最前面に出る
            RecycleBinService.EmptyRecycleBin(IntPtr.Zero);
        }
        finally
        {
            _edgeMonitor.IsPaused = _isPreviewMode;
            RefreshRecycleBinIconAsync();
        }
    }

    private void RefreshRecycleBinIconAsync()
    {
        if (!_config.ShowRecycleBin || _recycleBinImage is null || _recycleBinContainer is null)
        {
            return;
        }

        _ = System.Threading.Tasks.Task.Run(RecycleBinService.QueryStatus)
            .ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    return;
                }

                RecycleBinStatus status = t.Result;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_recycleBinImage is not null)
                    {
                        _recycleBinImage.Source = IconExtractor.GetRecycleBinIcon(status.IsFull);
                    }
                    if (_recycleBinContainer is not null)
                    {
                        _recycleBinContainer.ToolTip = CreateStyledToolTip(RecycleBinService.FormatTooltip(status));
                    }
                });
            });
    }

    private DockSlot CreateSeparatorSlot(DockItem item, bool isHorizontal)
    {
        Brush sepBrush = _config.Theme == DockTheme.LightGlass
            ? new SolidColorBrush(Color.FromArgb(110, 100, 116, 139))
            : new SolidColorBrush(Color.FromArgb(100, 226, 232, 240));

        var offsetTx = new TranslateTransform(0, 0);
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
            Cursor = Cursors.Hand,
            RenderTransform = offsetTx
        };

        rect.ContextMenu = BuildSeparatorContextMenu(item);
        return new DockSlot(item, rect, isIcon: false, baseSlotLength: 14.0, new ScaleTransform(1, 1), offsetTx, new TranslateTransform(0, 0));
    }

    private DockSlot CreateItemSlot(DockItem item, bool isHorizontal)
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

        var scaleTx = new ScaleTransform(1.0, 1.0);
        var offsetTx = new TranslateTransform(0, 0);
        var bounceTx = new TranslateTransform(0, 0);
        var txGroup = new TransformGroup();
        txGroup.Children.Add(scaleTx);
        txGroup.Children.Add(offsetTx);
        txGroup.Children.Add(bounceTx);

        bool isLightTheme = _config.Theme == DockTheme.LightGlass;
        var dotFill = isLightTheme
            ? new LinearGradientBrush(
                Color.FromRgb(2, 132, 199),
                Color.FromRgb(14, 165, 233),
                isHorizontal ? 0 : 90)
            : new LinearGradientBrush(
                Color.FromRgb(186, 230, 253),
                Color.FromRgb(56, 189, 248),
                isHorizontal ? 0 : 90);
        dotFill.Freeze();

        var dotBorderBrush = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255));
        dotBorderBrush.Freeze();

        var runningDot = new Border
        {
            Width = isHorizontal ? 14.0 : 5.0,
            Height = isHorizontal ? 5.0 : 14.0,
            CornerRadius = new CornerRadius(2.5),
            Background = dotFill,
            BorderBrush = dotBorderBrush,
            BorderThickness = new Thickness(0.8),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 0,
                Opacity = 0.95,
                Color = isLightTheme ? Color.FromRgb(2, 132, 199) : Color.FromRgb(56, 189, 248)
            }
        };

        switch (_config.Edge)
        {
            case DockEdge.Left:
                runningDot.HorizontalAlignment = HorizontalAlignment.Left;
                runningDot.VerticalAlignment = VerticalAlignment.Center;
                runningDot.Margin = new Thickness(-4, 0, 0, 0);
                break;
            case DockEdge.Right:
                runningDot.HorizontalAlignment = HorizontalAlignment.Right;
                runningDot.VerticalAlignment = VerticalAlignment.Center;
                runningDot.Margin = new Thickness(0, 0, -4, 0);
                break;
            default:
                runningDot.HorizontalAlignment = HorizontalAlignment.Center;
                runningDot.VerticalAlignment = VerticalAlignment.Bottom;
                runningDot.Margin = new Thickness(0, 0, 0, -4);
                break;
        }

        var iconHost = new Grid { ClipToBounds = false };
        iconHost.Children.Add(img);
        iconHost.Children.Add(runningDot);

        var container = new Border
        {
            Child = iconHost,
            Padding = new Thickness(4),
            Margin = isHorizontal ? new Thickness(3, 0, 3, 0) : new Thickness(0, 3, 0, 3),
            CornerRadius = new CornerRadius(12),
            Cursor = Cursors.Hand,
            Tag = item,
            ToolTip = CreateTwoStageToolTip(item.Title, item.TargetPath),
            RenderTransformOrigin = GetEdgeTransformOrigin(),
            RenderTransform = txGroup,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        ApplyIconSlotBackground(container, item);
        // ツールチップ表示までの待機時間を標準(400ms)の約1/3(130ms)に短縮し、長めホバーでフルパスも出るで！
        ToolTipService.SetInitialShowDelay(container, 130);
        ToolTipService.SetBetweenShowDelay(container, 60);
        ToolTipService.SetShowDuration(container, 15000);

        container.ContextMenu = BuildItemContextMenu(item);
        container.PreviewMouseLeftButtonDown += ItemContainer_PreviewMouseLeftButtonDown;
        container.PreviewMouseMove += ItemContainer_PreviewMouseMove;
        container.MouseLeftButtonUp += ItemContainer_MouseLeftButtonUp;
        container.DragOver += ItemContainer_DragOver;
        container.DragLeave += ItemContainer_DragLeave;
        container.Drop += ItemContainer_Drop;
        container.AllowDrop = true;

        return new DockSlot(item, container, isIcon: true, baseSlotLength: baseSize + 14.0, scaleTx, offsetTx, bounceTx, runningDot);
    }

    private void ApplyIconSlotBackground(Border container, DockItem item)
    {
        IconCandyColor effectiveBg = item.IconBackgroundColor ?? _config.DefaultIconBackground;
        container.Background = FolderIconRenderer.GetIconBackgroundBrush(effectiveBg);
        container.BorderBrush = FolderIconRenderer.GetIconBorderBrush(effectiveBg);
        container.BorderThickness = effectiveBg == IconCandyColor.None ? new Thickness(0) : new Thickness(1.0);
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

    /// <summary>
    /// 2段階ツールチップを生成するで！
    /// 1段階目(130ms後): タイトルをサッと表示。
    /// 2段階目(そのまま650msホバー): 下にフルパス（TargetPath）を展開表示する賢い仕様やで。
    /// </summary>
    private static ToolTip CreateTwoStageToolTip(string title, string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) ||
            string.Equals(title?.Trim(), fullPath.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return CreateStyledToolTip(title ?? string.Empty);
        }

        var titleBlock = new TextBlock
        {
            Text = title ?? string.Empty,
            Foreground = Brushes.White,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold
        };

        var pathBlock = new TextBlock
        {
            Text = fullPath,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 11.0,
            FontWeight = FontWeights.Normal,
            Margin = new Thickness(0, 3, 0, 0),
            MaxWidth = 440,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        var panel = new StackPanel { Orientation = Orientation.Vertical };
        panel.Children.Add(titleBlock);
        panel.Children.Add(pathBlock);

        var tip = new ToolTip
        {
            Content = panel,
            Background = new SolidColorBrush(Color.FromArgb(240, 15, 23, 42)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6)
        };

        var expandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        expandTimer.Tick += (_, _) =>
        {
            expandTimer.Stop();
            pathBlock.Visibility = Visibility.Visible;
        };

        tip.Opened += (_, _) =>
        {
            pathBlock.Visibility = Visibility.Collapsed;
            expandTimer.Stop();
            expandTimer.Start();
        };

        tip.Closed += (_, _) =>
        {
            expandTimer.Stop();
            pathBlock.Visibility = Visibility.Collapsed;
        };

        return tip;
    }

    /// <summary>
    /// WPF DirectX レンダラーの垂直同期（VSync）に合わせて毎フレーム走るGPUアニメーションの心臓部やで！
    /// レイアウト再計算もウィンドウリサイズも一切せえへんから、4.5倍でブンブン振ってもヌルヌル動くねん。
    /// </summary>
    private void OnCompositionTargetRendering(object? sender, EventArgs e)
    {
        if (!_isShown || _slots.Count == 0)
        {
            if (!_isShown && !_isAnimatingOut)
            {
                StopVSyncRendering();
            }
            return;
        }

        double nowSec = _renderClock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(nowSec - _lastRenderSec, 0.001, 0.05);
        _lastRenderSec = nowSec;

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        double baseSize = _layoutMetrics.EffectiveIconSize;
        double? rawMouseAxis = null;

        if (_config.EnableMagnification && !_isDraggingInternal && (!_edgeMonitor.IsPaused || _isPreviewMode))
        {
            try
            {
                Drawing.Point cursorPhys = ScreenEdgeMonitor.GetCursorPhysicalPosition();
                Point localPt = ItemsPanel.PointFromScreen(new Point(cursorPhys.X, cursorPhys.Y));

                // 背景バー＋現在の飛び出し拡大領域にカーソルが入っているか判定
                double mainExtent = isHorizontal ? ItemsPanel.ActualWidth : ItemsPanel.ActualHeight;
                double crossReach = Math.Max(_barThickness, baseSize * _currentMaxScale) + 20.0;
                double mainPos = isHorizontal ? localPt.X : localPt.Y;
                double crossPos = isHorizontal ? localPt.Y : localPt.X;

                bool insideMain = mainPos >= -40.0 && mainPos <= mainExtent + 40.0;
                bool insideCross = _config.Edge switch
                {
                    DockEdge.Top or DockEdge.Left => crossPos >= -24.0 && crossPos <= crossReach,
                    DockEdge.Bottom or DockEdge.Right => crossPos >= (baseSize - crossReach) && crossPos <= baseSize + 24.0,
                    _ => false
                };

                if (insideMain && insideCross)
                {
                    rawMouseAxis = mainPos;
                }
            }
            catch
            {
                // ウィンドウ未描画タイミングは無視
            }
        }

        // カーソル座標自体にローパス平滑化をかけ、高速往復時の急激な飛びを吸収
        if (rawMouseAxis.HasValue)
        {
            if (_smoothedMouseAxis.HasValue)
            {
                double cursorAlpha = 1.0 - Math.Exp(-22.0 * dt);
                _smoothedMouseAxis += (rawMouseAxis.Value - _smoothedMouseAxis.Value) * cursorAlpha;
            }
            else
            {
                _smoothedMouseAxis = rawMouseAxis.Value;
            }
        }
        else
        {
            _smoothedMouseAxis = null;
        }

        // 未拡大時の静止中心座標(RestCenter)に対して目標サイズを計算（フィードバック発振ゼロ）
        List<DockSlot> iconSlots = _slots.Where(s => s.IsIcon).ToList();
        double[] restCenters = iconSlots.Select(s => s.RestCenter).ToArray();
        double[] targetSizes = MagnificationCalculator.CalculateSizes(
            restCenters,
            _smoothedMouseAxis,
            baseSize,
            _layoutMetrics.EffectiveMaxMagnification,
            _config.EnableMagnification);

        // ゆったり滑らかな指数減衰で現在スケールを追従（高速往復でも中間フレームが綺麗に繋がる）
        double scaleAlpha = 1.0 - Math.Exp(-10.5 * dt);
        double maxScaleThisFrame = 1.0;

        for (int i = 0; i < iconSlots.Count; i++)
        {
            DockSlot s = iconSlots[i];
            double targetScale = baseSize > 0 ? targetSizes[i] / baseSize : 1.0;
            double nextScale = s.CurrentScale + (targetScale - s.CurrentScale) * scaleAlpha;
            if (Math.Abs(nextScale - targetScale) < 0.002)
            {
                nextScale = targetScale;
            }

            s.CurrentScale = nextScale;
            if (nextScale > maxScaleThisFrame)
            {
                maxScaleThisFrame = nextScale;
            }

            s.ScaleTransform.ScaleX = nextScale;
            s.ScaleTransform.ScaleY = nextScale;
            Panel.SetZIndex(s.Element, (int)(nextScale * 100));
        }

        _currentMaxScale = maxScaleThisFrame;

        // 全スロット（セパレータ含む）のGPU押し出しオフセットを算出し、TranslateTransform のみ更新
        double[] baseLengths = _slots.Select(s => s.BaseSlotLength).ToArray();
        double[] scales = _slots.Select(s => s.IsIcon ? s.CurrentScale : 1.0).ToArray();
        MagnificationLayoutResult layout = MagnificationCalculator.CalculateOffsets(baseLengths, scales, baseSize);

        for (int i = 0; i < _slots.Count; i++)
        {
            if (isHorizontal)
            {
                _slots[i].OffsetTransform.X = layout.Offsets[i];
                _slots[i].OffsetTransform.Y = 0.0;
            }
            else
            {
                _slots[i].OffsetTransform.X = 0.0;
                _slots[i].OffsetTransform.Y = layout.Offsets[i];
            }
        }

        // 背景バーは交差軸（高さ/幅）を完全固定したまま、主軸方向だけGPU ScaleTransformで滑らかに追従
        if (!_layoutMetrics.NeedsScroll && _restBarLength > 0)
        {
            double targetBarLen = Math.Min(_layoutMetrics.MaxContainerExtent, layout.ExpandedTotalLength + 24.0);
            double barRatio = Math.Max(1.0, targetBarLen / _restBarLength);
            if (isHorizontal)
            {
                DockBarScale.ScaleX = barRatio;
                DockBarScale.ScaleY = 1.0;
            }
            else
            {
                DockBarScale.ScaleX = 1.0;
                DockBarScale.ScaleY = barRatio;
            }
        }
    }

    /// <summary>
    /// 画面の端からスッと加速して飛び出す（BackEase）＆ギュンッと吸い込まれる（ExponentialEase）
    /// 気持ちええ出入りアニメーションやで。途中でマウス戻してもワープせんとそのまま引き返す賢い子や！
    /// </summary>
    private void AnimateSlide(bool show)
    {
        // 交差軸の実厚み分（約100px）だけを移動させることで、全フレームを画面内で滑らかに視認できる
        double offset = Math.Max(72.0, _barThickness + 28.0);
        bool isVerticalSlide = _config.Edge is DockEdge.Top or DockEdge.Bottom;

        DependencyProperty prop = isVerticalSlide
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

        // 途中反転に対応するため現在のアニメーション座標を取得
        double currentPos = isVerticalSlide ? SlideTransform.Y : SlideTransform.X;
        double startPos = show
            ? (Math.Abs(currentPos) > 1.0 ? currentPos : hiddenVal)
            : (Math.Abs(currentPos) < offset - 1.0 ? currentPos : 0.0);

        IEasingFunction easing = show
            ? new BackEase { Amplitude = 0.14, EasingMode = EasingMode.EaseOut }
            : new ExponentialEase { Exponent = 3.8, EasingMode = EasingMode.EaseIn };

        var slideAnim = new DoubleAnimation
        {
            From = startPos,
            To = show ? 0.0 : hiddenVal,
            Duration = TimeSpan.FromMilliseconds(show ? 320 : 260),
            EasingFunction = easing
        };

        var fadeAnim = new DoubleAnimation
        {
            From = show ? Math.Min(RootGrid.Opacity, 0.05) : RootGrid.Opacity,
            To = show ? 1.0 : 0.0,
            Duration = TimeSpan.FromMilliseconds(show ? 200 : 220),
            EasingFunction = new QuadraticEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn }
        };

        if (!show)
        {
            slideAnim.Completed += (_, _) =>
            {
                if (_isAnimatingOut)
                {
                    _isAnimatingOut = false;
                    Visibility = Visibility.Hidden;
                    RootGrid.BeginAnimation(OpacityProperty, null);
                    RootGrid.Opacity = 1.0;
                    ResetIconSizesImmediate();
                    StopVSyncRendering();
                }
            };
        }

        SlideTransform.BeginAnimation(TranslateTransform.XProperty, null);
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SlideTransform.X = isVerticalSlide ? 0.0 : startPos;
        SlideTransform.Y = isVerticalSlide ? startPos : 0.0;

        SlideTransform.BeginAnimation(prop, slideAnim);
        RootGrid.BeginAnimation(OpacityProperty, fadeAnim);
    }

    private void ResetIconSizesImmediate()
    {
        _currentMaxScale = 1.0;
        _smoothedMouseAxis = null;
        DockBarScale.ScaleX = 1.0;
        DockBarScale.ScaleY = 1.0;

        foreach (DockSlot s in _slots)
        {
            s.CurrentScale = 1.0;
            s.ScaleTransform.ScaleX = 1.0;
            s.ScaleTransform.ScaleY = 1.0;
            s.OffsetTransform.X = 0.0;
            s.OffsetTransform.Y = 0.0;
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

        bool hasUtilityIcons = _config.ShowWindowsSettings || _config.ShowRecycleBin || _config.ShowRecentStack;
        int iconCount = _config.Items.Count(x => x.Type != DockItemType.Separator)
                        + (_config.ShowStartButton ? 1 : 0)
                        + (_config.ShowWindowsSettings ? 1 : 0)
                        + (_config.ShowRecycleBin ? 1 : 0)
                        + (_config.ShowRecentStack ? 1 : 0)
                        + (_config.ShowSystemTray ? 2 : 0);
        int sepCount = _config.Items.Count(x => x.Type == DockItemType.Separator)
                       + (_config.ShowStartButton ? 1 : 0)
                       + (hasUtilityIcons && _config.Items.Count > 0 ? 1 : 0)
                       + (_config.ShowSystemTray ? 1 : 0);

        _layoutMetrics = DockLayoutCalculator.Calculate(
            screenExtent,
            iconCount,
            sepCount,
            _config.BaseIconSize,
            _config.MaxMagnification);
    }

    /// <summary>
    /// アイコンが大量登録されてスクロールが必要な場合、マウスホイールで横（または縦）へ滑らかにスクロールします。
    /// ScrollViewerを使わず TranslateTransform で移動するため、拡大アイコンのクリッピングが一切発生しません。
    /// </summary>
    private void RootGrid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_layoutMetrics.NeedsScroll)
        {
            return;
        }

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        double maxScroll = Math.Max(0.0, (_restItemsLength - (_layoutMetrics.MaxContainerExtent - 40.0)) * 0.5);
        double step = e.Delta * 0.65;
        if (isHorizontal)
        {
            ScrollOffsetTransform.X = Math.Clamp(ScrollOffsetTransform.X + step, -maxScroll, maxScroll);
        }
        else
        {
            ScrollOffsetTransform.Y = Math.Clamp(ScrollOffsetTransform.Y + step, -maxScroll, maxScroll);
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

        // 透明キャンバス全体ではなく、実際の背景バー＋現在の拡大アイコン飛び出し領域だけを判定対象にする
        try
        {
            Point barTopLeft = DockBorder.PointToScreen(new Point(0, 0));
            double barW = DockBorder.ActualWidth * DockBarScale.ScaleX * scaleX;
            double barH = DockBorder.ActualHeight * DockBarScale.ScaleY * scaleY;
            double extraCross = Math.Max(0.0, (_layoutMetrics.EffectiveIconSize * _currentMaxScale) - _barThickness + 16.0);

            int x = (int)Math.Round(barTopLeft.X - ((DockBarScale.ScaleX - 1.0) * DockBorder.ActualWidth * scaleX * 0.5));
            int y = (int)Math.Round(barTopLeft.Y - ((DockBarScale.ScaleY - 1.0) * DockBorder.ActualHeight * scaleY * 0.5));
            int w = (int)Math.Round(barW);
            int h = (int)Math.Round(barH);

            switch (_config.Edge)
            {
                case DockEdge.Top:
                    h += (int)Math.Round(extraCross * scaleY);
                    break;
                case DockEdge.Bottom:
                    int dy = (int)Math.Round(extraCross * scaleY);
                    y -= dy;
                    h += dy;
                    break;
                case DockEdge.Left:
                    w += (int)Math.Round(extraCross * scaleX);
                    break;
                case DockEdge.Right:
                    int dx = (int)Math.Round(extraCross * scaleX);
                    x -= dx;
                    w += dx;
                    break;
            }

            return new Drawing.Rectangle(x, y, Math.Max(1, w), Math.Max(1, h));
        }
        catch
        {
            return new Drawing.Rectangle(
                (int)Math.Round(Left * scaleX),
                (int)Math.Round(Top * scaleY),
                (int)Math.Round(ActualWidth * scaleX),
                (int)Math.Round(ActualHeight * scaleY));
        }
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
            CloseHoverStackImmediate();
            _isDraggingInternal = true;
            _edgeMonitor.IsPaused = true;
            _dragShouldRemoveOnDrop = false;
            _dragWasCancelled = false;
            _internalDragHandledByDock = false;
            _dragSourceBorder = sender as Border;
            if (_dragSourceBorder is not null)
            {
                // ドラッグ元のアイコンを半透明にして移動中であることを視覚化
                _dragSourceBorder.Opacity = 0.4;
            }

            DockItem draggedItem = _dragCandidate;
            var dragSource = (DependencyObject)sender;
            QueryContinueDragEventHandler queryHandler = (_, args) => OnInternalDragQueryContinue(args);
            DragDrop.AddQueryContinueDragHandler(dragSource, queryHandler);

            try
            {
                var data = new DataObject(ReorderFormat, draggedItem.Id);
                _ = DragDrop.DoDragDrop(dragSource, data, DragDropEffects.Move);
            }
            finally
            {
                DragDrop.RemoveQueryContinueDragHandler(dragSource, queryHandler);
                HideDragRemoveBadge();
                ClearDropHighlight();
                if (_dragSourceBorder is not null)
                {
                    _dragSourceBorder.Opacity = 1.0;
                    _dragSourceBorder = null;
                }
                _isDraggingInternal = false;
                _dragCandidate = null;
                _edgeMonitor.IsPaused = _isPreviewMode;
            }

            // 離した瞬間の最終座標でも距離を再評価（下に他アプリがあって DragDropEffects が返った場合でも確実に削除！）
            Drawing.Point finalCursor = ScreenEdgeMonitor.GetCursorPhysicalPosition();
            bool farEnoughAtRelease = _dragShouldRemoveOnDrop || IsPhysicalCursorFarFromDock(finalCursor);

            if (!_internalDragHandledByDock &&
                !_dragWasCancelled &&
                farEnoughAtRelease &&
                _config.Items.Contains(draggedItem))
            {
                _config.Items.Remove(draggedItem);
                PoofEffectWindow.PlayAtScreenPoint(finalCursor.X, finalCursor.Y);
                SaveAndRefresh();
            }
        }
    }

    private void OnInternalDragQueryContinue(QueryContinueDragEventArgs e)
    {
        if (e.EscapePressed || e.KeyStates.HasFlag(DragDropKeyStates.RightMouseButton))
        {
            _dragWasCancelled = true;
            _dragShouldRemoveOnDrop = false;
            HideDragRemoveBadge();
            return;
        }

        Drawing.Point cursorPhys = ScreenEdgeMonitor.GetCursorPhysicalPosition();
        _lastDragCursorPhysical = cursorPhys;

        _dragShouldRemoveOnDrop = IsPhysicalCursorFarFromDock(cursorPhys);
        if (_dragShouldRemoveOnDrop)
        {
            _dragRemoveBadge ??= new DragRemoveBadgeWindow();
            _dragRemoveBadge.MoveNearPhysicalCursor(cursorPhys.X, cursorPhys.Y);
        }
        else
        {
            HideDragRemoveBadge();
        }
    }

    private bool IsPhysicalCursorFarFromDock(Drawing.Point cursorPhys)
    {
        Drawing.Rectangle dockPhys = GetDockPhysicalBounds();
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        double distDip = DockDragRemovalHelper.CalculateDistanceFromRect(
            cursorPhys.X / sx,
            cursorPhys.Y / sy,
            dockPhys.Left / sx,
            dockPhys.Top / sy,
            dockPhys.Right / sx,
            dockPhys.Bottom / sy);

        return DockDragRemovalHelper.ShouldRemoveOnDrop(distDip);
    }

    private void HideDragRemoveBadge()
    {
        if (_dragRemoveBadge is not null)
        {
            try
            {
                _dragRemoveBadge.Close();
            }
            catch
            {
                // 無視
            }
            _dragRemoveBadge = null;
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
                // Ctrl+左クリックでコンテキストメニュー（表示形式・ソート設定等）を表示
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && border.ContextMenu is not null)
                {
                    CloseHoverStackImmediate();
                    border.ContextMenu.PlacementTarget = border;
                    border.ContextMenu.IsOpen = true;
                    return;
                }

                // 同じグループが開いていればトグルで閉じる
                if (_hoverStackWindow is { IsVisible: true } && _hoverStackWindow.AnchorKey == item.Id)
                {
                    CloseHoverStackImmediate();
                    return;
                }

                CloseHoverStackImmediate();
                if (item.Children is null || item.Children.Count == 0)
                {
                    OpenGroupPopup(item, border);
                }
                else
                {
                    OpenGroupClickStack(item, border);
                }
                return;
            }

            CloseHoverStackImmediate();

            DockSlot? slot = _slots.FirstOrDefault(s => ReferenceEquals(s.Element, border));

            // すでに起動中のアプリはクリックで前面表示・最小化から復元（Shift+クリック時は新規起動）
            if (item.Type == DockItemType.App &&
                !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) &&
                slot is not null &&
                slot.RunningHwnd != IntPtr.Zero &&
                RunningAppDetector.TryActivateWindow(slot.RunningHwnd))
            {
                return;
            }

            IntPtr prevFg = ItemLauncher.CaptureCurrentForegroundWindow();
            if (slot is not null)
            {
                StartLaunchBounce(slot);
            }

            try
            {
                Process? proc = ItemLauncher.LaunchWithProcess(item);
                if (slot is not null)
                {
                    // アプリのウィンドウが開くまで裏で見守り、開いたらスッと着地して止めるで！
                    _ = System.Threading.Tasks.Task.Run(async () =>
                    {
                        await ItemLauncher.WaitUntilLaunchedReadyAsync(proc, prevFg).ConfigureAwait(false);
                        _ = Dispatcher.BeginInvoke(() => StopLaunchBounce(slot));
                    });
                }
            }
            catch (Exception ex)
            {
                if (slot is not null)
                {
                    StopLaunchBounce(slot);
                }
                MessageBox.Show(
                    $"「{item.Title}」の起動に失敗しました。\n{ex.Message}",
                    "起動エラー",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }

    /// <summary>
    /// 昔のMac OS Xみたいに、アプリが起動するまでアイコンが「ぴょこん、ぴょこん」と
    /// リズミカルに跳ね続ける連続バウンスアニメーションを開始するで！
    /// </summary>
    private void StartLaunchBounce(DockSlot slot)
    {
        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        double delta = _config.Edge switch
        {
            DockEdge.Top => 22.0,
            DockEdge.Bottom => -22.0,
            DockEdge.Left => 22.0,
            DockEdge.Right => -22.0,
            _ => -22.0
        };

        var keyframes = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(580),
            RepeatBehavior = RepeatBehavior.Forever
        };

        // 0ms -> 210ms: 勢いよくピョンッと飛び上がる
        keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(
            delta,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(210)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));

        // 210ms -> 420ms: 重力でストンッと落ちてくる
        keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(
            0.0,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420)),
            new QuadraticEase { EasingMode = EasingMode.EaseIn }));

        // 420ms -> 580ms: 次のジャンプまで一瞬タメる（これがMacっぽさの秘訣やで！）
        keyframes.KeyFrames.Add(new LinearDoubleKeyFrame(
            0.0,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(580))));

        DependencyProperty prop = isHorizontal ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        slot.BounceTransform.BeginAnimation(TranslateTransform.XProperty, null);
        slot.BounceTransform.BeginAnimation(TranslateTransform.YProperty, null);
        slot.BounceTransform.BeginAnimation(prop, keyframes);
    }

    /// <summary>
    /// アプリ起動完了時に、バウンス中のアイコンを現在位置からスッと滑らかに着地させて止めるで。
    /// </summary>
    private void StopLaunchBounce(DockSlot slot)
    {
        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        DependencyProperty prop = isHorizontal ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        double currentVal = isHorizontal ? slot.BounceTransform.Y : slot.BounceTransform.X;

        var settle = new DoubleAnimation
        {
            From = currentVal,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(160),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        slot.BounceTransform.BeginAnimation(prop, settle);
    }

    // --- ドラッグ＆ドロップ（外部登録 & 内部並び替え） ---

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(ReorderFormat) || e.Data.GetDataPresent(DockPopupWindow.ExtractFromGroupFormat))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
        else if (DropClassifier.CanAcceptDrop(e.Data))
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

        // グループポップアップからの取り出し・別グループ移動ドラッグ中:
        // 別グループ中央ならゴールド枠（グループ間移動）、それ以外はシアン挿入ライン（Dockルートへ取り出し）
        if (e.Data.GetDataPresent(DockPopupWindow.ExtractFromGroupFormat) &&
            sender is Border extractTargetBorder)
        {
            bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
            Point pt = e.GetPosition(extractTargetBorder);
            double extent = isHorizontal ? extractTargetBorder.ActualWidth : extractTargetBorder.ActualHeight;
            double pos = isHorizontal ? pt.X : pt.Y;
            double ratio = extent > 0 ? pos / extent : 0.5;

            string? payload = e.Data.GetData(DockPopupWindow.ExtractFromGroupFormat) as string;
            string[] parts = (payload ?? string.Empty).Split('|');
            string? srcGroupId = parts.Length == 2 ? parts[0] : null;

            DropZoneMode mode;
            if (extractTargetBorder.Tag is DockItem dstItem &&
                dstItem.Type == DockItemType.Group &&
                !string.Equals(dstItem.Id, srcGroupId, StringComparison.Ordinal) &&
                ratio >= 0.22 && ratio <= 0.78)
            {
                mode = DropZoneMode.GroupMerge;
            }
            else
            {
                mode = ratio >= 0.5 ? DropZoneMode.InsertAfter : DropZoneMode.InsertBefore;
            }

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
            return;
        }

        // 外部ファイル／URLのドラッグ中: グループ中央はゴールド枠（グループ内へ登録）、それ以外はシアン線（近辺へ挿入）
        if (DropClassifier.CanAcceptDrop(e.Data) && sender is Border extBorder && extBorder.Tag is DockItem extTarget)
        {
            bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
            Point pt = e.GetPosition(extBorder);
            double extent = isHorizontal ? extBorder.ActualWidth : extBorder.ActualHeight;
            double pos = isHorizontal ? pt.X : pt.Y;
            double ratio = extent > 0 ? pos / extent : 0.5;

            DropZoneMode mode;
            if (extTarget.Type == DockItemType.Group && ratio >= 0.22 && ratio <= 0.78)
            {
                mode = DropZoneMode.GroupMerge;
            }
            else
            {
                mode = ratio >= 0.5 ? DropZoneMode.InsertAfter : DropZoneMode.InsertBefore;
            }

            ShowDropHighlight(extBorder, isHorizontal, mode);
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
            if (_dropHighlightBorder.Tag is DockItem item)
            {
                ApplyIconSlotBackground(_dropHighlightBorder, item);
            }
            else
            {
                _dropHighlightBorder.Background = Brushes.Transparent;
                _dropHighlightBorder.BorderBrush = Brushes.Transparent;
                _dropHighlightBorder.BorderThickness = new Thickness(0);
            }
            _dropHighlightBorder = null;
        }
        _dropZoneMode = DropZoneMode.None;
    }

    private void ItemContainer_Drop(object sender, DragEventArgs e)
    {
        DropZoneMode mode = _dropZoneMode;
        ClearDropHighlight();

        // グループポップアップからDockアイコン上へのドロップ:
        // 別グループ中央ならグループ間移動、それ以外はグループから取り出して指定位置へ挿入
        if (e.Data.GetDataPresent(DockPopupWindow.ExtractFromGroupFormat) &&
            sender is FrameworkElement extractTargetFe &&
            extractTargetFe.Tag is DockItem insertAnchor)
        {
            string? payload = e.Data.GetData(DockPopupWindow.ExtractFromGroupFormat) as string;
            bool moved = mode == DropZoneMode.GroupMerge && insertAnchor.Type == DockItemType.Group
                ? TryMoveBetweenGroups(payload, insertAnchor)
                : TryExtractFromGroup(payload, insertAnchor, mode == DropZoneMode.InsertAfter);
            if (moved)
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
            _internalDragHandledByDock = true;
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

        // 外部ファイル/URLをアイコン上へドロップ: グループ中央ならグループ内へ、それ以外はドロップ近辺（直前／直後）へ挿入
        if (sender is FrameworkElement targetFe && targetFe.Tag is DockItem extAnchor)
        {
            List<DockItem> droppedItems = DropClassifier.ExtractFromDataObject(e.Data);
            if (droppedItems.Count > 0)
            {
                if (mode == DropZoneMode.GroupMerge && extAnchor.Type == DockItemType.Group)
                {
                    extAnchor.Children.AddRange(droppedItems);
                }
                else
                {
                    int anchorIdx = _config.Items.IndexOf(extAnchor);
                    if (anchorIdx >= 0)
                    {
                        int insertIdx = Math.Clamp(mode == DropZoneMode.InsertAfter ? anchorIdx + 1 : anchorIdx, 0, _config.Items.Count);
                        _config.Items.InsertRange(insertIdx, droppedItems);
                    }
                    else
                    {
                        _config.Items.AddRange(droppedItems);
                    }
                }

                SaveAndRefresh();
                EnrichDroppedUrlTitlesAsync(droppedItems);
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
            _internalDragHandledByDock = true;
            e.Handled = true;
            return;
        }

        List<DockItem> droppedItems = DropClassifier.ExtractFromDataObject(e.Data);
        if (droppedItems.Count > 0)
        {
            int insertIdx = CalculateExternalDropInsertIndex(e);
            _config.Items.InsertRange(insertIdx, droppedItems);
            SaveAndRefresh();
            EnrichDroppedUrlTitlesAsync(droppedItems);
        }
        e.Handled = true;
    }

    private int CalculateExternalDropInsertIndex(DragEventArgs e)
    {
        if (_config.Items.Count == 0)
        {
            return 0;
        }

        bool isHorizontal = _config.Edge is DockEdge.Top or DockEdge.Bottom;
        Point localPt = e.GetPosition(ItemsPanel);
        double dropAxisPos = isHorizontal ? localPt.X : localPt.Y;

        List<double> configItemCenters = _slots
            .Where(s => s.Item is not null && _config.Items.Contains(s.Item))
            .Select(s => s.RestCenter)
            .ToList();

        int idx = DockDragRemovalHelper.FindInsertionIndex(dropAxisPos, configItemCenters);
        return Math.Clamp(idx, 0, _config.Items.Count);
    }

    private bool TryMoveBetweenGroups(string? payload, DockItem destinationGroup)
    {
        if (string.IsNullOrWhiteSpace(payload) || destinationGroup.Type != DockItemType.Group)
        {
            return false;
        }

        string[] parts = payload.Split('|');
        if (parts.Length != 2)
        {
            return false;
        }

        DockItem? sourceGroup = _config.Items.FirstOrDefault(x => x.Type == DockItemType.Group && x.Id == parts[0]);
        if (sourceGroup is null || sourceGroup.Id == destinationGroup.Id)
        {
            return false;
        }

        DockItem? child = sourceGroup.Children.FirstOrDefault(c => c.Id == parts[1]);
        if (child is null)
        {
            return false;
        }

        sourceGroup.Children.Remove(child);
        destinationGroup.Children.Add(child);
        SaveAndRefresh();
        return true;
    }

    private void EnrichDroppedUrlTitlesAsync(IEnumerable<DockItem> addedItems)
    {
        foreach (DockItem item in addedItems)
        {
            if (!DropClassifier.IsFallbackHostTitle(item))
            {
                continue;
            }

            DockItem captured = item;
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                string? fetchedTitle = await FaviconService.FetchPageTitleAsync(captured.TargetPath).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(fetchedTitle))
                {
                    return;
                }

                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (!DropClassifier.IsFallbackHostTitle(captured))
                    {
                        return;
                    }

                    captured.Title = fetchedTitle;
                    _configService.Save(_config);

                    DockSlot? slot = _slots.FirstOrDefault(s => s.Item?.Id == captured.Id);
                    if (slot is not null)
                    {
                        slot.Element.ToolTip = CreateTwoStageToolTip(captured.Title, captured.TargetPath);
                    }
                });
            });
        }
    }

    // --- コンテキストメニュー ---

    private ContextMenu BuildItemContextMenu(DockItem item)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = _isPreviewMode;

        if (item.Type == DockItemType.Group)
        {
            var openGrp = new MenuItem { Header = "📂 編集ウィンドウで開く（追加・手動並替）" };
            openGrp.Click += (_, _) =>
            {
                DockSlot? v = _slots.FirstOrDefault(x => x.Item?.Id == item.Id);
                if (v is not null)
                {
                    OpenGroupPopup(item, v.Element);
                }
            };
            menu.Items.Add(openGrp);

            var renameGrp = new MenuItem { Header = "グループ名を変更..." };
            renameGrp.Click += (_, _) => RenameGroup(item);
            menu.Items.Add(renameGrp);

            // 本家 macOS Stacks 風: グループごとに「内容の表示形式（ファン / グリッド / リスト / 自動）」を右クリック/Ctrl+左クリックで切替
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "🎨 内容の表示形式", IsEnabled = false, FontWeight = FontWeights.SemiBold });

            void AddStyleChoice(string label, GroupHoverStyle? styleValue)
            {
                var mi = new MenuItem
                {
                    Header = label,
                    IsChecked = item.HoverStyleOverride == styleValue
                };
                mi.Click += (_, _) =>
                {
                    item.HoverStyleOverride = styleValue;
                    SaveAndRefresh();
                };
                menu.Items.Add(mi);
            }

            AddStyleChoice("ファン", GroupHoverStyle.Fan);
            AddStyleChoice("グリッド", GroupHoverStyle.Grid);
            AddStyleChoice("リスト", GroupHoverStyle.List);
            AddStyleChoice("自動（全体設定に従う）", null);

            // グループごとの並び順（ソート方法）設定
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "↕ 並び順（ソート）", IsEnabled = false, FontWeight = FontWeights.SemiBold });

            void AddSortChoice(string label, GroupSortOrder orderValue)
            {
                var mi = new MenuItem
                {
                    Header = label,
                    IsChecked = item.SortOrder == orderValue
                };
                mi.Click += (_, _) =>
                {
                    item.SortOrder = orderValue;
                    SaveAndRefresh();
                };
                menu.Items.Add(mi);
            }

            AddSortChoice("手動（登録順）", GroupSortOrder.Manual);
            AddSortChoice("名前順（A→Z / あ→ん）", GroupSortOrder.NameAsc);
            AddSortChoice("名前逆順（Z→A / ん→あ）", GroupSortOrder.NameDesc);
            AddSortChoice("種類別（アプリ→フォルダ→URL）", GroupSortOrder.TypeThenName);

            menu.Items.Add(new Separator());
            menu.Items.Add(BuildIconBackgroundSubMenu(item));

            menu.Items.Add(new Separator());

            var delGrp = new MenuItem { Header = "グループを削除" };
            delGrp.Click += (_, _) =>
            {
                _config.Items.Remove(item);
                SaveAndRefresh();
            };
            menu.Items.Add(delGrp);

            menu.Items.Add(new Separator());
            var grpSettings = new MenuItem { Header = "⚙️ Dockの設定..." };
            grpSettings.Click += (_, _) => _openSettingsAction();
            menu.Items.Add(grpSettings);
            return menu;
        }

        var openItem = new MenuItem { Header = "開く" };
        openItem.Click += (_, _) => LaunchSafely(item, forceAdmin: false);
        menu.Items.Add(openItem);

        if (item.Arguments.Contains("RecycleBinFolder", StringComparison.OrdinalIgnoreCase))
        {
            var emptyLegacyBin = new MenuItem { Header = "🗑️ ゴミ箱を空にする..." };
            emptyLegacyBin.Click += (_, _) => EmptyRecycleBinSafely();
            menu.Items.Add(emptyLegacyBin);
        }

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

        // アイコン背景色サブメニュー（全アイテム共通）
        menu.Items.Add(BuildIconBackgroundSubMenu(item));

        // フォルダショートカット専用: 色と形・図案のクイック変更サブメニュー
        if (item.Type == DockItemType.Folder)
        {
            menu.Items.Add(BuildFolderColorSubMenu(item));
            menu.Items.Add(BuildFolderShapeSubMenu(item));
        }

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

        menu.Items.Add(new Separator());
        var dockSettings = new MenuItem { Header = "⚙️ Dockの設定..." };
        dockSettings.Click += (_, _) => _openSettingsAction();
        menu.Items.Add(dockSettings);

        return menu;
    }

    private MenuItem BuildIconBackgroundSubMenu(DockItem item)
    {
        var bgMenu = new MenuItem { Header = "アイコン背景色" };

        var inheritOpt = new MenuItem
        {
            Header = "全体設定に従う",
            IsChecked = item.IconBackgroundColor is null
        };
        inheritOpt.Click += (_, _) =>
        {
            item.IconBackgroundColor = null;
            SaveAndRefresh();
        };
        bgMenu.Items.Add(inheritOpt);
        bgMenu.Items.Add(new Separator());

        foreach (var (value, label) in FolderIconRenderer.IconBackgroundChoices)
        {
            IconCandyColor captured = value;
            var opt = new MenuItem
            {
                Header = label,
                IsChecked = item.IconBackgroundColor == captured
            };
            opt.Click += (_, _) =>
            {
                item.IconBackgroundColor = captured;
                SaveAndRefresh();
            };
            bgMenu.Items.Add(opt);
        }

        return bgMenu;
    }

    private MenuItem BuildFolderColorSubMenu(DockItem item)
    {
        var colorMenu = new MenuItem { Header = "フォルダの色" };
        foreach (var (value, label) in FolderIconRenderer.FolderColorChoices)
        {
            IconCandyColor captured = value;
            var opt = new MenuItem
            {
                Header = label,
                IsChecked = item.FolderColor == captured
            };
            opt.Click += (_, _) =>
            {
                item.FolderColor = captured;
                SaveAndRefresh();
            };
            colorMenu.Items.Add(opt);
        }
        return colorMenu;
    }

    private MenuItem BuildFolderShapeSubMenu(DockItem item)
    {
        var shapeMenu = new MenuItem { Header = "フォルダの形・図案" };
        foreach (var (value, label) in FolderIconRenderer.FolderShapeChoices)
        {
            FolderIconShape captured = value;
            var opt = new MenuItem
            {
                Header = label,
                IsChecked = item.FolderShape == captured
            };
            opt.Click += (_, _) =>
            {
                item.FolderShape = captured;
                SaveAndRefresh();
            };
            shapeMenu.Items.Add(opt);
        }
        return shapeMenu;
    }

    private ContextMenu BuildSeparatorContextMenu(DockItem item)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => _edgeMonitor.IsPaused = true;
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = _isPreviewMode;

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
        menu.Closed += (_, _) => _edgeMonitor.IsPaused = _isPreviewMode;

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

        var toggleStartBtn = new MenuItem
        {
            Header = "🪟 スタートボタンを表示",
            IsChecked = _config.ShowStartButton
        };
        toggleStartBtn.Click += (_, _) =>
        {
            _config.ShowStartButton = !_config.ShowStartButton;
            SaveAndRefresh();
        };
        menu.Items.Add(toggleStartBtn);

        var toggleWinSettings = new MenuItem
        {
            Header = "⚙️ Windowsの設定を表示",
            IsChecked = _config.ShowWindowsSettings
        };
        toggleWinSettings.Click += (_, _) =>
        {
            _config.ShowWindowsSettings = !_config.ShowWindowsSettings;
            SaveAndRefresh();
        };
        menu.Items.Add(toggleWinSettings);

        var toggleRecycleBin = new MenuItem
        {
            Header = "🗑️ ごみ箱を表示",
            IsChecked = _config.ShowRecycleBin
        };
        toggleRecycleBin.Click += (_, _) =>
        {
            _config.ShowRecycleBin = !_config.ShowRecycleBin;
            SaveAndRefresh();
        };
        menu.Items.Add(toggleRecycleBin);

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

        var toggleTray = new MenuItem
        {
            Header = "🔔 通知領域・時計を表示",
            IsChecked = _config.ShowSystemTray
        };
        toggleTray.Click += (_, _) =>
        {
            _config.ShowSystemTray = !_config.ShowSystemTray;
            SaveAndRefresh();
        };
        menu.Items.Add(toggleTray);

        menu.Items.Add(new Separator());

        var settingsItem = new MenuItem { Header = "設定..." };
        settingsItem.Click += (_, _) => _openSettingsAction();
        menu.Items.Add(settingsItem);

        var helpItem = new MenuItem { Header = "❓ ヘルプ（使い方）" };
        helpItem.Click += (_, _) => HelpService.OpenHelp();
        menu.Items.Add(helpItem);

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

    // --- ホバー展開スタック（グループ＆ファイル履歴） ---

    private void ScheduleHoverStackOpen(string anchorKey, Action openAction)
    {
        if (_isDraggingInternal || _isPreviewMode)
        {
            return;
        }

        _hoverCloseTimer.Stop();
        if (_hoverStackWindow is { IsVisible: true } && _hoverStackWindow.AnchorKey == anchorKey)
        {
            return;
        }

        _pendingHoverKey = anchorKey;
        _pendingHoverAction = openAction;
        _hoverOpenTimer.Stop();
        _hoverOpenTimer.Start();
    }

    private void ScheduleHoverStackClose()
    {
        _hoverOpenTimer.Stop();
        _pendingHoverAction = null;
        _pendingHoverKey = null;

        if (_hoverStackWindow is { IsVisible: true })
        {
            _hoverCloseTimer.Stop();
            _hoverCloseTimer.Start();
        }
    }

    private void OpenGroupClickStack(DockItem groupItem, FrameworkElement anchor)
    {
        if (_activePopup is { IsVisible: true })
        {
            _activePopup.SafeClose();
        }

        CloseHoverStackImmediate();
        var win = new HoverStackWindow(
            _config,
            groupItem.Id,
            _layoutMetrics.EffectiveIconSize,
            item => LaunchSafely(item, forceAdmin: false),
            onOpenFullView: () => OpenGroupPopup(groupItem, anchor),
            fullViewLabel: "編集ウィンドウで開く",
            closeOnDeactivate: true);
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_hoverStackWindow, win))
            {
                _hoverStackWindow = null;
            }
        };
        _hoverStackWindow = win;
        win.ShowGroupItems(groupItem, anchor);
    }

    private void OpenWindowsSettingsQuickStack(FrameworkElement anchor)
    {
        CloseHoverStackImmediate();
        var win = new HoverStackWindow(
            _config,
            "__WINDOWS_SETTINGS__",
            _layoutMetrics.EffectiveIconSize,
            item => LaunchSafely(item, forceAdmin: false),
            onOpenFullView: null,
            fullViewLabel: null,
            closeOnDeactivate: true);
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_hoverStackWindow, win))
            {
                _hoverStackWindow = null;
            }
        };
        _hoverStackWindow = win;
        win.ShowCustomItems(WindowsSettingsQuickService.BuildQuickDockItems(), anchor, GroupHoverStyle.List);
    }

    private void OpenRecentHoverStack(FrameworkElement anchor)
    {
        if (_recentWindow is { IsVisible: true })
        {
            return;
        }

        CloseHoverStackImmediate();
        var win = new HoverStackWindow(
            _config,
            "__RECENT_STACK__",
            _layoutMetrics.EffectiveIconSize,
            item => LaunchSafely(item, forceAdmin: false),
            onOpenFullView: () => OpenRecentPopup(anchor),
            fullViewLabel: "履歴センターを開く");
        AttachHoverStackEvents(win);
        _hoverStackWindow = win;
        win.ShowRecentItems(anchor);
    }

    private void AttachHoverStackEvents(HoverStackWindow win)
    {
        win.PointerEntered += () => _hoverCloseTimer.Stop();
        win.PointerExited += () =>
        {
            _hoverCloseTimer.Stop();
            _hoverCloseTimer.Start();
        };
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_hoverStackWindow, win))
            {
                _hoverStackWindow = null;
            }
        };
    }

    private void CloseHoverStackSmoothly()
    {
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _hoverStackWindow?.CloseSmoothly();
    }

    private void CloseHoverStackImmediate()
    {
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _pendingHoverAction = null;
        _pendingHoverKey = null;
        if (_hoverStackWindow is not null)
        {
            _hoverStackWindow.SafeCloseImmediate();
            _hoverStackWindow = null;
        }
    }

    // --- GitHub バージョンチェック ＆ 明滅通知 ---

    private async System.Threading.Tasks.Task CheckGitHubUpdateAsync()
    {
        UpdateCheckResult result = await UpdateCheckService.CheckForUpdateAsync().ConfigureAwait(false);
        _ = Dispatcher.BeginInvoke(() =>
        {
            _latestUpdateResult = result;
            _updateTargetUrl = result.TargetUrl;
            _hasUpdateAvailable = result.HasUpdate;

            if (result.HasUpdate)
            {
                DockVersionText.Text = $"v{result.CurrentVersion} → v{result.LatestVersion}";
                DockVersionText.Foreground = new SolidColorBrush(Color.FromRgb(250, 204, 21)); // 視認性の高いゴールドイエロー
                string clickHint = result.CanAutoUpdate ? "クリックしてアップデート" : "クリックして GitHub を開く";
                DockVersionText.ToolTip = CreateStyledToolTip($"✨ 新バージョン v{result.LatestVersion} が GitHub に公開されています！\n{clickHint}");

                var blink = new DoubleAnimation(1.0, 0.22, TimeSpan.FromMilliseconds(850))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                DockVersionText.BeginAnimation(OpacityProperty, blink);

                bool isSkipped = !string.IsNullOrWhiteSpace(_config.SkippedUpdateVersion) &&
                                 _config.SkippedUpdateVersion.Equals(result.LatestVersion, StringComparison.OrdinalIgnoreCase);

                if (result.CanAutoUpdate && !isSkipped)
                {
                    if (_config.AutoUpdateMode == AutoUpdateMode.SilentAuto && !_isSilentUpdating)
                    {
                        _ = RunSilentAutoUpdateAsync(result);
                    }
                    else if (_config.AutoUpdateMode == AutoUpdateMode.Prompt &&
                             !string.Equals(_promptedUpdateVersion, result.LatestVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        _promptedUpdateVersion = result.LatestVersion;
                        _openUpdateDialogAction?.Invoke(result);
                    }
                }
            }
            else
            {
                DockVersionText.Text = UpdateCheckService.GetCurrentVersionDisplay();
                DockVersionText.BeginAnimation(OpacityProperty, null);
                DockVersionText.Opacity = 1.0;
                DockVersionText.ToolTip = CreateStyledToolTip($"MacDockLauncher {UpdateCheckService.GetCurrentVersionDisplay()}\nクリックして GitHub を開く");
                ApplyTheme();
            }
        });
    }

    private async System.Threading.Tasks.Task RunSilentAutoUpdateAsync(UpdateCheckResult result)
    {
        _isSilentUpdating = true;
        try
        {
            DebugLogger.Info($"Silent auto-update started for v{result.LatestVersion}");
            string installerPath = await AutoUpdateService.DownloadAndVerifyInstallerAsync(result).ConfigureAwait(false);
            _ = Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    AutoUpdateService.LaunchInstaller(installerPath, silent: true);
                    _exitAction();
                }
                catch (Exception ex)
                {
                    DebugLogger.Error("RunSilentAutoUpdateAsync.Launch", ex);
                    _isSilentUpdating = false;
                }
            });
        }
        catch (Exception ex)
        {
            DebugLogger.Error("RunSilentAutoUpdateAsync", ex);
            _isSilentUpdating = false;
        }
    }

    private void DockSettingsGear_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseHoverStackImmediate();
        _openSettingsAction();
    }

    private void DockVersionText_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_latestUpdateResult is { HasUpdate: true } res && _openUpdateDialogAction is not null)
        {
            _openUpdateDialogAction(res);
            return;
        }
        UpdateCheckService.OpenGitHubPage(_updateTargetUrl);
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
        ItemsChangedOnDock?.Invoke(_config.Items.Select(i => i.Clone()).ToList());
        ApplyTheme();
        RebuildItems();
        RefreshRunningDotsAsync();
    }

    private void RefreshRunningDotsAsync()
    {
        if (_isRefreshingRunningApps || _slots.Count == 0)
        {
            return;
        }

        _isRefreshingRunningApps = true;
        _ = System.Threading.Tasks.Task.Run(RunningAppDetector.CaptureSnapshot)
            .ContinueWith(t =>
            {
                _ = Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        if (t.IsFaulted || t.Result is null)
                        {
                            return;
                        }

                        RunningAppSnapshot snap = t.Result;
                        foreach (DockSlot slot in _slots)
                        {
                            if (slot.Item is null || slot.RunningDot is null)
                            {
                                continue;
                            }

                            bool running = RunningAppDetector.IsItemRunning(slot.Item, snap, out IntPtr hwnd);
                            slot.RunningHwnd = running ? hwnd : IntPtr.Zero;
                            slot.RunningDot.Visibility = running ? Visibility.Visible : Visibility.Collapsed;

                            if (slot.Item.Type == DockItemType.Group)
                            {
                                var runningTitles = RunningAppDetector.GetRunningChildTitles(slot.Item, snap);
                                string summary = runningTitles.Count > 0
                                    ? $"起動中: {string.Join(" / ", runningTitles)}"
                                    : string.Empty;
                                if (!string.Equals(slot.LastRunningSummary, summary, StringComparison.Ordinal))
                                {
                                    slot.LastRunningSummary = summary;
                                    slot.Element.ToolTip = string.IsNullOrEmpty(summary)
                                        ? CreateStyledToolTip(slot.Item.Title)
                                        : CreateStyledToolTip($"{slot.Item.Title}\n{summary}");
                                }
                            }
                        }
                    }
                    finally
                    {
                        _isRefreshingRunningApps = false;
                    }
                });
            });
    }

    private sealed class DockSlot
    {
        public DockItem? Item { get; }
        public FrameworkElement Element { get; }
        public bool IsIcon { get; }
        public double BaseSlotLength { get; }
        public double RestCenter { get; set; }
        public double CurrentScale { get; set; } = 1.0;
        public ScaleTransform ScaleTransform { get; }
        public TranslateTransform OffsetTransform { get; }
        public TranslateTransform BounceTransform { get; }
        public FrameworkElement? RunningDot { get; }
        public IntPtr RunningHwnd { get; set; }
        public string? LastRunningSummary { get; set; }

        public DockSlot(
            DockItem? item,
            FrameworkElement element,
            bool isIcon,
            double baseSlotLength,
            ScaleTransform scaleTransform,
            TranslateTransform offsetTransform,
            TranslateTransform bounceTransform,
            FrameworkElement? runningDot = null)
        {
            Item = item;
            Element = element;
            IsIcon = isIcon;
            BaseSlotLength = baseSlotLength;
            ScaleTransform = scaleTransform;
            OffsetTransform = offsetTransform;
            BounceTransform = bounceTransform;
            RunningDot = runningDot;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

