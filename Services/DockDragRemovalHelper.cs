using System;

namespace MacDockLauncher.Services;

/// <summary>
/// Dockアイコンのドラッグ登録削除（ポフッ）の誤爆を防ぐための距離計算ヘルパーやで。
/// </summary>
public static class DockDragRemovalHelper
{
    /// <summary>Dock外周からこの距離（DIP）以上離れたら「離すと削除」モードになるしきい値</summary>
    public const double DefaultRemoveThresholdDip = 90.0;

    /// <summary>
    /// 点 (px, py) と矩形 [left, top, right, bottom] の最短ユークリッド距離を返します。
    /// 点が矩形内部にある場合は 0.0 を返します。
    /// </summary>
    public static double CalculateDistanceFromRect(
        double px,
        double py,
        double left,
        double top,
        double right,
        double bottom)
    {
        double dx = 0.0;
        if (px < left)
        {
            dx = left - px;
        }
        else if (px > right)
        {
            dx = px - right;
        }

        double dy = 0.0;
        if (py < top)
        {
            dy = top - py;
        }
        else if (py > bottom)
        {
            dy = py - bottom;
        }

        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static bool ShouldRemoveOnDrop(double distanceDip, double thresholdDip = DefaultRemoveThresholdDip)
        => distanceDip >= thresholdDip;
}
