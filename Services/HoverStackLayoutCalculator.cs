using System;

namespace MacDockLauncher.Services;

public readonly record struct HoverStackLayout(int ColumnCount, int RowsPerColumn);

/// <summary>
/// ホバー展開スタックの表示列数・1列あたり行数を画面の空き高さから自動計算する係やで。
/// 1列に収まらへんほどアイテムが多いときは自動で2列・3列…と折り返すで！
/// </summary>
public static class HoverStackLayoutCalculator
{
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
}
