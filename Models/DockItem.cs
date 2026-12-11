using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace MacDockLauncher.Models;

/// <summary>Dockに登録できるアイテムの種別</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockItemType
{
    /// <summary>実行ファイル(.exe/.bat/.lnk/.appref-ms等)やWindows管理ツール</summary>
    App,
    /// <summary>ローカルフォルダまたはネットワーク共有フォルダ(\\server\share)</summary>
    Folder,
    /// <summary>WebサイトURL（ファビコン自動取得対象）</summary>
    Url,
    /// <summary>アイコン間に表示する視覚的な区切り線</summary>
    Separator,
    /// <summary>複数アイテムを2x2ミニアイコンでまとめるMacフォルダ風グループ</summary>
    Group
}

/// <summary>
/// Dock上に表示される1つのアイコン（または区切り線・グループ）を表すデータモデルです。
/// </summary>
public sealed class DockItem
{
    /// <summary>内部ドラッグ並び替えやグループ参照に使う一意ID</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>アイテムの種別</summary>
    public DockItemType Type { get; set; } = DockItemType.App;
    /// <summary>ツールチップやポップアップに表示するラベル名</summary>
    public string Title { get; set; } = string.Empty;
    /// <summary>起動対象のファイルパス・フォルダパス・URL・URI（ms-settings:等）</summary>
    public string TargetPath { get; set; } = string.Empty;
    /// <summary>アプリ起動時に渡すコマンドライン引数（例: shell:RecycleBinFolder）</summary>
    public string Arguments { get; set; } = string.Empty;
    /// <summary>起動時の作業ディレクトリ（未指定時は対象ファイルの親フォルダを使用）</summary>
    public string WorkingDirectory { get; set; } = string.Empty;
    /// <summary>trueの場合、UAC昇格（Verb = "runas"）で管理者権限起動する</summary>
    public bool RunAsAdmin { get; set; }
    /// <summary>ユーザー指定のカスタムアイコン画像パス（未指定時は自動抽出）</summary>
    public string CustomIconPath { get; set; } = string.Empty;
    /// <summary>Type == Group のときに内包する子アイテム一覧</summary>
    public List<DockItem> Children { get; set; } = new();

    /// <summary>設定画面での編集キャンセルに対応するためのディープコピーを生成します。</summary>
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
        Children = Children?.Select(c => c.Clone()).ToList() ?? new List<DockItem>()
    };
}
