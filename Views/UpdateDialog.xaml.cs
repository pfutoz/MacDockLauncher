using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using MacDockLauncher.Services;

namespace MacDockLauncher.Views;

public partial class UpdateDialog : Window
{
    private readonly UpdateCheckResult _update;
    private readonly Action _exitForUpdate;
    private readonly Action<string>? _onSkipVersion;
    private CancellationTokenSource? _cts;
    private bool _isDownloading;

    public UpdateDialog(
        UpdateCheckResult update,
        Action exitForUpdate,
        Action<string>? onSkipVersion = null)
    {
        InitializeComponent();

        _update = update;
        _exitForUpdate = exitForUpdate;
        _onSkipVersion = onSkipVersion;

        VersionSummaryText.Text = $"v{update.CurrentVersion}  →  v{update.LatestVersion}";
        FileSizeText.Text = update.InstallerSizeBytes is > 0
            ? $"インストーラサイズ: {AutoUpdateService.FormatBytes(update.InstallerSizeBytes.Value)}"
            : string.Empty;

        ReleaseNotesBox.Text = string.IsNullOrWhiteSpace(update.ReleaseNotes)
            ? $"MacDockLauncher v{update.LatestVersion} が GitHub に公開されています。\n「今すぐアップデート」を押すと、インストーラを自動ダウンロード・検証して上書き更新と再起動を行います。"
            : update.ReleaseNotes.Trim();

        if (!update.CanAutoUpdate)
        {
            UpdateNowBtn.IsEnabled = false;
            UpdateNowBtn.ToolTip = "このリリースには自動更新用インストーラ（MacDockLauncher_Setup.exe）が添付されていません。GitHub から手動でダウンロードしてください。";
            ProgressPanel.Visibility = Visibility.Visible;
            DownloadProgressBar.Visibility = Visibility.Collapsed;
            StatusText.Text = "※ このバージョンは自動更新用インストーラが未公開のため、「GitHub で開く」から手動更新してください。";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
        }

        if (_onSkipVersion is null)
        {
            SkipVersionBtn.Visibility = Visibility.Collapsed;
        }
    }

    private async void UpdateNowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloading || !_update.CanAutoUpdate)
        {
            return;
        }

        _isDownloading = true;
        _cts = new CancellationTokenSource();

        UpdateNowBtn.IsEnabled = false;
        SkipVersionBtn.IsEnabled = false;
        CloseOrCancelBtn.Content = "キャンセル";
        ProgressPanel.Visibility = Visibility.Visible;
        DownloadProgressBar.Visibility = Visibility.Visible;
        DownloadProgressBar.IsIndeterminate = false;
        DownloadProgressBar.Value = 0;
        StatusText.Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85));
        StatusText.Text = "ダウンロードを準備しています...";

        var progress = new Progress<UpdateDownloadProgress>(p =>
        {
            if (p.TotalBytes is > 0)
            {
                DownloadProgressBar.IsIndeterminate = false;
                DownloadProgressBar.Value = p.Percentage;
            }
            else
            {
                DownloadProgressBar.IsIndeterminate = true;
            }
            StatusText.Text = p.StatusText;
        });

        try
        {
            string installerPath = await AutoUpdateService.DownloadAndVerifyInstallerAsync(_update, progress, _cts.Token);
            DownloadProgressBar.IsIndeterminate = true;
            StatusText.Text = "インストーラを起動しています。まもなく自動で再起動します...";

            AutoUpdateService.LaunchInstaller(installerPath, silent: true);

            // インストーラへ制御を渡してアプリを正常終了（Mutex解放）
            await Task.Delay(250);
            _exitForUpdate();
            Close();
        }
        catch (OperationCanceledException)
        {
            ResetUiAfterStop("ダウンロードをキャンセルしました。", isError: false);
        }
        catch (Exception ex)
        {
            DebugLogger.Error("UpdateDialog.UpdateNowBtn_Click", ex);
            ResetUiAfterStop($"アップデートに失敗しました: {ex.Message}", isError: true);
        }
    }

    private void ResetUiAfterStop(string message, bool isError)
    {
        _isDownloading = false;
        _cts?.Dispose();
        _cts = null;

        UpdateNowBtn.IsEnabled = _update.CanAutoUpdate;
        SkipVersionBtn.IsEnabled = true;
        CloseOrCancelBtn.Content = "後で";
        DownloadProgressBar.IsIndeterminate = false;
        DownloadProgressBar.Value = 0;
        StatusText.Text = message;
        StatusText.Foreground = isError
            ? new SolidColorBrush(Color.FromRgb(185, 28, 28))
            : new SolidColorBrush(Color.FromRgb(71, 85, 105));
    }

    private void SkipVersionBtn_Click(object sender, RoutedEventArgs e)
    {
        _onSkipVersion?.Invoke(_update.LatestVersion);
        Close();
    }

    private void OpenGitHubBtn_Click(object sender, RoutedEventArgs e)
    {
        UpdateCheckService.OpenGitHubPage(_update.TargetUrl);
    }

    private void CloseOrCancelBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloading)
        {
            _cts?.Cancel();
            return;
        }
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        base.OnClosed(e);
    }
}
