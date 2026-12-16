using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MacDockLauncher.Models;

/// <summary>Dockを張り付けるディスプレイの辺</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockEdge
{
    /// <summary>画面の上端（Windowsタスクバーと干渉しにくいため初期値）</summary>
    Top,
    /// <summary>画面の下端（Macの標準Dockと同じ配置）</summary>
    Bottom,
    /// <summary>画面の左端（縦並びサイドDock）</summary>
    Left,
    /// <summary>画面の右端（縦並びサイドDock）</summary>
    Right
}

/// <summary>Dock背景のすりガラス風テーマ</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockTheme
{
    /// <summary>暗い半透明すりガラス（macOS標準ダーク風）</summary>
    DarkGlass,
    /// <summary>明るい半透明すりガラス</summary>
    LightGlass
}

/// <summary>
/// dock_config.json に永続化されるアプリ全体の設定モデルです。
/// </summary>
public sealed class DockConfig
{
    /// <summary>Dockを張り付ける画面端</summary>
    public DockEdge Edge { get; set; } = DockEdge.Top;
    /// <summary>マルチモニタ環境でDockを表示するディスプレイ番号（0始まり）</summary>
    public int MonitorIndex { get; set; } = 0;
    /// <summary>通常時の基本アイコンサイズ（DIP単位）</summary>
    public double BaseIconSize { get; set; } = 48.0;
    /// <summary>マウスホバー時の最大拡大倍率（1.0で拡大なし）</summary>
    public double MaxMagnification { get; set; } = 1.65;
    /// <summary>Mac風ホバー拡大アニメーションの有効／無効</summary>
    public bool EnableMagnification { get; set; } = true;
    /// <summary>画面端にカーソルが触れてからDockが出現するまでの待ち時間（ms・ゆっくり操作時）</summary>
    public int ShowDelayMs { get; set; } = 280;
    /// <summary>Dock領域からカーソルが離れてから自動収納されるまでの待ち時間（ms）</summary>
    public int HideDelayMs { get; set; } = 420;
    /// <summary>自動収納せず常に表示するピン留めモード</summary>
    public bool AlwaysVisible { get; set; } = false;
    /// <summary>画面端へ勢いよく振り上げた（フリック）際にディレイ0msで即出現させる</summary>
    public bool EnableFlickShow { get; set; } = true;
    /// <summary>Windows起動直後やデスクトップ表示中は作業の邪魔にならないため自動表示する</summary>
    public bool ShowOnDesktop { get; set; } = true;
    /// <summary>画面の左右角（各18%：×ボタン・タブ領域）をトリガーから除外し、左ドラッグ中は出現を抑止する</summary>
    public bool ExcludeScreenCorners { get; set; } = true;
    /// <summary>どのアプリからでも Ctrl+Shift+D でDockを瞬間召喚・収納するグローバルホットキー</summary>
    public bool EnableGlobalHotkey { get; set; } = true;
    /// <summary>すりガラス背景の配色テーマ</summary>
    public DockTheme Theme { get; set; } = DockTheme.DarkGlass;
    /// <summary>Dock背景の不透明度（0.25〜0.98）</summary>
    public double BackgroundOpacity { get; set; } = 0.72;
    /// <summary>Dock端に「最近使ったファイル・サーバー・URL・アプリ」スタックを表示するか</summary>
    public bool ShowRecentStack { get; set; } = true;
    /// <summary>最近使った項目ウィンドウの1カテゴリあたり最大表示件数</summary>
    public int RecentMaxCount { get; set; } = 12;
    /// <summary>Dockに登録されたアイテム（アプリ・フォルダ・URL・区切り線・グループ）の一覧</summary>
    public List<DockItem> Items { get; set; } = new();
}

