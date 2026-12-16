using System;

namespace MacDockLauncher.Services;

/// <summary>
/// GPUの TranslateTransform / ScaleTransform に渡すための、
/// 各スロットの押し出しオフセットと背景バーの拡大後主軸長さを表します。
/// </summary>
public sealed record MagnificationLayoutResult(
    double[] Offsets,
    double ExpandedTotalLength);

/// <summary>
/// Mac Dock風のアイコン拡大（Magnification）サイズと、
/// レイアウト再計算なしでGPU描画するための押し出しオフセットを算出する純粋ロジックです。
/// </summary>
public static class MagnificationCalculator
{
    /// <summary>
    /// 指定されたマウス位置（未拡大時の静止座標系）に対して、各アイコンの目標サイズ（px）を算出します。
    /// 拡大後の座標ではなく静止中心座標を使うことで、高倍率時のフィードバック発振（ガビガビ震え）を防ぎます。
    /// </summary>
    /// <param name="itemCenters">Dock主軸上の各アイコン静止中心座標</param>
    /// <param name="mousePosition">Dock主軸上のマウス座標（範囲外の場合は null）</param>
    /// <param name="baseSize">基本アイコンサイズ</param>
    /// <param name="maxMagnification">最大拡大倍率（1.0〜4.5）</param>
    /// <param name="enabled">拡大アニメーションが有効か</param>
    public static double[] CalculateSizes(
        double[] itemCenters,
        double? mousePosition,
        double baseSize,
        double maxMagnification,
        bool enabled)
    {
        var result = new double[itemCenters.Length];
        if (!enabled || mousePosition is null || maxMagnification <= 1.0)
        {
            Array.Fill(result, baseSize);
            return result;
        }

        double clampedMag = Math.Clamp(maxMagnification, 1.0, 4.5);
        // 影響半径: 高倍率ほど両隣もなだらかに連動して波打つMac Dock風カーブ
        double influenceRadius = baseSize * (2.6 + Math.Max(0.0, clampedMag - 1.5) * 0.3);
        double mouse = mousePosition.Value;

        for (int i = 0; i < itemCenters.Length; i++)
        {
            double distance = Math.Abs(itemCenters[i] - mouse);
            if (distance >= influenceRadius)
            {
                result[i] = baseSize;
            }
            else
            {
                // 滑らかなコサインベル曲線 (0..1)
                double ratio = (Math.Cos(Math.PI * distance / influenceRadius) + 1.0) * 0.5;
                double scale = 1.0 + (clampedMag - 1.0) * ratio;
                result[i] = baseSize * scale;
            }
        }

        return result;
    }

    /// <summary>
    /// 各スロットの未拡大時サイズと現在スケールから、アイコン同士が重ならないように
    /// 中央基準で左右（上下）へ滑らかに押し出す GPU TranslateTransform オフセットを算出します。
    /// </summary>
    /// <param name="slotBaseLengths">各スロット（アイコン・セパレータ）の未拡大時の主軸占有幅</param>
    /// <param name="slotScales">各スロットの現在スケール（セパレータは 1.0）</param>
    /// <param name="iconBaseSize">基本アイコンサイズ（拡大増加分の基準）</param>
    public static MagnificationLayoutResult CalculateOffsets(
        double[] slotBaseLengths,
        double[] slotScales,
        double iconBaseSize)
    {
        int n = slotBaseLengths.Length;
        var offsets = new double[n];
        if (n == 0)
        {
            return new MagnificationLayoutResult(offsets, 0.0);
        }

        // 未拡大時の各スロット中心座標と全体長
        double[] restCenters = new double[n];
        double restTotal = 0.0;
        for (int i = 0; i < n; i++)
        {
            restCenters[i] = restTotal + slotBaseLengths[i] * 0.5;
            restTotal += slotBaseLengths[i];
        }

        // 拡大後の各スロット占有幅と全体長
        double[] expandedLengths = new double[n];
        double expandedTotal = 0.0;
        for (int i = 0; i < n; i++)
        {
            double extra = Math.Max(0.0, (slotScales[i] - 1.0) * iconBaseSize);
            expandedLengths[i] = slotBaseLengths[i] + extra;
            expandedTotal += expandedLengths[i];
        }

        // 全体の中央がズレないよう左右対称に配置し、静止中心からの差分をGPUオフセットとして返す
        double startShift = (restTotal - expandedTotal) * 0.5;
        double cursor = startShift;
        for (int i = 0; i < n; i++)
        {
            double newCenter = cursor + expandedLengths[i] * 0.5;
            offsets[i] = newCenter - restCenters[i];
            cursor += expandedLengths[i];
        }

        return new MagnificationLayoutResult(offsets, expandedTotal);
    }
}
