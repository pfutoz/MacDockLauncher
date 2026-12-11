# MacDockLauncher

Windows 10 / 11 向けの **Mac Dock 風 プログラムランチャー**（C# / WPF / .NET 10）です。  
画面の端（上・下・左・右）に張り付き、マウスオーバーで滑らかにスライド出現・アイコン拡大（Magnification）し、離れると自動で収納されます。

## インストール（エンドユーザー向け）

- **`installer/MacDockLauncher_Setup.zip`** をダウンロード（GitHub画面右上の **Download raw file** ボタンから保存）して展開し、中の `MacDockLauncher_Setup.exe` をダブルクリックしてください。
  > ⚠️ GitHub のファイル一覧を右クリックで「名前を付けて保存」すると HTML ページが保存されて「ファイルが壊れています」と表示されるため、必ずファイル画面の **Download raw file** ボタンからダウンロードしてください。
- 整合性チェック用のハッシュ値は `installer/SHA256.txt` に記載しています。
- .NET ランタイム同梱の自己完結型インストーラのため、事前準備や管理者権限なしでインストールできます。
- スタートメニュー・デスクトップショートカット・Windowsスタートアップ自動起動・Windows「アプリと機能」からのアンインストールに対応しています。

## 主な機能

- **Mac Dock 風 UI & アニメーション**：半透明すりガラス背景（ダーク／ライト）、ホバー時の滑らかなアイコン拡大、クリック時のバウンス演出
- **画面4辺対応 & オーバーフロー自動回避**：上・下・左・右のどこでも配置可能。アイコンが増えて画面幅（高さ）が足りなくなると自動でサイズ縮小し、超大量登録時はマウスホイールで滑らかにスクロールできます
- **直感的な登録・編集**：`.exe` / `.lnk` / `.appref-ms`（ClickOnce）/ `.bat` / フォルダ / URL のドラッグ＆ドロップ登録、設定画面の「アプリ一覧から追加」タブ、**挿入位置ライン付きのドラッグ並び替え**、区切り線
- **URL ファビコン自動取得**：LANサイト・外部サイト両対応で自動キャッシュ
- **グループ化（Macフォルダ風）**：2×2ミニグリッドアイコン＋ポップアップ展開
- **最近使った項目（独立ウィンドウ）**：ファイル・サーバー（`\\server\share`）・URL・アプリの4カテゴリ整理、検索、「エクスプローラーで開く」、Dockへピン留め
- **Windows便利ツール＆フォルダ自動登録**：導入済みアプリ・Windows管理ツール・標準フォルダを自動検出してプリセット構築
- **ポータブル設定 JSON**：`dock_config.json` のエクスポート／インポート対応

## 操作マニュアル・仕様書

- [`仕様書/help.html`](仕様書/help.html)

## 開発・ビルド手順

```powershell
# 単体テスト
dotnet test Tests/MacDockLauncher.Tests/MacDockLauncher.Tests.csproj

# 軽量版（.NET 10 導入済みPC向け）
dotnet publish MacDockLauncher.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish

# 完全自己完結型インストーラ生成
dotnet publish MacDockLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o installer_build
Copy-Item installer_build\MacDockLauncher.exe installer\MacDockLauncher_Setup.exe -Force
```

