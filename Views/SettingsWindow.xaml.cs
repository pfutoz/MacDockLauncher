using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    private enum CandidateSource
    {
        Taskbar,
        Startup,
        Apps,
        PopularSites
    }

    private readonly ConfigService _configService;
    private readonly Action<DockConfig, bool>? _onPreview;
    private readonly Action<DockConfig> _onSaved;
    private readonly Action<UpdateCheckResult>? _onOpenUpdateDialog;
    private readonly DockConfig _workingConfig;
    private Forms.Screen[] _availableScreens = Array.Empty<Forms.Screen>();

    private CandidateSource _activeSource = CandidateSource.Taskbar;
    private List<CandidateRow> _taskbarRows = new();
    private List<CandidateRow> _startupRows = new();
    private List<CandidateRow> _appRows = new();
    private List<CandidateRow> _popularRows = new();
    private List<CandidateRow> _currentVisibleCandidates = new();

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
        FitWindowToWorkArea();

        _configService = configService;
        _onPreview = onPreview;
        _onSaved = onSaved;
        _onOpenUpdateDialog = onOpenUpdateDialog;
        _workingConfig = CloneConfig(currentConfig);

        PopulateControls();
        InitializePopularSites();
        SetActiveSource(CandidateSource.Taskbar);
        LoadInstalledAppsAsync();
    }

    private void FitWindowToWorkArea()
    {
        Rect wa = SystemParameters.WorkArea;
        if (wa.Width > 0 && Width > wa.Width - 40)
        {
            Width = Math.Max(MinWidth, wa.Width - 40);
        }
        if (wa.Height > 0 && Height > wa.Height - 40)
        {
            Height = Math.Max(MinHeight, wa.Height - 40);
        }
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
        RegisteredCountText.Text = $"{_workingConfig.Items.Count} 件";
        if (selectIndex.HasValue && selectIndex.Value >= 0 && selectIndex.Value < _workingConfig.Items.Count)
        {
            ItemsListBox.SelectedIndex = selectIndex.Value;
        }
        RefreshAddTargetCombo();
        RefreshRegisteredFlags();
    }

    private void RefreshAddTargetCombo()
    {
        var choices = new List<TargetChoice> { new(null, "Dock本体（ルート）") };
        foreach (DockItem grp in _workingConfig.Items.Where(x => x.Type == DockItemType.Group))
        {
            choices.Add(new TargetChoice(grp.Id, $"📁 {grp.Title} ({grp.Children.Count}件)"));
        }

        string? prevId = (UnifiedTargetCombo.SelectedItem as TargetChoice)?.GroupId;
        UnifiedTargetCombo.ItemsSource = choices;
        UnifiedTargetCombo.DisplayMemberPath = nameof(TargetChoice.Label);
        int matchIdx = choices.FindIndex(c => c.GroupId == prevId);
        UnifiedTargetCombo.SelectedIndex = matchIdx >= 0 ? matchIdx : 0;
    }

    // --- 統合「アイテム登録」左ペイン（候補カタログ＆複数選択一括追加） ---

    private void InitializePopularSites()
    {
        var categoryChoices = new List<string> { "すべてのカテゴリ" };
        categoryChoices.AddRange(PopularWebSitesService.Categories);
        PopularCategoryCombo.ItemsSource = categoryChoices;
        PopularCategoryCombo.SelectedIndex = 0;

        _popularRows = PopularWebSitesService.AllSites
            .Select(s => new CandidateRow(
                DockItemType.Url,
                s.Title,
                s.Url,
                s.Url,
                s.Category,
                s.Keywords,
                PopularWebSitesService.CreateBrandIcon(s)))
            .ToList();

        UpdateSourcePillLabels();
        RefreshRegisteredFlags();
    }

    private async void LoadInstalledAppsAsync()
    {
        CandidateStatusText.Text = "PC内のタスクバー・スタートアップ・アプリ一覧をスキャン中...";

        var (taskbarEntries, startupEntries, startMenuEntries) = await Task.Run(() => (
            InstalledAppsService.GetTaskbarPinnedApps(),
            InstalledAppsService.GetStartupApps(),
            InstalledAppsService.GetStartMenuApps()
        ));

        _taskbarRows = ToCandidateRows(taskbarEntries);
        _startupRows = ToCandidateRows(startupEntries);
        _appRows = ToCandidateRows(startMenuEntries);

        UpdateSourcePillLabels();
        RefreshRegisteredFlags();
        ApplyCandidateFilter();
    }

    private static List<CandidateRow> ToCandidateRows(List<InstalledAppEntry> entries)
        => entries.Select(e => new CandidateRow(
            DockItemType.App,
            e.Title,
            e.ShortcutPath,
            string.IsNullOrWhiteSpace(e.Category) ? e.ShortcutPath : e.Category,
            e.Category,
            string.Empty,
            IconExtractor.GetIcon(new DockItem { Type = DockItemType.App, Title = e.Title, TargetPath = e.ShortcutPath })
        )).ToList();

    private void UpdateSourcePillLabels()
    {
        SourceTaskbarBtn.Content = $"📌 タスクバー ({_taskbarRows.Count})";
        SourceStartupBtn.Content = $"🚀 スタートアップ ({_startupRows.Count})";
        SourceAppsBtn.Content = $"📦 アプリ一覧 ({_appRows.Count})";
        SourcePopularBtn.Content = $"🌐 定番サイト ({_popularRows.Count})";
    }

    private void SourcePill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton btn && btn.Tag is string tag && Enum.TryParse(tag, out CandidateSource src))
        {
            SetActiveSource(src);
        }
    }

    private void SetActiveSource(CandidateSource source)
    {
        _activeSource = source;
        SourceTaskbarBtn.IsChecked = source == CandidateSource.Taskbar;
        SourceStartupBtn.IsChecked = source == CandidateSource.Startup;
        SourceAppsBtn.IsChecked = source == CandidateSource.Apps;
        SourcePopularBtn.IsChecked = source == CandidateSource.PopularSites;

        PopularCategoryCombo.Visibility = source == CandidateSource.PopularSites
            ? Visibility.Visible
            : Visibility.Collapsed;

        BulkAddAllUnregisteredBtn.Visibility = source is CandidateSource.Taskbar or CandidateSource.Startup
            ? Visibility.Visible
            : Visibility.Collapsed;

        ApplyCandidateFilter();
    }

    private List<CandidateRow> GetActiveSourceRows() => _activeSource switch
    {
        CandidateSource.Taskbar => _taskbarRows,
        CandidateSource.Startup => _startupRows,
        CandidateSource.Apps => _appRows,
        CandidateSource.PopularSites => _popularRows,
        _ => _appRows
    };

    private string GetActiveSourceLabel() => _activeSource switch
    {
        CandidateSource.Taskbar => "タスクバー",
        CandidateSource.Startup => "スタートアップ",
        CandidateSource.Apps => "アプリ一覧",
        CandidateSource.PopularSites => "定番サイト",
        _ => "候補"
    };

    private void ApplyCandidateFilter()
    {
        List<CandidateRow> source = GetActiveSourceRows();
        string q = (CandidateSearchBox.Text ?? string.Empty).Trim();
        IEnumerable<CandidateRow> query = source;

        if (_activeSource == CandidateSource.PopularSites)
        {
            string? selectedCat = PopularCategoryCombo.SelectedItem as string;
            if (!string.IsNullOrWhiteSpace(selectedCat) && selectedCat != "すべてのカテゴリ")
            {
                query = query.Where(r => r.Category == selectedCat);
            }
        }

        if (!string.IsNullOrEmpty(q))
        {
            query = query.Where(r =>
                r.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.TargetPath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.SearchKeywords.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        _currentVisibleCandidates = query.ToList();

        if (_activeSource == CandidateSource.PopularSites)
        {
            var view = new ListCollectionView(_currentVisibleCandidates);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CandidateRow.Category)));
            CandidatesListBox.ItemsSource = view;
        }
        else
        {
            CandidatesListBox.ItemsSource = _currentVisibleCandidates;
        }

        UpdateSelectionSummary();
        CandidateStatusText.Text = $"{GetActiveSourceLabel()}: {_currentVisibleCandidates.Count} 件表示中（全 {source.Count} 件）";
    }

    private void RefreshRegisteredFlags()
    {
        var registeredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var registeredTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Collect(IEnumerable<DockItem> items)
        {
            foreach (DockItem item in items)
            {
                if (item.Type == DockItemType.Group)
                {
                    Collect(item.Children);
                }
                else if (item.Type is DockItemType.App or DockItemType.Url or DockItemType.Folder)
                {
                    if (!string.IsNullOrWhiteSpace(item.TargetPath))
                    {
                        registeredPaths.Add(item.TargetPath.Trim());
                    }
                    if (!string.IsNullOrWhiteSpace(item.Title))
                    {
                        registeredTitles.Add(item.Title.Trim());
                    }
                }
            }
        }

        Collect(_workingConfig.Items);

        foreach (List<CandidateRow> list in new[] { _taskbarRows, _startupRows, _appRows, _popularRows })
        {
            foreach (CandidateRow row in list)
            {
                row.IsAlreadyRegistered =
                    registeredPaths.Contains(row.TargetPath.Trim()) ||
                    registeredTitles.Contains(row.Title.Trim());
            }
        }
    }

    private void CandidateSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
        {
            ApplyCandidateFilter();
        }
    }

    private void PopularCategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
        {
            ApplyCandidateFilter();
        }
    }

    private void CandidateCheckBox_Click(object sender, RoutedEventArgs e)
    {
        UpdateSelectionSummary();
    }

    private void SelectAllVisibleCheck_Click(object sender, RoutedEventArgs e)
    {
        bool check = SelectAllVisibleCheck.IsChecked == true;
        foreach (CandidateRow row in _currentVisibleCandidates)
        {
            row.IsSelected = check && !row.IsAlreadyRegistered;
        }
        UpdateSelectionSummary();
    }

    private void UpdateSelectionSummary()
    {
        int selectedCount = GetActiveSourceRows().Count(r => r.IsSelected);
        SelectedCountText.Text = $"選択中: {selectedCount} 件";
        AddSelectedBtn.IsEnabled = selectedCount > 0;
        AddSelectedAsGroupBtn.IsEnabled = selectedCount > 0;
        AddSelectedBtn.Content = selectedCount > 0
            ? $"➕ 選択した {selectedCount} 件をまとめて追加 →"
            : "➕ 選択したアイテムをまとめて追加 →";

        int visibleUnregistered = _currentVisibleCandidates.Count(r => !r.IsAlreadyRegistered);
        int visibleSelected = _currentVisibleCandidates.Count(r => r.IsSelected);
        SelectAllVisibleCheck.IsChecked = visibleUnregistered > 0 && visibleSelected >= visibleUnregistered;
    }

    private void RescanAppsBtn_Click(object sender, RoutedEventArgs e) => LoadInstalledAppsAsync();

    private void QuickAddCandidateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is CandidateRow row)
        {
            AddCandidatesToTarget(new[] { row }, targetGroupOverride: null);
        }
    }

    private void CandidatesListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CandidatesListBox.SelectedItem is CandidateRow row)
        {
            AddCandidatesToTarget(new[] { row }, targetGroupOverride: null);
        }
    }

    private void AddSelectedCandidatesBtn_Click(object sender, RoutedEventArgs e)
    {
        List<CandidateRow> selected = GetActiveSourceRows().Where(r => r.IsSelected).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        AddCandidatesToTarget(selected, targetGroupOverride: null);
        foreach (CandidateRow r in selected)
        {
            r.IsSelected = false;
        }
        UpdateSelectionSummary();
    }

    private void AddSelectedAsNewGroupBtn_Click(object sender, RoutedEventArgs e)
    {
        List<CandidateRow> selected = GetActiveSourceRows().Where(r => r.IsSelected).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        string? groupName = PromptTextDialog("新規グループ名", "作成するグループの名前を入力してください:", $"{GetActiveSourceLabel()}");
        if (string.IsNullOrWhiteSpace(groupName))
        {
            return;
        }

        var newGroup = new DockItem
        {
            Type = DockItemType.Group,
            Title = groupName.Trim()
        };
        _workingConfig.Items.Add(newGroup);

        AddCandidatesToTarget(selected, targetGroupOverride: newGroup);
        foreach (CandidateRow r in selected)
        {
            r.IsSelected = false;
        }
        UpdateSelectionSummary();
    }

    private void BulkAddCurrentSourceBtn_Click(object sender, RoutedEventArgs e)
    {
        List<CandidateRow> unregistered = GetActiveSourceRows().Where(r => !r.IsAlreadyRegistered).ToList();
        if (unregistered.Count == 0)
        {
            CandidateStatusText.Text = $"{GetActiveSourceLabel()}の項目はすでにすべて登録済みです。";
            return;
        }

        AddCandidatesToTarget(unregistered, targetGroupOverride: null);
    }

    private void AddCandidatesToTarget(IReadOnlyList<CandidateRow> candidates, DockItem? targetGroupOverride)
    {
        DockItem? targetGroup = targetGroupOverride;
        if (targetGroup is null)
        {
            var target = UnifiedTargetCombo.SelectedItem as TargetChoice;
            if (target?.GroupId is not null)
            {
                targetGroup = _workingConfig.Items.FirstOrDefault(x => x.Id == target.GroupId && x.Type == DockItemType.Group);
            }
        }

        List<DockItem> destList = targetGroup?.Children ?? _workingConfig.Items;
        int added = 0;

        foreach (CandidateRow row in candidates)
        {
            bool existsInDest = destList.Any(x =>
                x.Type == row.ItemType &&
                (x.TargetPath.Equals(row.TargetPath, StringComparison.OrdinalIgnoreCase) ||
                 x.Title.Equals(row.Title, StringComparison.OrdinalIgnoreCase)));
            if (existsInDest && candidates.Count > 1)
            {
                continue;
            }

            destList.Add(new DockItem
            {
                Type = row.ItemType,
                Title = row.Title,
                TargetPath = row.TargetPath
            });
            added++;
        }

        if (added > 0)
        {
            RefreshItemsList(targetGroup is null ? _workingConfig.Items.Count - 1 : null);
            TriggerPreview();
            string destLabel = targetGroup is not null ? $"「📁 {targetGroup.Title}」" : "Dock本体";
            CandidateStatusText.Text = added == 1
                ? $"✅ 「{candidates[0].Title}」を{destLabel}へ追加しました（プレビュー反映済）"
                : $"✅ {added} 件を{destLabel}へまとめて追加しました（プレビュー反映済）";
        }
        else
        {
            CandidateStatusText.Text = "選択されたアイテムは追加先にすでに登録済みです。";
        }
    }

    private string? PromptTextDialog(string title, string prompt, string defaultValue)
    {
        var win = new Window
        {
            Title = title,
            Owner = this,
            Width = 380,
            Height = 165,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(248, 250, 252))
        };

        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock { Text = prompt, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8) });
        var box = new TextBox { Text = defaultValue, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 12) };
        stack.Children.Add(box);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "キャンセル", IsCancel = true, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        var okBtn = new Button { Content = "作成して追加", IsDefault = true, Padding = new Thickness(14, 5, 14, 5) };
        okBtn.Click += (_, _) => { win.DialogResult = true; win.Close(); };
        btns.Children.Add(cancelBtn);
        btns.Children.Add(okBtn);
        stack.Children.Add(btns);

        win.Content = stack;
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return win.ShowDialog() == true ? box.Text : null;
    }

    // --- プリセット・アップデート確認・隠しコマンド ---

    private void LoadPresetBtn_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult res = MessageBox.Show(
            this,
            "現在の登録アイテムを「Windows便利ツール プリセット」（ブラウザ・Office・開発・設定・Classic等）で置き換えますか？",
            "プリセット読込",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (res != MessageBoxResult.Yes)
        {
            return;
        }

        _workingConfig.Items = DefaultPresetService.BuildDefaultItems();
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
            UpdateBadgeText.Text = $"✨ 新バージョン v{result.LatestVersion} あり (クリックで更新)";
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

    // --- 右ペイン: 手動追加・編集・並び替え・削除 ---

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
        string? name = PromptTextDialog("グループ追加", "新しいグループ名を入力してください:", "新しいグループ");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }
        _workingConfig.Items.Add(new DockItem { Type = DockItemType.Group, Title = name.Trim() });
        RefreshItemsList(_workingConfig.Items.Count - 1);
        TriggerPreview();
    }

    private void ItemsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e) => EditItemBtn_Click(sender, e);

    private void EditItemBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = ItemsListBox.SelectedIndex;
        if (idx < 0 || idx >= _workingConfig.Items.Count)
        {
            return;
        }

        DockItem target = _workingConfig.Items[idx];
        if (target.Type == DockItemType.Separator)
        {
            return;
        }

        if (target.Type == DockItemType.Group)
        {
            string? renamed = PromptTextDialog("グループ名を変更", "新しいグループ名を入力してください:", target.Title);
            if (!string.IsNullOrWhiteSpace(renamed))
            {
                target.Title = renamed.Trim();
                RefreshItemsList(idx);
                TriggerPreview();
            }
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

    // --- JSON エクスポート / インポート / 保存 ---

    private void ExportBtn_Click(object sender, RoutedEventArgs e)
    {
        SyncControlsToWorkingConfig();
        var dlg = new SaveFileDialog
        {
            Filter = "JSON ファイル (*.json)|*.json",
            FileName = "dock_config.json"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                _configService.ExportTo(dlg.FileName, _workingConfig);
                MessageBox.Show(this, "設定JSONをエクスポートしました。", "完了", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"エクスポートに失敗しました。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void ImportBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "JSON ファイル (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                DockConfig imported = _configService.ImportFrom(dlg.FileName);
                CopyConfigValues(imported, _workingConfig);
                IconExtractor.ClearCache();
                PopulateControls();
                TriggerPreview();
                MessageBox.Show(this, "設定JSONをインポートしました（プレビュー反映済み。「適用して閉じる」で保存されます）。", "完了", MessageBoxButton.OK, MessageBoxImage.Information);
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
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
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

    private sealed class CandidateRow : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _isAlreadyRegistered;

        public DockItemType ItemType { get; }
        public string Title { get; }
        public string TargetPath { get; }
        public string Subtitle { get; }
        public string Category { get; }
        public string SearchKeywords { get; }
        public ImageSource Icon { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsAlreadyRegistered
        {
            get => _isAlreadyRegistered;
            set
            {
                if (_isAlreadyRegistered != value)
                {
                    _isAlreadyRegistered = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(RegisteredBadgeVisibility));
                }
            }
        }

        public Visibility RegisteredBadgeVisibility => IsAlreadyRegistered ? Visibility.Visible : Visibility.Collapsed;

        public CandidateRow(
            DockItemType itemType,
            string title,
            string targetPath,
            string subtitle,
            string category,
            string searchKeywords,
            ImageSource icon)
        {
            ItemType = itemType;
            Title = title;
            TargetPath = targetPath;
            Subtitle = subtitle;
            Category = category;
            SearchKeywords = searchKeywords;
            Icon = icon;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? prop = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    private sealed class ItemRow
    {
        public DockItem Item { get; }
        public ImageSource? Icon { get; }
        public Visibility IconVisibility => Item.Type == DockItemType.Separator ? Visibility.Collapsed : Visibility.Visible;
        public Visibility BadgeVisibility => Item.Type == DockItemType.Separator ? Visibility.Collapsed : Visibility.Visible;

        public string DisplayTitle => Item.Type switch
        {
            DockItemType.Separator => "──────────── 区切り線 ────────────",
            DockItemType.Group => $"📁 {Item.Title}",
            _ => Item.Title
        };

        public string TypeBadge => Item.Type switch
        {
            DockItemType.Group => $"{Item.Children.Count}件",
            DockItemType.Folder => "Folder",
            DockItemType.Url => "URL",
            DockItemType.App => "App",
            _ => string.Empty
        };

        public string SubText => Item.Type switch
        {
            DockItemType.Separator => string.Empty,
            DockItemType.Group => Item.Children.Count == 0
                ? "空のグループ"
                : string.Join(", ", Item.Children.Take(4).Select(c => c.Title)) + (Item.Children.Count > 4 ? " ..." : string.Empty),
            _ => Item.TargetPath
        };

        public Visibility SubTextVisibility => string.IsNullOrWhiteSpace(SubText) ? Visibility.Collapsed : Visibility.Visible;

        public FontWeight TitleFontWeight => Item.Type == DockItemType.Separator ? FontWeights.Normal : FontWeights.SemiBold;

        public Brush TitleForeground => Item.Type == DockItemType.Separator
            ? new SolidColorBrush(Color.FromRgb(148, 163, 184))
            : new SolidColorBrush(Color.FromRgb(15, 23, 42));

        public ItemRow(DockItem item)
        {
            Item = item;
            Icon = item.Type == DockItemType.Separator ? null : IconExtractor.GetIcon(item);
        }
    }
}
