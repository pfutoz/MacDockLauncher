using System;

namespace MacDockLauncher.Services;

/// <summary>
/// Dockの幅（左右配置時は高さ）がディスプレイ領域に収まるか計算した結果を表します。
/// </summary>
public sealed record DockLayoutMetrics(
    double EffectiveIconSize,
    double EffectiveMaxMagnification,
    double MaxContainerExtent,
    bool NeedsScroll);

/// <summary>
/// アイコン数が増えてディスプレイの表示幅（または高さ）が足りなくなったときの
/// 自動縮小スケーリングとスクロール切替を算出する純粋ロジックです。
/// </summary>
public static class DockLayoutCalculator
{
    /// <summary>自動縮小で許容する最小アイコンサイズ（これ以下は視認性確保のためスクロールへ移行）</summary>
    public const double MinIconSize = 24.0;

    /// <summary>ディスプレイ主軸に対するDockの最大占有率（画面端の余白を確保するため92%上限）</summary>
    public const double MaxScreenCoverageRatio = 0.92;

    /// <summary>
    /// 現在のアイテム数と画面サイズから、画面内に綺麗に収まる実効アイコンサイズ・拡大倍率・スクロール要否を算出します。
    /// </summary>
    /// <param name="screenExtentDip">対象ディスプレイの主軸サイズ（Top/Bottomなら幅、Left/Rightなら高さ・DIP単位）</param>
    /// <param name="iconCount">通常アイコン（グループ・最近スタック含む）の個数</param>
    /// <param name="separatorCount">区切り線の個数</param>
    /// <param name="baseIconSize">ユーザー設定の基本アイコンサイズ</param>
    /// <param name="maxMagnification">ユーザー設定の最大拡大倍率</param>
    public static DockLayoutMetrics Calculate(
        double screenExtentDip,
        int iconCount,
        int separatorCount,
        double baseIconSize,
        double maxMagnification)
    {
        double safeScreen = Math.Max(320.0, screenExtentDip);
        double maxContainerExtent = safeScreen * MaxScreenCoverageRatio;

        if (iconCount <= 0)
        {
            return new DockLayoutMetrics(baseIconSize, maxMagnification, maxContainerExtent, NeedsScroll: false);
        }

        // コンテナの左右余白（DockBorder Padding + RootGrid Margin相当）とセパレータ占有幅
        const double containerPadding = 48.0;
        const double itemSlotOverhead = 14.0; // BorderのPadding(4*2) + Margin(3*2)
        const double separatorExtent = 16.0;

        // 拡大アニメーション時に隣接アイコンが膨らむ分の余裕幅（超高倍率時は過度な基本サイズ縮小を避けるため上限キャップ）
        double magnificationReserve = Math.Min(baseIconSize * 2.0, Math.Max(0.0, (maxMagnification - 1.0) * baseIconSize * 1.1));
        double requiredExtent = containerPadding
                                + (separatorCount * separatorExtent)
                                + (iconCount * (baseIconSize + itemSlotOverhead))
                                + magnificationReserve;

        // 画面幅の92%以内に収まる場合は設定サイズをそのまま採用
        if (requiredExtent <= maxContainerExtent)
        {
            return new DockLayoutMetrics(baseIconSize, maxMagnification, maxContainerExtent, NeedsScroll: false);
        }

        // ① まずMac本来のDockと同じくアイコンサイズを自動縮小して全件を画面内へ収める
        double availableForIcons = maxContainerExtent - containerPadding - (separatorCount * separatorExtent);
        double scaledSize = (availableForIcons / iconCount) - itemSlotOverhead;

        if (scaledSize >= MinIconSize)
        {
            // 縮小時は拡大倍率もやや控えめに調整して画面端への飛び出しを防止
            double shrinkRatio = scaledSize / baseIconSize;
            double effectiveMag = 1.0 + (Math.Max(1.0, maxMagnification) - 1.0) * Math.Clamp(shrinkRatio, 0.45, 1.0);
            return new DockLayoutMetrics(
                Math.Round(scaledSize, 1),
                Math.Round(effectiveMag, 2),
                maxContainerExtent,
                NeedsScroll: false);
        }

        // ② 最小サイズ(24px)まで縮小しても収まらない超大量登録時は、最小サイズ固定＋ホイールスクロールへ移行
        return new DockLayoutMetrics(
            MinIconSize,
            Math.Min(maxMagnification, 1.35),
            maxContainerExtent,
            NeedsScroll: true);
    }
}
