using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MacDockLauncher.Models;

/// <summary>Dockをどの画面の端に張り付けるか決めるやつやで</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockEdge
{
    /// <summary>画面の上端（Windowsのタスクバーとケンカせえへんから初期値はここやで）</summary>
    Top,
    /// <summary>画面の下端（昔ながらのMacのDockと同じ場所やな）</summary>
    Bottom,
    /// <summary>画面の左端（縦にシュッと並ぶサイドDockやで）</summary>
    Left,
    /// <summary>画面の右端（右利き派に人気のサイドDockやで）</summary>
    Right
}

/// <summary>Dock背景のすりガラス風テーマを選ぶやつや</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockTheme
{
    /// <summary>落ち着いたダーク半透明すりガラス（macOSっぽくてカッコええで）</summary>
    DarkGlass,
    /// <summary>明るい半透明すりガラス（爽やか派はこっちやな）</summary>
    LightGlass,
    /// <summary>2代目iMacのキャンディカラー：🍓 ストロベリー</summary>
    ImacStrawberry,
    /// <summary>2代目iMacのキャンディカラー：🫐 ブルーベリー</summary>
    ImacBlueberry,
    /// <summary>2代目iMacのキャンディカラー：🍊 タンジェリン</summary>
    ImacTangerine,
    /// <summary>2代目iMacのキャンディカラー：🍇 グレープ</summary>
    ImacGrape,
    /// <summary>2代目iMacのキャンディカラー：🍈 ライム</summary>
    ImacLime
}

/// <summary>アイコン背景およびフォルダ色に使えるカラー定義やで（絵文字・カッコ解説なしのシンプル表記）</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IconCandyColor
{
    None,
    DarkGlass,
    LightGlass,
    Strawberry,
    Blueberry,
    Tangerine,
    Grape,
    Lime,
    Gold,
    Slate
}

/// <summary>ディレクトリ（フォルダ）ショートカットのアイコン図案やで（フリー素材ベースのクリーンベクター）</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FolderIconShape
{
    SystemDefault,
    ClassicFolder,
    RoundedFolder,
    Documents,
    Cloud,
    Gear,
    Star,
    Download,
    Image,
    Code,
    Music,
    Archive
}

/// <summary>グループアイコンにマウスオーバーしたときの展開スタイルを選ぶやつやで</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GroupHoverStyle
{
    /// <summary>macOS Fan みたいな扇状カーブで飛び出す楽しい表示（初期値やで）</summary>
    Fan,
    /// <summary>すりガラスパネルの中にアイコンを整列させる見やすいグリッド表示や</summary>
    Grid,
    /// <summary>昔のMac OS X Stacksのリストみたいに縦一列でスッと選べる実用リスト表示やで</summary>
    List
}

/// <summary>自動アップデートの動作モードやで</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutoUpdateMode
{
    /// <summary>新バージョン検知時に確認ダイアログを出してワンクリック更新（デフォルト）</summary>
    Prompt,
    /// <summary>裏でダウンロード＆検証して自動で上書き更新・再起動するで</summary>
    SilentAuto,
    /// <summary>Dockのバージョン明滅だけでお知らせして手動更新に任せるで</summary>
    NotifyOnly
}

/// <summary>
/// dock_config.json にまるっと保存されるアプリ全体の設定モデルやで。
/// </summary>
public sealed class DockConfig
{
    /// <summary>Dockを張り付ける画面の端</summary>
    public DockEdge Edge { get; set; } = DockEdge.Top;
    /// <summary>マルチモニタのとき何番のディスプレイに出すか（0始まり・旧設定互換フォールバック用）</summary>
    public int MonitorIndex { get; set; } = 0;
    /// <summary>マルチモニタ識別用のWindowsデバイス名（例: \\.\DISPLAY1）。再起動で配列順が変わっても見失わないための識別子</summary>
    public string? MonitorDeviceName { get; set; }
    /// <summary>普段のアイコンサイズ（DIP単位）</summary>
    public double BaseIconSize { get; set; } = 48.0;
    /// <summary>マウス乗せたときの最大拡大倍率（最大4.5倍までアホほどデカくなるで！）</summary>
    public double MaxMagnification { get; set; } = 1.65;
    /// <summary>Mac風のホバー拡大アニメーションを使うかどうか</summary>
    public bool EnableMagnification { get; set; } = true;
    /// <summary>画面端にゆっくり触れたとき、何ms待ってから出すか（誤爆防止用やで）</summary>
    public int ShowDelayMs { get; set; } = 280;
    /// <summary>Dockからマウス離れたあと、何ms待ってからスッと引っ込むか</summary>
    public int HideDelayMs { get; set; } = 420;
    /// <summary>勝手に引っ込まんように常に表示しとくピン留めモードや</summary>
    public bool AlwaysVisible { get; set; } = false;
    /// <summary>画面端へ勢いよくシュッと振り上げたらディレイ0msで即出すフリック機能やで</summary>
    public bool EnableFlickShow { get; set; } = true;
    /// <summary>起動直後やデスクトップ見えてるときは邪魔にならんから自動で出しとくで</summary>
    public bool ShowOnDesktop { get; set; } = true;
    /// <summary>画面の左右の角（×ボタンやタブ付近18%）と左ドラッグ中は無視する誤爆ガードや</summary>
    public bool ExcludeScreenCorners { get; set; } = true;
    /// <summary>どこにおっても Ctrl+Shift+D で一発召喚できるホットキーやで</summary>
    public bool EnableGlobalHotkey { get; set; } = true;
    /// <summary>すりガラス背景の配色テーマ</summary>
    public DockTheme Theme { get; set; } = DockTheme.DarkGlass;
    /// <summary>全アイコン共通の背景カラー（個別に指定してへんアイコンに効くで）</summary>
    public IconCandyColor DefaultIconBackground { get; set; } = IconCandyColor.None;
    /// <summary>グループアイコンをホバーしたときの展開方式（FAN / グリッド / リスト）</summary>
    public GroupHoverStyle GroupHoverStyle { get; set; } = GroupHoverStyle.Fan;
    /// <summary>背景の透け具合（0.25〜0.98の範囲で調整できるで）</summary>
    public double BackgroundOpacity { get; set; } = 0.72;
    /// <summary>Dockの一番左（縦配置時は一番上）に「Windowsスタートボタン」を表示するかどうか</summary>
    public bool ShowStartButton { get; set; } = true;
    /// <summary>Dockの端（右から3番目）に「Windowsの設定」クイックハブを表示するかどうか</summary>
    public bool ShowWindowsSettings { get; set; } = true;
    /// <summary>Dockの端に「ごみ箱」（Windows標準と同じ機能）を表示するかどうか</summary>
    public bool ShowRecycleBin { get; set; } = true;
    /// <summary>Dockの端に「最近使ったファイル・サーバー」スタックを置くかどうか</summary>
    public bool ShowRecentStack { get; set; } = true;
    /// <summary>Dockの一番右（縦配置時は一番下）に「時計・通知・クイック設定トレイ」を表示するかどうか</summary>
    public bool ShowSystemTray { get; set; } = true;
    /// <summary>最近使った項目ウィンドウの1カテゴリあたり最大表示件数やで</summary>
    public int RecentMaxCount { get; set; } = 12;
    /// <summary>自動アップデートの動作モード（確認して更新 / 完全自動 / 通知のみ）</summary>
    public AutoUpdateMode AutoUpdateMode { get; set; } = AutoUpdateMode.Prompt;
    /// <summary>ユーザーが「このバージョンをスキップ」したバージョン文字列</summary>
    public string? SkippedUpdateVersion { get; set; }
    /// <summary>Dockに並んでるアイコン・グループ・区切り線の全リストや</summary>
    public List<DockItem> Items { get; set; } = new();
}

