using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using MacDockLauncher.Models;
using MacDockLauncher.Services;
using MacDockLauncher.Views;
using Forms = System.Windows.Forms;

namespace MacDockLauncher;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private Forms.NotifyIcon? _trayIcon;
    private ConfigService _configService = null!;
    private DockConfig _config = null!;
    private DockWindow? _dockWindow;
    private SettingsWindow? _settingsWindow;
    private UpdateDialog? _updateDialog;

    protected override void OnStartup(StartupEventArgs e)
    {
        RegisterGlobalExceptionHandlers();
        DebugLogger.Info($"OnStartup (Debug={IsDebugBuild}, Args={string.Join(' ', e.Args)})");
        base.OnStartup(e);

        // アンインストールモード
        foreach (string arg in e.Args)
        {
            if (arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                InstallerWindow.RunUninstall();
                Shutdown();
                return;
            }
        }

        // セットアップ（インストーラ）モード: --install 引数 または ファイル名に "Setup" を含む場合
        string exeName = System.IO.Path.GetFileName(Environment.ProcessPath ?? string.Empty);
        bool isInstallerMode = Array.Exists(e.Args, a => a.Equals("--install", StringComparison.OrdinalIgnoreCase)) ||
                               exeName.Contains("Setup", StringComparison.OrdinalIgnoreCase);
        if (isInstallerMode)
        {
            var installer = new InstallerWindow();
            installer.Closed += (_, _) => Shutdown();
            installer.Show();
            return;
        }

        _singleInstanceMutex = new Mutex(true, "MacDockLauncher_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "MacDockLauncher はすでに起動しています。\nタスクトレイまたは画面端からご利用ください。",
                "MacDockLauncher",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _configService = new ConfigService();
        _config = _configService.Load();

        // 前回のアップデート一時ダウンロードフォルダを裏で静かにお掃除
        _ = Task.Run(AutoUpdateService.CleanupOldDownloads);

        // 【隠しコマンド③】起動引数 --onokai を付けて起動したら、院内専用ツール群を自動で仕込むで！
        if (Array.Exists(e.Args, a => a.Equals("--onokai", StringComparison.OrdinalIgnoreCase)))
        {
            int added = DefaultPresetService.AppendInternalHospitalItems(_config.Items);
            if (added > 0)
            {
                _configService.Save(_config);
                DebugLogger.Info($"Hidden preset (--onokai) appended {added} items.");
            }
        }

        _dockWindow = new DockWindow(_configService, _config, OpenSettings, ExitApplication, ShowUpdateDialog);
        // 設定画面を開いたままDock側でグループ化・並び替えしても消えんようにリアルタイム同期するで！
        _dockWindow.ItemsChangedOnDock += latestItems =>
        {
            _config.Items = latestItems;
            _settingsWindow?.SyncItemsFromDock(latestItems);
        };
        _dockWindow.ShowInitialPeek();

        InitializeTrayIcon();
    }

    private void InitializeTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Text = "MacDockLauncher - 画面端マウスオーバーで表示",
            Icon = CreateTrayIconBitmap(),
            Visible = true
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Dockを表示", null, (_, _) => _dockWindow?.ShowDock());

        var edgeMenu = new Forms.ToolStripMenuItem("配置位置");
        edgeMenu.DropDownItems.Add("上端 (Top)", null, (_, _) => ChangeEdge(DockEdge.Top));
        edgeMenu.DropDownItems.Add("下端 (Bottom)", null, (_, _) => ChangeEdge(DockEdge.Bottom));
        edgeMenu.DropDownItems.Add("左端 (Left)", null, (_, _) => ChangeEdge(DockEdge.Left));
        edgeMenu.DropDownItems.Add("右端 (Right)", null, (_, _) => ChangeEdge(DockEdge.Right));
        menu.Items.Add(edgeMenu);

        menu.Items.Add("設定...", null, (_, _) => OpenSettings());
        menu.Items.Add("🔄 アップデートを確認...", null, (_, _) => _ = CheckForUpdatesManuallyAsync());
        menu.Items.Add("❓ ヘルプ（使い方）", null, (_, _) => HelpService.OpenHelp());
        menu.Items.Add("📝 デバッグログを開く", null, (_, _) => OpenDebugLog());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("終了", null, (_, _) => ExitApplication());

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => OpenSettings();
    }

    private void ChangeEdge(DockEdge edge)
    {
        _config.Edge = edge;
        _configService.Save(_config);
        _dockWindow?.ApplyConfig(_config, showImmediately: true);
    }

    public void OpenSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        bool isSaved = false;
        _dockWindow?.SetPreviewMode(true);
        _settingsWindow = new SettingsWindow(
            _configService,
            _config,
            onPreview: (previewConfig, visualOnly) =>
            {
                _dockWindow?.ApplyPreviewConfig(previewConfig, visualOnly);
            },
            onSaved: updatedConfig =>
            {
                isSaved = true;
                _config = updatedConfig;
                _configService.Save(_config);
                _dockWindow?.SetPreviewMode(false);
                _dockWindow?.ApplyConfig(_config, showImmediately: true);
            },
            onOpenUpdateDialog: ShowUpdateDialog);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            _dockWindow?.SetPreviewMode(false);
            if (!isSaved)
            {
                IconExtractor.ClearCache();
                _dockWindow?.ApplyConfig(_config, showImmediately: _config.AlwaysVisible);
                if (!_config.AlwaysVisible)
                {
                    _dockWindow?.HideDock();
                }
            }
        };
        _settingsWindow.Show();
    }

    private static bool IsDebugBuild
    {
        get
        {
#if DEBUG
            return true;
#else
            return false;
#endif
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            DebugLogger.Error("DispatcherUnhandledException", args.Exception);
            // アプリが唐突に落ちないようにガード
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                DebugLogger.Error($"AppDomain.UnhandledException (IsTerminating={args.IsTerminating})", ex);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            DebugLogger.Error("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
    }

    private static void OpenDebugLog()
    {
        try
        {
            string path = DebugLogger.LogFilePath;
            if (!System.IO.File.Exists(path))
            {
                DebugLogger.Info("Debug log opened by user.");
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"ログを開けませんでした。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void ShowUpdateDialog(UpdateCheckResult result)
    {
        if (_updateDialog is { IsVisible: true })
        {
            _updateDialog.Activate();
            return;
        }

        _updateDialog = new UpdateDialog(
            result,
            exitForUpdate: ExitApplication,
            onSkipVersion: skippedVer =>
            {
                _config.SkippedUpdateVersion = skippedVer;
                _configService.Save(_config);
            });
        _updateDialog.Closed += (_, _) => _updateDialog = null;
        _updateDialog.Show();
    }

    private async Task CheckForUpdatesManuallyAsync()
    {
        UpdateCheckResult result = await UpdateCheckService.CheckForUpdateAsync();
        if (result.HasUpdate)
        {
            ShowUpdateDialog(result);
        }
        else
        {
            MessageBox.Show(
                $"お使いの MacDockLauncher ({UpdateCheckService.GetCurrentVersionDisplay()}) は最新バージョンです。",
                "アップデート確認",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void ExitApplication()
    {
        _updateDialog?.Close();
        _updateDialog = null;
        _trayIcon?.Dispose();
        _trayIcon = null;
        _dockWindow?.CloseCleanly();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    private static Icon CreateTrayIconBitmap()
    {
        try
        {
            var streamInfo = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (streamInfo?.Stream is not null)
            {
                using var s = streamInfo.Stream;
                return new Icon(s, new System.Drawing.Size(32, 32));
            }
        }
        catch
        {
            // フォールバック
        }

        string? exePath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exePath))
        {
            Icon? assoc = Icon.ExtractAssociatedIcon(exePath);
            if (assoc is not null)
            {
                return assoc;
            }
        }

        return SystemIcons.Application;
    }
}

