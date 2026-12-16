using System;

namespace MacDockLauncher.Services;

/// <summary>
/// GPUの TranslateTransform / ScaleTransform にそのまま渡すための、
/// 各スロットの押し出し量と背景バーの拡大後サイズをまとめた結果やで。
/// </summary>
public sealed record MagnificationLayoutResult(
    double[] Offsets,
    double ExpandedTotalLength);

/// <summary>
/// Mac Dockみたいなヌルヌル拡大（Magnification）のサイズと、
/// レイアウト再計算なしでGPU描画するための押し出しオフセットを計算する純粋ロジックやで。
/// </summary>
public static class MagnificationCalculator
{
    /// <summary>
    /// マウス位置（未拡大の静止座標）に対して、各アイコンが目指すサイズ（px）を計算するで。
    /// 拡大後のズレた座標やなく静止中心座標を使うことで、高倍率のときのガビガビ発振を完全に防いでんねん。
    /// </summary>
    /// <param name="itemCenters">Dock主軸上の各アイコンの静止中心座標</param>
    /// <param name="mousePosition">Dock主軸上のマウス座標（範囲外なら null やで）</param>
    /// <param name="baseSize">基本アイコンサイズ</param>
    /// <param name="maxMagnification">最大拡大倍率（1.0〜4.5倍までイケるで）</param>
    /// <param name="enabled">拡大アニメーションがONかどうか</param>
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
        // 影響半径: 倍率が高いほど両隣もダイナミックに波打つように広げてんねん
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
                // 滑らかなコサインベル曲線 (0..1) でええ感じに膨らますで
                double ratio = (Math.Cos(Math.PI * distance / influenceRadius) + 1.0) * 0.5;
                double scale = 1.0 + (clampedMag - 1.0) * ratio;
                result[i] = baseSize * scale;
            }
        }

        return result;
    }

    /// <summary>
    /// 各スロットの未拡大サイズと今の倍率から、アイコン同士が重ならんように
    /// 真ん中基準で左右（上下）へスッと押し出す GPU TranslateTransform の量を計算するで。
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
