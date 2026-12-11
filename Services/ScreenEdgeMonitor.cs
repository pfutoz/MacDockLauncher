using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using MacDockLauncher.Models;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace MacDockLauncher.Services;

/// <summary>
/// 画面端へのマウスカーソル進入およびDock領域からの離脱を低負荷で監視します。
/// </summary>
public sealed class ScreenEdgeMonitor : IDisposable
{
    private const int TriggerThicknessPx = 5;
    private readonly DispatcherTimer _pollTimer;
    private readonly Func<DockConfig> _getConfig;
    private readonly Func<bool> _isDockVisible;
    private readonly Func<Drawing.Rectangle> _getDockPhysicalBounds;

    private DateTime? _edgeEnteredAt;
    private DateTime? _dockLeftAt;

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

    private void OnTick(object? sender, EventArgs e)
    {
        Drawing.Point cursor = GetCursorPhysicalPosition();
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

        DockConfig config = _getConfig();
        if (config.AlwaysVisible)
        {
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
            bool inTrigger = IsCursorInTriggerZone(cursor, bounds, config.Edge);
            if (inTrigger)
            {
                _edgeEnteredAt ??= DateTime.UtcNow;
                if ((DateTime.UtcNow - _edgeEnteredAt.Value).TotalMilliseconds >= config.ShowDelayMs)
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
            // 拡大アニメーションやツールチップ分の余裕マージンを持たせる
            dockRect.Inflate(28, 28);
            bool insideDock = dockRect.Contains(cursor) || IsCursorInTriggerZone(cursor, bounds, config.Edge);

            if (!insideDock)
            {
                _dockLeftAt ??= DateTime.UtcNow;
                if ((DateTime.UtcNow - _dockLeftAt.Value).TotalMilliseconds >= config.HideDelayMs)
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

    private static bool IsCursorInTriggerZone(Drawing.Point cursor, Drawing.Rectangle screen, DockEdge edge)
    {
        return edge switch
        {
            DockEdge.Top => cursor.X >= screen.Left && cursor.X <= screen.Right &&
                            cursor.Y >= screen.Top && cursor.Y <= screen.Top + TriggerThicknessPx,
            DockEdge.Bottom => cursor.X >= screen.Left && cursor.X <= screen.Right &&
                               cursor.Y >= screen.Bottom - TriggerThicknessPx && cursor.Y <= screen.Bottom,
            DockEdge.Left => cursor.Y >= screen.Top && cursor.Y <= screen.Bottom &&
                             cursor.X >= screen.Left && cursor.X <= screen.Left + TriggerThicknessPx,
            DockEdge.Right => cursor.Y >= screen.Top && cursor.Y <= screen.Bottom &&
                              cursor.X >= screen.Right - TriggerThicknessPx && cursor.X <= screen.Right,
            _ => false
        };
    }

    public void Dispose()
    {
        _pollTimer.Stop();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);
}

