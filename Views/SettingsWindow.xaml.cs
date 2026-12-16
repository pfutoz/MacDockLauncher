using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
    private readonly Action<DockConfig> _onSaved;
    private readonly DockConfig _workingConfig;
    private List<InstalledAppRow> _allInstalledApps = new();
    private int _secretClickCount;
    private DateTime _lastSecretClickUtc = DateTime.MinValue;

    public SettingsWindow(ConfigService configService, DockConfig currentConfig, Action<DockConfig> onSaved)
    {
        InitializeComponent();

        _configService = configService;
        _onSaved = onSaved;
        _workingConfig = CloneConfig(currentConfig);

        PopulateControls();
        LoadInstalledAppsAsync();
    }

    private void PopulateControls()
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

        Forms.Screen[] screens = Forms.Screen.AllScreens;
        var monitorList = screens.Select((s, idx) =>
            $"ディスプレイ {idx + 1}{(s.Primary ? " (メイン)" : "")} - {s.Bounds.Width}x{s.Bounds.Height}").ToList();
        MonitorCombo.ItemsSource = monitorList;
        MonitorCombo.SelectedIndex = Math.Clamp(_workingConfig.MonitorIndex, 0, Math.Max(0, monitorList.Count - 1));

        ThemeCombo.ItemsSource = new[]
        {
            new EnumChoice<DockTheme>(DockTheme.DarkGlass, "ダークグラス（Mac標準風）"),
            new EnumChoice<DockTheme>(DockTheme.LightGlass, "ライトグラス（明るい半透明）")
        };
        ThemeCombo.DisplayMemberPath = nameof(EnumChoice<DockTheme>.Label);
        ThemeCombo.SelectedIndex = _workingConfig.Theme == DockTheme.LightGlass ? 1 : 0;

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
        ShowRecentStackCheck.IsChecked = _workingConfig.ShowRecentStack;
        MagCheck.IsChecked = _workingConfig.EnableMagnification;
        StartupCheck.IsChecked = StartupService.IsEnabled();
        ConfigPathText.Text = $"現在の設定ファイル: {_configService.ConfigPath}";

        UpdateSliderLabels();
        RefreshItemsList();
    }

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
        {
            return;
        }
        UpdateSliderLabels();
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
        string? prevId = (AddTargetCombo.SelectedItem as TargetChoice)?.GroupId;
        var choices = new List<TargetChoice> { new(null, "Dock本体（ルート）") };
        foreach (DockItem grp in _workingConfig.Items.Where(x => x.Type == DockItemType.Group))
        {
            choices.Add(new TargetChoice(grp.Id, $"📁 {grp.Title}"));
        }

        AddTargetCombo.ItemsSource = choices;
        AddTargetCombo.DisplayMemberPath = nameof(TargetChoice.Label);
        int matchIdx = choices.FindIndex(c => c.GroupId == prevId);
        AddTargetCombo.SelectedIndex = matchIdx >= 0 ? matchIdx : 0;
    }

    private async void LoadInstalledAppsAsync()
    {
        AppAddStatusText.Text = "インストール済みアプリをスキャン中...";
        List<InstalledAppEntry> entries = await Task.Run(InstalledAppsService.GetInstalledApps);
        _allInstalledApps = entries.Select(e => new InstalledAppRow(
            e,
            IconExtractor.GetIcon(new DockItem { Type = DockItemType.App, Title = e.Title, TargetPath = e.ShortcutPath })
        )).ToList();

        ApplyAppFilter();
        AppAddStatusText.Text = $"{_allInstalledApps.Count} 件のアプリが見つかりました。";
    }

    private void ApplyAppFilter()
    {
        string q = (AppSearchBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
        {
            InstalledAppsListBox.ItemsSource = _allInstalledApps;
        }
        else
        {
            InstalledAppsListBox.ItemsSource = _allInstalledApps
                .Where(a => a.Entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            a.Entry.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    private void AppSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyAppFilter();

    private void RescanAppsBtn_Click(object sender, RoutedEventArgs e) => LoadInstalledAppsAsync();

    private void QuickAddAppBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is InstalledAppRow row)
        {
            AddInstalledAppToTarget(row.Entry);
        }
    }

    private void InstalledAppsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (InstalledAppsListBox.SelectedItem is InstalledAppRow row)
        {
            AddInstalledAppToTarget(row.Entry);
        }
    }

    private void AddInstalledAppToTarget(InstalledAppEntry entry)
    {
        var newItem = new DockItem
        {
            Type = DockItemType.App,
            Title = entry.Title,
            TargetPath = entry.ShortcutPath
        };

        var target = AddTargetCombo.SelectedItem as TargetChoice;
        if (target?.GroupId is not null)
        {
            DockItem? grp = _workingConfig.Items.FirstOrDefault(x => x.Id == target.GroupId && x.Type == DockItemType.Group);
            if (grp is not null)
            {
                grp.Children.Add(newItem);
                RefreshItemsList();
                AppAddStatusText.Text = $"✅ 「{entry.Title}」を「📁 {grp.Title}」に追加しました（「適用して閉じる」で反映）";
                return;
            }
        }

        _workingConfig.Items.Add(newItem);
        RefreshItemsList(_workingConfig.Items.Count - 1);
        AppAddStatusText.Text = $"✅ 「{entry.Title}」をDock本体に追加しました（「適用して閉じる」で反映）";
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
        MessageBox.Show(this, "Windows便利ツール プリセットを読み込みました。「適用して閉じる」でDockへ反映されます。", "完了", MessageBoxButton.OK, MessageBoxImage.Information);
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
        MessageBox.Show(
            this,
            added > 0
                ? $"院内専用ツール（{added} 項目）を追加しました。「適用して閉じる」でDockへ反映されます。"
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
        }
    }

    private void AddUrlBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ItemEditDialog(new DockItem { Type = DockItemType.Url }) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _workingConfig.Items.Add(dlg.ResultItem);
            RefreshItemsList(_workingConfig.Items.Count - 1);
        }
    }

    private void AddSepBtn_Click(object sender, RoutedEventArgs e)
    {
        _workingConfig.Items.Add(new DockItem { Type = DockItemType.Separator, Title = "区切り線" });
        RefreshItemsList(_workingConfig.Items.Count - 1);
    }

    private void AddGroupBtn_Click(object sender, RoutedEventArgs e)
    {
        _workingConfig.Items.Add(new DockItem { Type = DockItemType.Group, Title = "新しいグループ" });
        RefreshItemsList(_workingConfig.Items.Count - 1);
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
                MessageBox.Show(this, "設定を読み込みました。「適用して閉じる」で反映されます。", "インポート完了", MessageBoxButton.OK, MessageBoxImage.Information);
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

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void SyncControlsToWorkingConfig()
    {
        if (EdgeCombo.SelectedItem is EnumChoice<DockEdge> edgeChoice)
        {
            _workingConfig.Edge = edgeChoice.Value;
        }
        _workingConfig.MonitorIndex = Math.Max(0, MonitorCombo.SelectedIndex);
        if (ThemeCombo.SelectedItem is EnumChoice<DockTheme> themeChoice)
        {
            _workingConfig.Theme = themeChoice.Value;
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
        _workingConfig.ShowRecentStack = ShowRecentStackCheck.IsChecked == true;
        _workingConfig.EnableMagnification = MagCheck.IsChecked == true;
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
        dst.ShowRecentStack = src.ShowRecentStack;
        dst.RecentMaxCount = src.RecentMaxCount;
        dst.Theme = src.Theme;
        dst.BackgroundOpacity = src.BackgroundOpacity;
        dst.Items = src.Items.Select(i => i.Clone()).ToList();
    }

    private sealed record EnumChoice<T>(T Value, string Label);
    private sealed record TargetChoice(string? GroupId, string Label);
    private sealed record InstalledAppRow(InstalledAppEntry Entry, ImageSource Icon);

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

