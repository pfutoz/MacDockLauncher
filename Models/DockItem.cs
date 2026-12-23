using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace MacDockLauncher.Models;

/// <summary>Dockに登録できるアイテムの種類やで</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockItemType
{
    /// <summary>実行ファイル(.exe/.bat/.lnk/.appref-ms等)やWindows管理ツール</summary>
    App,
    /// <summary>ローカルのフォルダとか共有フォルダ(\\server\share)</summary>
    Folder,
    /// <summary>WebサイトのURL（ファビコンも勝手に取ってくるで）</summary>
    Url,
    /// <summary>アイコンとアイコンの間をスッキリ分ける区切り線や</summary>
    Separator,
    /// <summary>複数のアイテムを2x2のミニアイコンでまとめるMac風グループやで</summary>
    Group
}

/// <summary>グループ内アイコンの並び順（ソート方法）を選ぶやつやで</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GroupSortOrder
{
    /// <summary>手動で並べた順番（初期値）</summary>
    Manual,
    /// <summary>名前順（A→Z / あ→ん）</summary>
    NameAsc,
    /// <summary>名前逆順（Z→A / ん→あ）</summary>
    NameDesc,
    /// <summary>種類別（アプリ → フォルダ → URL、同種内は名前順）</summary>
    TypeThenName
}

/// <summary>
/// Dockの上に並ぶ1個分のアイコン（または区切り線・グループ）のデータやで。
/// </summary>
public sealed class DockItem
{
    /// <summary>ドラッグ並び替えとかグループ参照に使う重複せえへんIDや</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>アイテムの種別</summary>
    public DockItemType Type { get; set; } = DockItemType.App;
    /// <summary>マウス乗せたときのツールチップに出る名前やで</summary>
    public string Title { get; set; } = string.Empty;
    /// <summary>起動したいファイルのパス・フォルダ・URL・URI（ms-settings:とか）</summary>
    public string TargetPath { get; set; } = string.Empty;
    /// <summary>アプリ起動するときに渡す引数（ゴミ箱開くときの shell:RecycleBinFolder とかやな）</summary>
    public string Arguments { get; set; } = string.Empty;
    /// <summary>起動時の作業フォルダ（空っぽなら実行ファイルの親フォルダを使うで）</summary>
    public string WorkingDirectory { get; set; } = string.Empty;
    /// <summary>trueにしたら管理者権限（RunAs）でUAC出して起動するで</summary>
    public bool RunAsAdmin { get; set; }
    /// <summary>お気に入りの画像アイコンを自前で指定したいときのパスや</summary>
    public string CustomIconPath { get; set; } = string.Empty;
    /// <summary>Type == Group のときに内包する子アイテム一覧やで</summary>
    public List<DockItem> Children { get; set; } = new();
    /// <summary>グループ個別のホバー表示形式（null のときは「自動」＝全体設定に従うで！）</summary>
    public GroupHoverStyle? HoverStyleOverride { get; set; }
    /// <summary>グループ個別のアイコン並び順（ソート方法）やで</summary>
    public GroupSortOrder SortOrder { get; set; } = GroupSortOrder.Manual;
    /// <summary>アイコン個別の背景色（null のときは全体設定の DefaultIconBackground に従うで）</summary>
    public IconCandyColor? IconBackgroundColor { get; set; }
    /// <summary>フォルダショートカットのカスタム色（None かつ SystemDefault のときはOS標準フォルダアイコンやで）</summary>
    public IconCandyColor FolderColor { get; set; } = IconCandyColor.None;
    /// <summary>フォルダショートカットのカスタム形状・図案やで</summary>
    public FolderIconShape FolderShape { get; set; } = FolderIconShape.SystemDefault;

    /// <summary>設定画面で「やっぱキャンセル！」したときに元に戻せるよう丸ごとコピー作るで。</summary>
    public DockItem Clone() => new()
    {
        Id = Id,
        Type = Type,
        Title = Title,
        TargetPath = TargetPath,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        RunAsAdmin = RunAsAdmin,
        CustomIconPath = CustomIconPath,
        Children = Children?.Select(c => c.Clone()).ToList() ?? new List<DockItem>(),
        HoverStyleOverride = HoverStyleOverride,
        SortOrder = SortOrder,
        IconBackgroundColor = IconBackgroundColor,
        FolderColor = FolderColor,
        FolderShape = FolderShape
    };
}
