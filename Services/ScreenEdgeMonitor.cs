using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using MacDockLauncher.Models;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace MacDockLauncher.Services;

/// <summary>
/// 画面端へのカーソル進入・フリックの勢い・誤爆ガード（左右の角除外＆左ドラッグ抑止）・
/// デスクトップ見えてるときの自動出現を低負荷で見張ってる番人クラスやで。
/// </summary>
public sealed class ScreenEdgeMonitor : IDisposable
{
    /// <summary>画面のほんまの端っこ判定幅（2pxに絞ることでタブや×ボタンでの誤爆を防いでんねん）</summary>
    public const int TriggerThicknessPx = 2;

    /// <summary>画面の両端（角）を無視する割合（各18%：右上の×ボタンとか左端タブで勝手に飛び出したらうざいやろ？）</summary>
    public const double CornerExcludeRatio = 0.18;

    /// <summary>「よしDock呼ぶで！」って勢いよく振り上げた（フリック）とみなす速度ライン（物理px/秒）</summary>
    public const double FlickSpeedThresholdPxPerSec = 650.0;

    private readonly DispatcherTimer _pollTimer;
    private readonly Func<DockConfig> _getConfig;
    private readonly Func<bool> _isDockVisible;
    private readonly Func<Drawing.Rectangle> _getDockPhysicalBounds;

    private Drawing.Point? _prevCursor;
    private DateTime _prevTickUtc = DateTime.UtcNow;
    private double _recentPeakApproachSpeed;
    private DateTime _peakSpeedTimestampUtc = DateTime.MinValue;

    private DateTime? _edgeEnteredAt;
    private DateTime? _dockLeftAt;
    private bool _wasDesktopActive;

    public bool IsPaused { get; set; }

    public event Action? RequestShow;
    public event Action? RequestHide;
    public event Action<Drawing.Point>? CursorMoved;

    public ScreenEdgeMonitor(
        Func<DockConfig> getConfig,
        Func<bool> isDockVisible,
        Func<Drawing.Rectangle> getDockPhysicalBounds)
    {
        _getConfig = getConfig;
        _isDockVisible = isDockVisible;
        _getDockPhysicalBounds = getDockPhysicalBounds;

        _pollTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(25)
        };
        _pollTimer.Tick += OnTick;
    }

    public void Start() => _pollTimer.Start();

    public void Stop() => _pollTimer.Stop();

    public static Forms.Screen GetTargetScreen(int monitorIndex)
    {
        Forms.Screen[] screens = Forms.Screen.AllScreens;
        if (screens.Length == 0)
        {
            return Forms.Screen.PrimaryScreen!;
        }

        if (monitorIndex >= 0 && monitorIndex < screens.Length)
        {
            return screens[monitorIndex];
        }

        return Forms.Screen.PrimaryScreen ?? screens[0];
    }

    public static Drawing.Point GetCursorPhysicalPosition()
    {
        GetCursorPos(out POINT pt);
        return new Drawing.Point(pt.X, pt.Y);
    }

    /// <summary>
    /// Win32 EnumDisplaySettingsW を使って、DPIスケーリングに騙されへん「正真正銘のモニタ物理解像度」を取得するで！
    /// （WinFormsの Screen.Bounds は125%環境で1920x1080が2400x1350に化けることがあるからな！）
    /// </summary>
    public static (int Width, int Height) GetMonitorNativeResolution(Forms.Screen screen)
    {
        try
        {
            var dm = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
            if (EnumDisplaySettingsW(screen.DeviceName, ENUM_CURRENT_SETTINGS, ref dm) &&
                dm.dmPelsWidth > 0 && dm.dmPelsHeight > 0)
            {
                return (dm.dmPelsWidth, dm.dmPelsHeight);
            }
        }
        catch
        {
            // 取得失敗時は Screen.Bounds へフォールバック
        }

        return (screen.Bounds.Width, screen.Bounds.Height);
    }

    /// <summary>
    /// 画面端のトリガーゾーン内かを判定します（角除外ON時は主軸両端18%を除外）。
    /// </summary>
    public static bool IsCursorInTriggerZone(
        Drawing.Point cursor,
        Drawing.Rectangle screen,
        DockEdge edge,
        bool excludeCorners = true)
    {
        int xMargin = excludeCorners ? (int)Math.Round(screen.Width * CornerExcludeRatio) : 0;
        int yMargin = excludeCorners ? (int)Math.Round(screen.Height * CornerExcludeRatio) : 0;

        return edge switch
        {
            DockEdge.Top => cursor.X >= screen.Left + xMargin && cursor.X <= screen.Right - xMargin &&
                            cursor.Y >= screen.Top && cursor.Y <= screen.Top + TriggerThicknessPx,
            DockEdge.Bottom => cursor.X >= screen.Left + xMargin && cursor.X <= screen.Right - xMargin &&
                               cursor.Y >= screen.Bottom - TriggerThicknessPx && cursor.Y <= screen.Bottom,
            DockEdge.Left => cursor.Y >= screen.Top + yMargin && cursor.Y <= screen.Bottom - yMargin &&
                             cursor.X >= screen.Left && cursor.X <= screen.Left + TriggerThicknessPx,
            DockEdge.Right => cursor.Y >= screen.Top + yMargin && cursor.Y <= screen.Bottom - yMargin &&
                              cursor.X >= screen.Right - TriggerThicknessPx && cursor.X <= screen.Right,
            _ => false
        };
    }

    /// <summary>
    /// 前フレームから現在フレームへの移動量から、指定した画面端へ向かう垂直方向速度（px/秒）を算出します。
    /// </summary>
    public static double CalculateApproachSpeed(Drawing.Point prev, Drawing.Point curr, double dtSeconds, DockEdge edge)
    {
        if (dtSeconds <= 0.0005)
        {
            return 0.0;
        }

        double deltaTowardEdge = edge switch
        {
            DockEdge.Top => prev.Y - curr.Y,
            DockEdge.Bottom => curr.Y - prev.Y,
            DockEdge.Left => prev.X - curr.X,
            DockEdge.Right => curr.X - prev.X,
            _ => 0.0
        };

        return deltaTowardEdge > 0 ? deltaTowardEdge / dtSeconds : 0.0;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        DateTime now = DateTime.UtcNow;
        double dt = Math.Max(0.001, (now - _prevTickUtc).TotalSeconds);
        _prevTickUtc = now;

        Drawing.Point cursor = GetCursorPhysicalPosition();
        DockConfig config = _getConfig();

        // 直近120msの端方向ピーク進入速度を記録（端で減速する直前のフリック勢いを正確に捉える）
        if (_prevCursor.HasValue)
        {
            double speed = CalculateApproachSpeed(_prevCursor.Value, cursor, dt, config.Edge);
            if (speed >= _recentPeakApproachSpeed || (now - _peakSpeedTimestampUtc).TotalMilliseconds > 120)
            {
                _recentPeakApproachSpeed = speed;
                _peakSpeedTimestampUtc = now;
            }
        }
        _prevCursor = cursor;

        bool visible = _isDockVisible();
        if (visible)
        {
            CursorMoved?.Invoke(cursor);
        }

        if (IsPaused)
        {
            _edgeEnteredAt = null;
            _dockLeftAt = null;
            return;
        }

        // ピン留めモードまたはデスクトップ表示時（コンテキスト認識）は自動表示を維持
        bool desktopActive = config.ShowOnDesktop && IsDesktopForeground(_wasDesktopActive);
        _wasDesktopActive = desktopActive;
        if (config.AlwaysVisible || desktopActive)
        {
            _dockLeftAt = null;
            if (!visible)
            {
                RequestShow?.Invoke();
            }
            return;
        }

        Forms.Screen screen = GetTargetScreen(config.MonitorIndex);
        Drawing.Rectangle bounds = screen.Bounds;

        if (!visible)
        {
            _dockLeftAt = null;

            // 誤爆ガード: ウィンドウ移動・リサイズ（Windowsスナップ等）中は出現を完全抑止
            // URLやファイルのドラッグ中は、画面端中央に少しホールド（350ms以上）したときのみ出現を許可する
            bool isLeftDown = IsLeftMouseButtonDown();
            if (config.ExcludeScreenCorners && isLeftDown && IsWindowMovingOrResizing())
            {
                _edgeEnteredAt = null;
                return;
            }

            bool inTrigger = IsCursorInTriggerZone(cursor, bounds, config.Edge, config.ExcludeScreenCorners);
            if (inTrigger)
            {
                // フリック速度検知: 勢いよく端に当てた場合はディレイ 0ms で即時出現（ドラッグ中は誤爆防止のため無効）
                bool isFlick = !isLeftDown &&
                               config.EnableFlickShow &&
                               _recentPeakApproachSpeed >= FlickSpeedThresholdPxPerSec &&
                               (now - _peakSpeedTimestampUtc).TotalMilliseconds <= 140;
                if (isFlick)
                {
                    _edgeEnteredAt = null;
                    _recentPeakApproachSpeed = 0;
                    RequestShow?.Invoke();
                    return;
                }

                // ゆっくり近づいた場合は設定ディレイ押し当てたときのみ出現（ドラッグ中は350ms以上ホールド）
                int requiredDelayMs = isLeftDown ? Math.Max(config.ShowDelayMs, 350) : config.ShowDelayMs;
                _edgeEnteredAt ??= now;
                if ((now - _edgeEnteredAt.Value).TotalMilliseconds >= requiredDelayMs)
                {
                    _edgeEnteredAt = null;
                    RequestShow?.Invoke();
                }
            }
            else
            {
                _edgeEnteredAt = null;
            }
        }
        else
        {
            _edgeEnteredAt = null;
            Drawing.Rectangle dockRect = _getDockPhysicalBounds();
            dockRect.Inflate(28, 28);
            bool insideDock = dockRect.Contains(cursor) ||
                              IsCursorInTriggerZone(cursor, bounds, config.Edge, excludeCorners: false);

            if (!insideDock)
            {
                _dockLeftAt ??= now;
                if ((now - _dockLeftAt.Value).TotalMilliseconds >= config.HideDelayMs)
                {
                    _dockLeftAt = null;
                    RequestHide?.Invoke();
                }
            }
            else
            {
                _dockLeftAt = null;
            }
        }
    }

    private static bool IsLeftMouseButtonDown() => (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;

    private static bool IsWindowMovingOrResizing()
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        return GetGUIThreadInfo(0, ref info) && (info.flags & GUI_INMOVESIZE) != 0;
    }

    /// <summary>
    /// 現在フォアグラウンドにあるウィンドウがデスクトップ（Progman / WorkerW / Shell_TrayWnd）かを判定します。
    /// </summary>
    private static bool IsDesktopForeground(bool wasDesktopActive)
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return true;
            }

            // デスクトップ表示中にDock自身がアクティブになっても直前のデスクトップ状態を維持する
            // （通常アプリ作業中にDockをクリックした場合はデスクトップ扱いしない）
            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == (uint)Environment.ProcessId)
            {
                return wasDesktopActive;
            }

            var sb = new StringBuilder(64);
            int len = GetClassName(hwnd, sb, sb.Capacity);
            if (len <= 0)
            {
                return false;
            }

            string cls = sb.ToString();
            return cls.Equals("Progman", StringComparison.OrdinalIgnoreCase) ||
                   cls.Equals("WorkerW", StringComparison.OrdinalIgnoreCase) ||
                   cls.Equals("Shell_TrayWnd", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _pollTimer.Stop();
    }

    private const int VK_LBUTTON = 0x01;
    private const int ENUM_CURRENT_SETTINGS = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODEW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        public short dmFormName0;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 31)]
        public short[] dmFormNameRest;
        public ushort dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsW(string? lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);
    private const uint GUI_INMOVESIZE = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
