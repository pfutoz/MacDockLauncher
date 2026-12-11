using System;

namespace MacDockLauncher.Services;

/// <summary>
/// Mac Dock風のアイコン拡大（Magnification）サイズを滑らかなコサイン曲線で計算します。
/// </summary>
public static class MagnificationCalculator
{
    /// <summary>
    /// 指定されたマウス位置に対して、各アイコンの目標サイズ（px）を算出します。
    /// </summary>
    /// <param name="itemCenters">Dock主軸上の各アイコン中心座標</param>
    /// <param name="mousePosition">Dock主軸上のマウス座標（範囲外の場合は null）</param>
    /// <param name="baseSize">基本アイコンサイズ</param>
    /// <param name="maxMagnification">最大拡大倍率（1.0〜2.5）</param>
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
        // 影響半径: 約2.6〜3.4アイコン分（高倍率ほど両隣もダイナミックに波打つMac Dock風カーブ）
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
}

