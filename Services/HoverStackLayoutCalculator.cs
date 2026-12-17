using System;

namespace MacDockLauncher.Services;

public readonly record struct HoverStackLayout(int ColumnCount, int RowsPerColumn);

public readonly record struct FanItemPose(double OffsetX, double OffsetY, double AngleDeg);

/// <summary>
/// HoverFan の表示列数・アイコンサイズ・macOS Fan風の扇状カーブ座標＆傾きを計算する係やで。
/// </summary>
public static class HoverStackLayoutCalculator
{
    public static double CalculateFanIconSize(double dockIconSize)
        => Math.Clamp(Math.Round(dockIconSize * 1.15), 40.0, 72.0);

    public static HoverStackLayout Calculate(
        int itemCount,
        double availableHeightDip,
        double rowHeightDip,
        int maxColumns = 5)
    {
        if (itemCount <= 0)
        {
            return new HoverStackLayout(1, 1);
        }

        double safeRowH = Math.Max(20.0, rowHeightDip);
        double safeAvailH = Math.Max(safeRowH, availableHeightDip);
        int maxRowsPerCol = Math.Max(1, (int)Math.Floor(safeAvailH / safeRowH));

        if (itemCount <= maxRowsPerCol)
        {
            return new HoverStackLayout(1, itemCount);
        }

        int columns = (int)Math.Ceiling((double)itemCount / maxRowsPerCol);
        columns = Math.Clamp(columns, 1, Math.Max(1, maxColumns));
        int rowsPerCol = (int)Math.Ceiling((double)itemCount / columns);
        return new HoverStackLayout(columns, Math.Max(1, rowsPerCol));
    }

    /// <summary>
    /// 単列 HoverFan 展開時の各アイテムの扇状カーブ座標（OffsetX, OffsetY）と傾き（AngleDeg）を算出します。
    /// index = 0 が Dock に最も近い根元、index = totalCount - 1 が先端です。
    /// </summary>
    public static FanItemPose CalculateFanItemPose(
        int index,
        int totalCount,
        double stepY,
        bool expandDownward,
        bool curveLeft)
    {
        if (totalCount <= 1 || index <= 0)
        {
            return new FanItemPose(0.0, 0.0, 0.0);
        }

        double t = Math.Clamp((double)index / (totalCount - 1), 0.0, 1.0);
        double maxCurveX = Math.Min(42.0, totalCount * 4.5);
        double maxAngleDeg = Math.Min(10.5, totalCount * 1.25);

        double offsetX = (t * t) * maxCurveX * (curveLeft ? -1.0 : 1.0);
        double offsetY = index * stepY * (expandDownward ? 1.0 : -1.0);
        double angleSign = (expandDownward == curveLeft) ? 1.0 : -1.0;
        double angleDeg = t * maxAngleDeg * angleSign;

        return new FanItemPose(offsetX, offsetY, angleDeg);
    }
}
