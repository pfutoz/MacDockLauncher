using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MacDockLauncher.Models;
using MacDockLauncher.Services;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace MacDockLauncher.Views;

public partial class SettingsWindow : Window
{
    private readonly ConfigService _configService;
    private readonly Action<DockConfig, bool>? _onPreview;
    private readonly Action<DockConfig> _onSaved;
    private readonly Action<UpdateCheckResult>? _onOpenUpdateDialog;
    private readonly DockConfig _workingConfig;
    private Forms.Screen[] _availableScreens = Array.Empty<Forms.Screen>();
    private List<InstalledAppRow> _taskbarApps = new();
    private List<InstalledAppRow> _startupApps = new();
    private List<InstalledAppRow> _startMenuApps = new();
    private List<PopularSiteRow> _popularSites = new();
    private bool _isPopulating;
    private int _secretClickCount;
    private DateTime _lastSecretClickUtc = DateTime.MinValue;

    public SettingsWindow(
        ConfigService configService,
        DockConfig currentConfig,
        Action<DockConfig, bool>? onPreview,
        Action<DockConfig> onSaved,
        Action<UpdateCheckResult>? onOpenUpdateDialog = null)
    {
        InitializeComponent();

        _configService = configService;
        _onPreview = onPreview;
        _onSaved = onSaved;
        _onOpenUpdateDialog = onOpenUpdateDialog;
        _workingConfig = CloneConfig(currentConfig);

        PopulateControls();
        InitializePopularSites();
        LoadInstalledAppsAsync();
    }

    private void PopulateControls()
    {
        _isPopulating = true;
        try
        {
            EdgeCombo.ItemsSource = new[]
            {
                new EnumChoice<DockEdge>(DockEdge.Top, "上端 (Top)"),
                new EnumChoice<DockEdge>(DockEdge.Bottom, "下端 (Bottom)"),
                new EnumChoice<DockEdge>(DockEdge.Left, "左端 (Left)"),
                new EnumChoice<DockEdge>(DockEdge.Right, "右端 (Right)")
            };
            EdgeCombo.DisplayMemberPath = nameof(EnumChoice<DockEdge>.Label);
            EdgeCombo.SelectedIndex = Array.IndexOf(new[] { DockEdge.Top, DockEdge.Bottom, DockEdge.Left, DockEdge.Right }, _workingConfig.Edge);

            _availableScreens = Forms.Screen.AllScreens;
            var monitorList = _availableScreens.Select((s, idx) =>
            {
                (int w, int h) = ScreenEdgeMonitor.GetMonitorNativeResolution(s);
                return $"ディスプレイ {idx + 1}{(s.Primary ? " (メイン)" : "")} - {w}x{h}";
            }).ToList();
            MonitorCombo.ItemsSource = monitorList;
            int resolvedScreenIdx = ScreenEdgeMonitor.ResolveScreenIndex(
                Array.ConvertAll(_availableScreens, s => (s.DeviceName, s.Primary)),
                _workingConfig.MonitorIndex,
                _workingConfig.MonitorDeviceName);
            MonitorCombo.SelectedIndex = Math.Clamp(resolvedScreenIdx, 0, Math.Max(0, monitorList.Count - 1));

            var themeChoices = new[]
            {
                new EnumChoice<DockTheme>(DockTheme.DarkGlass, "ダークグラス"),
                new EnumChoice<DockTheme>(DockTheme.LightGlass, "ライトグラス"),
                new EnumChoice<DockTheme>(DockTheme.ImacStrawberry, "ストロベリー"),
                new EnumChoice<DockTheme>(DockTheme.ImacBlueberry, "ブルーベリー"),
                new EnumChoice<DockTheme>(DockTheme.ImacTangerine, "タンジェリン"),
                new EnumChoice<DockTheme>(DockTheme.ImacGrape, "グレープ"),
                new EnumChoice<DockTheme>(DockTheme.ImacLime, "ライム")
            };
            ThemeCombo.ItemsSource = themeChoices;
            ThemeCombo.DisplayMemberPath = nameof(EnumChoice<DockTheme>.Label);
            int themeIdx = Array.FindIndex(themeChoices, c => c.Value == _workingConfig.Theme);
            ThemeCombo.SelectedIndex = themeIdx >= 0 ? themeIdx : 0;

            var iconBgChoices = FolderIconRenderer.IconBackgroundChoices
                .Select(c => new EnumChoice<IconCandyColor>(c.Value, c.Label))
                .ToArray();
            IconBgCombo.ItemsSource = iconBgChoices;
            IconBgCombo.DisplayMemberPath = nameof(EnumChoice<IconCandyColor>.Label);
            int iconBgIdx = Array.FindIndex(iconBgChoices, c => c.Value == _workingConfig.DefaultIconBackground);
            IconBgCombo.SelectedIndex = iconBgIdx >= 0 ? iconBgIdx : 0;

            GroupHoverStyleCombo.ItemsSource = new[]
            {
                new EnumChoice<GroupHoverStyle>(GroupHoverStyle.Fan, "FAN（扇状カーブ・デフォルト）"),
                new EnumChoice<GroupHoverStyle>(GroupHoverStyle.Grid, "グリッド（アイコン整列パネル）"),
                new EnumChoice<GroupHoverStyle>(GroupHoverStyle.List, "リスト（Mac OS X Stacksリスト風）")
            };
            GroupHoverStyleCombo.DisplayMemberPath = nameof(EnumChoice<GroupHoverStyle>.Label);
            GroupHoverStyleCombo.SelectedIndex = _workingConfig.GroupHoverStyle switch
            {
                GroupHoverStyle.Grid => 1,
                GroupHoverStyle.List => 2,
                _ => 0
            };

            ShowDelaySlider.Value = _workingConfig.ShowDelayMs;
            HideDelaySlider.Value = _workingConfig.HideDelayMs;
            IconSizeSlider.Value = _workingConfig.BaseIconSize;
            MagSlider.Value = _workingConfig.MaxMagnification;
            OpacitySlider.Value = _workingConfig.BackgroundOpacity;

            AlwaysVisibleCheck.IsChecked = _workingConfig.AlwaysVisible;
            FlickShowCheck.IsChecked = _workingConfig.EnableFlickShow;
            ShowOnDesktopCheck.IsChecked = _workingConfig.ShowOnDesktop;
            ExcludeCornersCheck.IsChecked = _workingConfig.ExcludeScreenCorners;
            GlobalHotkeyCheck.IsChecked = _workingConfig.EnableGlobalHotkey;
            ShowStartButtonCheck.IsChecked = _workingConfig.ShowStartButton;
            ShowWindowsSettingsCheck.IsChecked = _workingConfig.ShowWindowsSettings;
            ShowRecycleBinCheck.IsChecked = _workingConfig.ShowRecycleBin;
            ShowRecentStackCheck.IsChecked = _workingConfig.ShowRecentStack;
            ShowSystemTrayCheck.IsChecked = _workingConfig.ShowSystemTray;
            MagCheck.IsChecked = _workingConfig.EnableMagnification;
            StartupCheck.IsChecked = StartupService.IsEnabled();

            var autoUpdateChoices = new[]
            {
                new EnumChoice<AutoUpdateMode>(AutoUpdateMode.Prompt, "確認ダイアログを表示して更新（推奨）"),
                new EnumChoice<AutoUpdateMode>(AutoUpdateMode.SilentAuto, "バックグラウンドで完全自動アップデート"),
                new EnumChoice<AutoUpdateMode>(AutoUpdateMode.NotifyOnly, "通知のみ（手動更新）")
            };
            AutoUpdateModeCombo.ItemsSource = autoUpdateChoices;
            AutoUpdateModeCombo.DisplayMemberPath = nameof(EnumChoice<AutoUpdateMode>.Label);
            int updateModeIdx = Array.FindIndex(autoUpdateChoices, c => c.Value == _workingConfig.AutoUpdateMode);
            AutoUpdateModeCombo.SelectedIndex = updateModeIdx >= 0 ? updateModeIdx : 0;

            ConfigPathText.Text = $"現在の設定ファイル: {_configService.ConfigPath}";
            VersionLabel.Text = $"MacDockLauncher {UpdateCheckService.GetCurrentVersionDisplay()}";
            RefreshUpdateBadge();

            UpdateSliderLabels();
            RefreshItemsList();
        }
        finally
        {
            _isPopulating = false;
        }
    }

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _isPopulating)
        {
            return;
        }
        UpdateSliderLabels();
        bool visualOnly = ReferenceEquals(sender, OpacitySlider);
        TriggerPreview(visualOnly);
    }

    private void PreviewSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _isPopulating)
        {
            return;
        }
        bool visualOnly = ReferenceEquals(sender, ThemeCombo);
        TriggerPreview(visualOnly);
    }

    private void TriggerPreview(bool visualOnly = false)
    {
        if (_isPopulating || _onPreview is null)
        {
            return;
        }

        SyncControlsToWorkingConfig();
        _onPreview(CloneConfig(_workingConfig), visualOnly);
    }

    private void UpdateSliderLabels()
    {
        ShowDelayText.Text = $"{(int)ShowDelaySlider.Value} ms";
        HideDelayText.Text = $"{(int)HideDelaySlider.Value} ms";
        IconSizeText.Text = $"{(int)IconSizeSlider.Value} px";
        MagText.Text = $"{MagSlider.Value:F2}x";
        OpacityText.Text = $"{(int)Math.Round(OpacitySlider.Value * 100)}%";
    }

    private void RefreshItemsList(int? selectIndex = null)
    {
        ItemsListBox.ItemsSource = _workingConfig.Items.Select(i => new ItemRow(i)).ToList();
        if (selectIndex.HasValue && selectIndex.Value >= 0 && selectIndex.Value < _workingConfig.Items.Count)
        {
            ItemsListBox.SelectedIndex = selectIndex.Value;
        }
        RefreshAddTargetCombo();
    }

    private void RefreshAddTargetCombo()
    {
        var choices = new List<TargetChoice> { new(null, "Dock本体（ルート）") };
        foreach (DockItem grp in _workingConfig.Items.Where(x => x.Type == DockItemType.Group))
        {
            choices.Add(new TargetChoice(grp.Id, $"📁 {grp.Title}"));
        }

        SyncTargetCombo(TaskbarTargetCombo, choices);
        SyncTargetCombo(StartupTargetCombo, choices);
        SyncTargetCombo(AddTargetCombo, choices);
        SyncTargetCombo(PopularTargetCombo, choices);
    }

    private void InitializePopularSites()
    {
        var categoryChoices = new List<string> { "すべてのカテゴリ" };
        categoryChoices.AddRange(PopularWebSitesService.Categories);
        PopularCategoryCombo.ItemsSource = categoryChoices;
        PopularCategoryCombo.SelectedIndex = 0;

        _popularSites = PopularWebSitesService.AllSites
            .Select(s => new PopularSiteRow(s, PopularWebSitesService.CreateBrandIcon(s)))
            .ToList();

        ApplyPopularSiteFilter();
        PopularSiteStatusText.Text = $"日本の定番サイト {_popularSites.Count} 件を {PopularWebSitesService.Categories.Count} カテゴリで収録しています。";
    }

    private void ApplyPopularSiteFilter()
    {
        if (_popularSites.Count == 0)
        {
            return;
        }

        string? selectedCat = PopularCategoryCombo.SelectedItem as string;
        string q = (PopularSiteSearchBox.Text ?? string.Empty).Trim();

        IEnumerable<PopularSiteRow> query = _popularSites;
        if (!string.IsNullOrWhiteSpace(selectedCat) && selectedCat != "すべてのカテゴリ")
        {
            query = query.Where(r => r.Site.Category == selectedCat);
        }

        if (!string.IsNullOrEmpty(q))
        {
            query = query.Where(r =>
                r.Site.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Site.Domain.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Site.Keywords.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Site.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var view = new ListCollectionView(query.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PopularSiteRow.Category)));
        PopularSitesListBox.ItemsSource = view;
    }

    private void PopularCategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
        {
            ApplyPopularSiteFilter();
        }
    }

    private void PopularSiteSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyPopularSiteFilter();

    private void QuickAddPopularSiteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is PopularSiteRow row)
        {
            AddPopularSiteToTarget(row.Site);
        }
    }

    private void PopularSitesListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PopularSitesListBox.SelectedItem is PopularSiteRow row)
        {
            AddPopularSiteToTarget(row.Site);
        }
    }

    private void AddPopularSiteToTarget(PopularWebSite site)
    {
        var newItem = new DockItem
        {
            Type = DockItemType.Url,
            Title = site.Title,
            TargetPath = site.Url
        };

        var target = PopularTargetCombo.SelectedItem as TargetChoice;
        if (target?.GroupId is not null)
        {
            DockItem? grp = _workingConfig.Items.FirstOrDefault(x => x.Id == target.GroupId && x.Type == DockItemType.Group);
            if (grp is not null)
            {
                grp.Children.Add(newItem);
                RefreshItemsList();
                TriggerPreview();
                PopularSiteStatusText.Text = $"✅ 「{site.Title}」を「📁 {grp.Title}」へプレビュー追加しました（「適用して閉じる」で保存）";
                return;
            }
        }

        _workingConfig.Items.Add(newItem);
        RefreshItemsList(_workingConfig.Items.Count - 1);
        TriggerPreview();
        PopularSiteStatusText.Text = $"✅ 「{site.Title}」をDock本体へプレビュー追加しました（「適用して閉じる」で保存）";
    }

    private static void SyncTargetCombo(ComboBox combo, List<TargetChoice> choices)
    {
        string? prevId = (combo.SelectedItem as TargetChoice)?.GroupId;
        combo.ItemsSource = choices;
        combo.DisplayMemberPath = nameof(TargetChoice.Label);
        int matchIdx = choices.FindIndex(c => c.GroupId == prevId);
        combo.SelectedIndex = matchIdx >= 0 ? matchIdx : 0;
    }

    private async void LoadInstalledAppsAsync()
    {
        TaskbarStatusText.Text = "タスクバーのピン留めアプリをスキャン中...";
        StartupStatusText.Text = "スタートアップアプリをスキャン中...";
        AppAddStatusText.Text = "スタートメニューのアプリをスキャン中...";

        var (taskbarEntries, startupEntries, startMenuEntries) = await Task.Run(() => (
            InstalledAppsService.GetTaskbarPinnedApps(),
            InstalledAppsService.GetStartupApps(),
            InstalledAppsService.GetStartMenuApps()
        ));

        _taskbarApps = ToRows(taskbarEntries);
        _startupApps = ToRows(startupEntries);
        _startMenuApps = ToRows(startMenuEntries);

        ApplyTaskbarFilter();
        ApplyStartupFilter();
        ApplyAppFilter();

        TaskbarStatusText.Text = $"{_taskbarApps.Count} 件のタスクバーアプリが見つかりました。";
        StartupStatusText.Text = $"{_startupApps.Count} 件のスタートアップアプリが見つかりました。";
        AppAddStatusText.Text = $"{_startMenuApps.Count} 件のアプリが見つかりました。";
    }

    private static List<InstalledAppRow> ToRows(List<InstalledAppEntry> entries)
        => entries.Select(e => new InstalledAppRow(
            e,
            IconExtractor.GetIcon(new DockItem { Type = DockItemType.App, Title = e.Title, TargetPath = e.ShortcutPath })
        )).ToList();

    private void ApplyTaskbarFilter()
        => TaskbarAppsListBox.ItemsSource = FilterRows(_taskbarApps, TaskbarSearchBox.Text);

    private void ApplyStartupFilter()
        => StartupAppsListBox.ItemsSource = FilterRows(_startupApps, StartupSearchBox.Text);

    private void ApplyAppFilter()
        => InstalledAppsListBox.ItemsSource = FilterRows(_startMenuApps, AppSearchBox.Text);

    private static List<InstalledAppRow> FilterRows(List<InstalledAppRow> source, string? rawQuery)
    {
        string q = (rawQuery ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
        {
            return source;
        }

        return source
            .Where(a => a.Entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        a.Entry.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void TaskbarSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyTaskbarFilter();

    private void StartupSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyStartupFilter();

    private void AppSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyAppFilter();

    private void RescanAppsBtn_Click(object sender, RoutedEventArgs e) => LoadInstalledAppsAsync();

    private void BulkAddTaskbarBtn_Click(object sender, RoutedEventArgs e)
        => BulkAddEntries(_taskbarApps.Select(a => a.Entry).ToList(), TaskbarTargetCombo, TaskbarStatusText, "タスクバー");

    private void BulkAddStartupBtn_Click(object sender, RoutedEventArgs e)
        => BulkAddEntries(_startupApps.Select(a => a.Entry).ToList(), StartupTargetCombo, StartupStatusText, "スタートアップ");

    private void BulkAddEntries(List<InstalledAppEntry> entries, ComboBox targetCombo, TextBlock statusText, string sourceLabel)
    {
        if (entries.Count == 0)
        {
            statusText.Text = $"{sourceLabel}に登録されているアプリが見つかりませんでした。";
            return;
        }

        var target = targetCombo.SelectedItem as TargetChoice;
        DockItem? targetGroup = target?.GroupId is not null
            ? _workingConfig.Items.FirstOrDefault(x => x.Id == target.GroupId && x.Type == DockItemType.Group)
            : null;
        List<DockItem> destList = targetGroup?.Children ?? _workingConfig.Items;

        int added = 0;
        foreach (InstalledAppEntry entry in entries)
        {
            bool exists = destList.Any(x =>
                x.Type == DockItemType.App &&
                (x.TargetPath.Equals(entry.ShortcutPath, StringComparison.OrdinalIgnoreCase) ||
                 x.Title.Equals(entry.Title, StringComparison.OrdinalIgnoreCase)));
            if (exists)
            {
                continue;
            }

            destList.Add(new DockItem
            {
                Type = DockItemType.App,
                Title = entry.Title,
                TargetPath = entry.ShortcutPath
            });
            added++;
        }

        if (added > 0)
        {
            RefreshItemsList();
            TriggerPreview();
            string destLabel = targetGroup is not null ? $"「📁 {targetGroup.Title}」" : "Dock本体";
            statusText.Text = $"✅ {sourceLabel}から {added} 件を{destLabel}へプレビュー追加しました（「適用して閉じる」で保存）";
        }
        else
        {
            statusText.Text = $"{sourceLabel}のアプリはすでにすべて登録済みです。";
        }
    }

    private void QuickAddAppBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is InstalledAppRow row)
        {
            AddInstalledAppToTarget(row.Entry);
        }
    }

    private void AppListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox lb && lb.SelectedItem is InstalledAppRow row)
        {
            AddInstalledAppToTarget(row.Entry);
        }
    }

    private void AddInstalledAppToTarget(InstalledAppEntry entry)
    {
        (ComboBox targetCombo, TextBlock statusText) = entry.Source switch
        {
            AppSourceKind.TaskbarPinned => (TaskbarTargetCombo, TaskbarStatusText),
            AppSourceKind.Startup => (StartupTargetCombo, StartupStatusText),
            _ => (AddTargetCombo, AppAddStatusText)
        };

        var newItem = new DockItem
        {
            Type = DockItemType.App,
            Title = entry.Title,
            TargetPath = entry.ShortcutPath
        };

        var target = targetCombo.SelectedItem as TargetChoice;
        if (target?.GroupId is not null)
        {
            DockItem? grp = _workingConfig.Items.FirstOrDefault(x => x.Id == target.GroupId && x.Type == DockItemType.Group);
            if (grp is not null)
            {
                grp.Children.Add(newItem);
                RefreshItemsList();
                TriggerPreview();
                statusText.Text = $"✅ 「{entry.Title}」を「📁 {grp.Title}」へプレビュー追加しました（「適用して閉じる」で保存）";
                return;
            }
        }

        _workingConfig.Items.Add(newItem);
        RefreshItemsList(_workingConfig.Items.Count - 1);
        TriggerPreview();
        statusText.Text = $"✅ 「{entry.Title}」をDock本体へプレビュー追加しました（「適用して閉じる」で保存）";
    }

    private void LoadPresetBtn_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult res = MessageBox.Show(
            this,
            "現在の登録アイテム一覧を、このPCにインストールされているWindows便利ツール・フォルダを自動検出した\n「標準プリセット（ダウンロード / MS Office / 開発 / 設定・管理 / Classic / RDT / Snipping Tool / 電卓 / メモ帳 / Paint / OBS / Everything）」\nで置き換えますか？",
            "Windows便利ツール プリセット読込",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (res != MessageBoxResult.Yes)
        {
            return;
        }

        _workingConfig.Items = DefaultPresetService.BuildStandardItems();
        IconExtractor.ClearCache();
        RefreshItemsList();
        TriggerPreview();
        MessageBox.Show(this, "Windows便利ツール プリセットを読み込みました（プレビュー反映済み。「適用して閉じる」で保存されます）。", "完了", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void RefreshUpdateBadge()
    {
        UpdateCheckResult? result = UpdateCheckService.LatestCachedResult;
        if (result is { HasUpdate: true })
        {
            UpdateBadgeText.Text = $"✨ 新バージョン v{result.LatestVersion} あり (GitHub)";
            UpdateBadgeText.Visibility = Visibility.Visible;
            var blink = new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.28, TimeSpan.FromMilliseconds(800))
            {
                AutoReverse = true,
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
            };
            UpdateBadgeText.BeginAnimation(OpacityProperty, blink);
        }
        else
        {
            UpdateBadgeText.Visibility = Visibility.Collapsed;
            UpdateBadgeText.BeginAnimation(OpacityProperty, null);
        }
    }

    private void UpdateBadgeText_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        UpdateCheckResult? cached = UpdateCheckService.LatestCachedResult;
        if (cached is { HasUpdate: true } && _onOpenUpdateDialog is not null)
        {
            _onOpenUpdateDialog(cached);
            return;
        }
        UpdateCheckService.OpenGitHubPage(cached?.TargetUrl);
    }

    private async void CheckUpdateNowBtn_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateNowBtn.IsEnabled = false;
        UpdateCheckStatusText.Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105));
        UpdateCheckStatusText.Text = "GitHub に最新バージョンを確認しています...";

        try
        {
            UpdateCheckResult result = await UpdateCheckService.CheckForUpdateAsync();
            RefreshUpdateBadge();

            if (result.HasUpdate)
            {
                UpdateCheckStatusText.Foreground = new SolidColorBrush(Color.FromRgb(2, 132, 199));
                UpdateCheckStatusText.Text = $"✨ 新バージョン v{result.LatestVersion} が利用可能です！";
                if (_onOpenUpdateDialog is not null)
                {
                    _onOpenUpdateDialog(result);
                }
                else
                {
                    UpdateCheckService.OpenGitHubPage(result.TargetUrl);
                }
            }
            else
            {
                UpdateCheckStatusText.Foreground = new SolidColorBrush(Color.FromRgb(21, 128, 61));
                UpdateCheckStatusText.Text = $"✓ 最新バージョンです ({UpdateCheckService.GetCurrentVersionDisplay()})";
            }
        }
        catch (Exception ex)
        {
            UpdateCheckStatusText.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            UpdateCheckStatusText.Text = $"確認に失敗しました: {ex.Message}";
        }
        finally
        {
            CheckUpdateNowBtn.IsEnabled = true;
        }
    }

    /// <summary>
    /// 【隠しコマンド①】画面左下のバージョン文字を2秒以内に5回連打したら院内専用ツールが出てくる裏ワザやで！
    /// </summary>
    private void VersionLabel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        DateTime now = DateTime.UtcNow;
        if ((now - _lastSecretClickUtc).TotalSeconds > 2.0)
        {
            _secretClickCount = 0;
        }

        _lastSecretClickUtc = now;
        _secretClickCount++;

        if (_secretClickCount >= 5)
        {
            _secretClickCount = 0;
            TriggerInternalHospitalPreset();
        }
    }

    /// <summary>
    /// 【隠しコマンド②】設定画面で Ctrl + Shift + O（OnokaiのOやで！）を押しても院内ツール登録が発動するで。
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1)
        {
            e.Handled = true;
            HelpService.OpenHelp();
            return;
        }

        if (e.Key == Key.O &&
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            TriggerInternalHospitalPreset();
        }
    }

    /// <summary>
    /// 【隠しコマンド本体】院内専用ツール（MALL3 ClickOnce本体＆小野会 192.168.1.16 院内Web群）をこっそり追加するで。
    /// </summary>
    private void TriggerInternalHospitalPreset()
    {
        MessageBoxResult res = MessageBox.Show(
            this,
            "🏥 院内専用ツールプリセット（小野会 192.168.1.16 アプリ群 ＋ MALL3）をDockへ追加しますか？",
            "院内ツール自動登録（隠し機能）",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (res != MessageBoxResult.Yes)
        {
            return;
        }

        int added = DefaultPresetService.AppendInternalHospitalItems(_workingConfig.Items);
        IconExtractor.ClearCache();
        RefreshItemsList();
        TriggerPreview();
        MessageBox.Show(
            this,
            added > 0
                ? $"院内専用ツール（{added} 項目）を追加しました（プレビュー反映済み。「適用して閉じる」で保存されます）。"
                : "院内専用ツールはすでに登録済みです。",
            "完了",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void AddAppBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ItemEditDialog(new DockItem { Type = DockItemType.App }) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _workingConfig.Items.Add(dlg.ResultItem);
            RefreshItemsList(_workingConfig.Items.Count - 1);
            TriggerPreview();
        }
    }

    private void AddUrlBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ItemEditDialog(new DockItem { Type = DockItemType.Url }) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _workingConfig.Items.Add(dlg.ResultItem);
            RefreshItemsList(_workingConfig.Items.Count - 1);
            TriggerPreview();
        }
    }

    private void AddSepBtn_Click(object sender, RoutedEventArgs e)
    {
        _workingConfig.Items.Add(new DockItem { Type = DockItemType.Separator, Title = "区切り線" });
        RefreshItemsList(_workingConfig.Items.Count - 1);
        TriggerPreview();
    }

    private void AddGroupBtn_Click(object sender, RoutedEventArgs e)
    {
        _workingConfig.Items.Add(new DockItem { Type = DockItemType.Group, Title = "新しいグループ" });
        RefreshItemsList(_workingConfig.Items.Count - 1);
        TriggerPreview();
    }

    private void EditItemBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = ItemsListBox.SelectedIndex;
        if (idx < 0 || idx >= _workingConfig.Items.Count)
        {
            return;
        }

        DockItem target = _workingConfig.Items[idx];
        if (target.Type == DockItemType.Separator || target.Type == DockItemType.Group)
        {
            return;
        }

        var dlg = new ItemEditDialog(target) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _workingConfig.Items[idx] = dlg.ResultItem;
            IconExtractor.ClearCache();
            RefreshItemsList(idx);
            TriggerPreview();
        }
    }

    private void MoveUpBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = ItemsListBox.SelectedIndex;
        if (idx <= 0)
        {
            return;
        }

        (_workingConfig.Items[idx - 1], _workingConfig.Items[idx]) = (_workingConfig.Items[idx], _workingConfig.Items[idx - 1]);
        RefreshItemsList(idx - 1);
        TriggerPreview();
    }

    private void MoveDownBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = ItemsListBox.SelectedIndex;
        if (idx < 0 || idx >= _workingConfig.Items.Count - 1)
        {
            return;
        }

        (_workingConfig.Items[idx + 1], _workingConfig.Items[idx]) = (_workingConfig.Items[idx], _workingConfig.Items[idx + 1]);
        RefreshItemsList(idx + 1);
        TriggerPreview();
    }

    private void DeleteItemBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = ItemsListBox.SelectedIndex;
        if (idx < 0 || idx >= _workingConfig.Items.Count)
        {
            return;
        }

        _workingConfig.Items.RemoveAt(idx);
        RefreshItemsList(Math.Min(idx, _workingConfig.Items.Count - 1));
        TriggerPreview();
    }

    private void ExportBtn_Click(object sender, RoutedEventArgs e)
    {
        SyncControlsToWorkingConfig();
        var sfd = new SaveFileDialog
        {
            Title = "設定JSONをエクスポート",
            Filter = "JSONファイル (*.json)|*.json",
            FileName = "dock_config.json"
        };
        if (sfd.ShowDialog(this) == true)
        {
            _configService.ExportTo(sfd.FileName, _workingConfig);
            MessageBox.Show(this, "設定をエクスポートしました。", "完了", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ImportBtn_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Title = "設定JSONをインポート",
            Filter = "JSONファイル (*.json)|*.json"
        };
        if (ofd.ShowDialog(this) == true)
        {
            try
            {
                DockConfig imported = _configService.ImportFrom(ofd.FileName);
                CopyConfigValues(imported, _workingConfig);
                IconExtractor.ClearCache();
                PopulateControls();
                TriggerPreview();
                MessageBox.Show(this, "設定を読み込みました（プレビュー反映済み。「適用して閉じる」で保存されます）。", "インポート完了", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"インポートに失敗しました。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OpenFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        string? dir = Path.GetDirectoryName(_configService.ConfigPath);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        SyncControlsToWorkingConfig();
        try
        {
            StartupService.SetEnabled(StartupCheck.IsChecked == true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"スタートアップ設定の更新に失敗しました。\n{ex.Message}", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _onSaved(_workingConfig);
        Close();
    }

    private void HelpBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!HelpService.OpenHelp())
        {
            MessageBox.Show(this, "ヘルプを開けませんでした。", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// 設定画面を開いている間にDock側でグループ化・並び替え・追加削除された最新Itemsを
    /// リアルタイムに取り込むことで、「適用して閉じる」でグループ化が解除されるバグを防ぐで！
    /// </summary>
    public void SyncItemsFromDock(List<DockItem> latestItems)
    {
        _workingConfig.Items = latestItems.Select(i => i.Clone()).ToList();
        if (IsLoaded)
        {
            RefreshItemsList();
        }
    }

    private void SyncControlsToWorkingConfig()
    {
        if (EdgeCombo.SelectedItem is EnumChoice<DockEdge> edgeChoice)
        {
            _workingConfig.Edge = edgeChoice.Value;
        }
        _workingConfig.MonitorIndex = Math.Max(0, MonitorCombo.SelectedIndex);
        if (_workingConfig.MonitorIndex < _availableScreens.Length)
        {
            _workingConfig.MonitorDeviceName = _availableScreens[_workingConfig.MonitorIndex].DeviceName;
        }
        if (ThemeCombo.SelectedItem is EnumChoice<DockTheme> themeChoice)
        {
            _workingConfig.Theme = themeChoice.Value;
        }
        if (IconBgCombo.SelectedItem is EnumChoice<IconCandyColor> iconBgChoice)
        {
            _workingConfig.DefaultIconBackground = iconBgChoice.Value;
        }
        if (GroupHoverStyleCombo.SelectedItem is EnumChoice<GroupHoverStyle> hoverChoice)
        {
            _workingConfig.GroupHoverStyle = hoverChoice.Value;
        }
        _workingConfig.ShowDelayMs = (int)ShowDelaySlider.Value;
        _workingConfig.HideDelayMs = (int)HideDelaySlider.Value;
        _workingConfig.BaseIconSize = IconSizeSlider.Value;
        _workingConfig.MaxMagnification = MagSlider.Value;
        _workingConfig.BackgroundOpacity = OpacitySlider.Value;
        _workingConfig.AlwaysVisible = AlwaysVisibleCheck.IsChecked == true;
        _workingConfig.EnableFlickShow = FlickShowCheck.IsChecked == true;
        _workingConfig.ShowOnDesktop = ShowOnDesktopCheck.IsChecked == true;
        _workingConfig.ExcludeScreenCorners = ExcludeCornersCheck.IsChecked == true;
        _workingConfig.EnableGlobalHotkey = GlobalHotkeyCheck.IsChecked == true;
        _workingConfig.ShowStartButton = ShowStartButtonCheck.IsChecked == true;
        _workingConfig.ShowWindowsSettings = ShowWindowsSettingsCheck.IsChecked == true;
        _workingConfig.ShowRecycleBin = ShowRecycleBinCheck.IsChecked == true;
        _workingConfig.ShowRecentStack = ShowRecentStackCheck.IsChecked == true;
        _workingConfig.ShowSystemTray = ShowSystemTrayCheck.IsChecked == true;
        _workingConfig.EnableMagnification = MagCheck.IsChecked == true;
        if (AutoUpdateModeCombo.SelectedItem is EnumChoice<AutoUpdateMode> updateModeChoice)
        {
            _workingConfig.AutoUpdateMode = updateModeChoice.Value;
        }
    }

    private static DockConfig CloneConfig(DockConfig src)
    {
        var copy = new DockConfig();
        CopyConfigValues(src, copy);
        return copy;
    }

    private static void CopyConfigValues(DockConfig src, DockConfig dst)
    {
        dst.Edge = src.Edge;
        dst.MonitorIndex = src.MonitorIndex;
        dst.MonitorDeviceName = src.MonitorDeviceName;
        dst.BaseIconSize = src.BaseIconSize;
        dst.MaxMagnification = src.MaxMagnification;
        dst.EnableMagnification = src.EnableMagnification;
        dst.ShowDelayMs = src.ShowDelayMs;
        dst.HideDelayMs = src.HideDelayMs;
        dst.AlwaysVisible = src.AlwaysVisible;
        dst.EnableFlickShow = src.EnableFlickShow;
        dst.ShowOnDesktop = src.ShowOnDesktop;
        dst.ExcludeScreenCorners = src.ExcludeScreenCorners;
        dst.EnableGlobalHotkey = src.EnableGlobalHotkey;
        dst.ShowStartButton = src.ShowStartButton;
        dst.ShowWindowsSettings = src.ShowWindowsSettings;
        dst.ShowRecycleBin = src.ShowRecycleBin;
        dst.ShowRecentStack = src.ShowRecentStack;
        dst.ShowSystemTray = src.ShowSystemTray;
        dst.RecentMaxCount = src.RecentMaxCount;
        dst.Theme = src.Theme;
        dst.DefaultIconBackground = src.DefaultIconBackground;
        dst.GroupHoverStyle = src.GroupHoverStyle;
        dst.BackgroundOpacity = src.BackgroundOpacity;
        dst.AutoUpdateMode = src.AutoUpdateMode;
        dst.SkippedUpdateVersion = src.SkippedUpdateVersion;
        dst.Items = src.Items.Select(i => i.Clone()).ToList();
    }

    private sealed record EnumChoice<T>(T Value, string Label);
    private sealed record TargetChoice(string? GroupId, string Label);
    private sealed record InstalledAppRow(InstalledAppEntry Entry, ImageSource Icon);
    private sealed record PopularSiteRow(PopularWebSite Site, ImageSource Icon)
    {
        public string Category => Site.Category;
    }

    private sealed class ItemRow
    {
        public DockItem Item { get; }
        public string DisplayLabel => Item.Type switch
        {
            DockItemType.Separator => "──────── 区切り線 ────────",
            DockItemType.Group => $"[Group] 📁 {Item.Title}   ({Item.Children.Count}件)",
            _ => $"[{Item.Type}] {Item.Title}   ({Item.TargetPath})"
        };

        public ItemRow(DockItem item) => Item = item;
    }
}

