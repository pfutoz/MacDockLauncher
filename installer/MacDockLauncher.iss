; =============================================================================
; MacDockLauncher Inno Setup 6 インストーラスクリプト
; ・一般ユーザー向けの単一EXE日本語ウィザードインストーラを生成するで！
; ・インストール時に「自分のみ（管理者権限不要）」か「すべてのユーザー」を選べるハイブリッド方式やで。
; =============================================================================

#ifndef MyAppVersion
  #define MyAppVersion "2.00"
#endif

#ifndef SourceDir
  #define SourceDir "..\release_stage\app"
#endif

#define MyAppName "MacDockLauncher"
#define MyAppPublisher "pfutoz"
#define MyAppURL "https://github.com/pfutoz/MacDockLauncher"
#define MyAppExeName "MacDockLauncher.exe"

[Setup]
; 固定AppId: 将来のバージョンアップ時に既存インストールを綺麗に上書き更新するためのIDやで
AppId={{8E9E4C5A-6B3F-4F2A-9D17-2F4A7C1D8B9E}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases

; ハイブリッド方式: デフォルトは管理者権限不要（ユーザー領域）、ウィザード画面で全ユーザー選択も可能
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes

; 64bit Windows 専用
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; モダンなウィザードUI＆アプリアイコン設定
WizardStyle=modern
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}

; LZMA2 高圧縮（単一EXEサイズを最小化）
Compression=lzma2/max
SolidCompression=yes

; 起動中アプリの自動クローズ補助
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}
RestartApplications=no

; 出力先（installer\MacDockLauncher_Setup.exe）
OutputDir=.
OutputBaseFilename=MacDockLauncher_Setup

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
japanese.TaskDesktop=デスクトップにショートカットを作成する
english.TaskDesktop=Create a desktop shortcut
japanese.TaskAutoStart=Windows 起動時に {#MyAppName} を自動で起動する
english.TaskAutoStart=Start {#MyAppName} automatically when Windows starts
japanese.LaunchAfter={#MyAppName} を今すぐ起動する
english.LaunchAfter=Launch {#MyAppName} now
japanese.GroupOptions=追加オプション:
english.GroupOptions=Additional options:

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktop}"; GroupDescription: "{cm:GroupOptions}"
Name: "autostart"; Description: "{cm:TaskAutoStart}"; GroupDescription: "{cm:GroupOptions}"

[Files]
; 自己完結型ビルド一式を丸ごと配置（dock_config.json は含まれないため既存ユーザー設定は保護されるで）
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autoprograms}\{#MyAppName}\{#MyAppName} をアンインストール"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
; HKA はユーザーモード時は HKCU、全ユーザーモード時は HKLM を自動選択してくれる賢い定数やで
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"""; Tasks: autostart; Flags: uninsdeletevalue
; 全ユーザーモードで自動起動登録するときは、旧ユーザーモードの HKCU 側エントリを掃除して二重登録を防ぐで
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "{#MyAppName}"; Tasks: autostart; Flags: deletevalue; Check: IsAdminInstallMode

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchAfter}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Flags: nowait runasoriginaluser; Check: ShouldAutoRelaunch

[Code]
// ボーダーレスのツールウィンドウとして常駐中の MacDockLauncher.exe を
// アップグレード／アンインストール前に確実に終了させ、ファイルロックを防ぐで！
procedure StopRunningMacDockLauncher();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM MacDockLauncher.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningMacDockLauncher();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningMacDockLauncher();
  Result := True;
end;

function ShouldAutoRelaunch(): Boolean;
begin
  Result := WizardSilent() and (ExpandConstant('{param:AUTOUPDATE|0}') = '1');
end;

