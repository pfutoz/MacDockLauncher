using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MacDockLauncher.Models;
using MacDockLauncher.Services;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace MacDockLauncher.Views;

public partial class ItemEditDialog : Window
{
    public DockItem ResultItem { get; private set; }
    private bool _isInitializing;

    public ItemEditDialog(DockItem item)
    {
        InitializeComponent();
        ResultItem = item.Clone();

        _isInitializing = true;
        try
        {
            TypeCombo.ItemsSource = new[]
            {
                DockItemType.App,
                DockItemType.Folder,
                DockItemType.Url
            };

            TypeCombo.SelectedItem = ResultItem.Type == DockItemType.Separator ? DockItemType.App : ResultItem.Type;
            TitleBox.Text = ResultItem.Title;
            PathBox.Text = ResultItem.TargetPath;
            ArgsBox.Text = ResultItem.Arguments;
            WorkDirBox.Text = ResultItem.WorkingDirectory;
            IconBox.Text = ResultItem.CustomIconPath;
            AdminCheck.IsChecked = ResultItem.RunAsAdmin;

            // アイコン背景色（全体設定に従う ＋ 既存色 ＋ iMac 5色）
            var bgChoices = new List<NullableColorChoice>
            {
                new(null, "全体設定に従う")
            };
            bgChoices.AddRange(FolderIconRenderer.IconBackgroundChoices.Select(c => new NullableColorChoice(c.Value, c.Label)));
            IconBgCombo.ItemsSource = bgChoices;
            IconBgCombo.DisplayMemberPath = nameof(NullableColorChoice.Label);
            int bgIdx = bgChoices.FindIndex(c => c.Value == ResultItem.IconBackgroundColor);
            IconBgCombo.SelectedIndex = bgIdx >= 0 ? bgIdx : 0;

            // フォルダの色
            var folderColorChoices = FolderIconRenderer.FolderColorChoices
                .Select(c => new ColorChoice(c.Value, c.Label))
                .ToList();
            FolderColorCombo.ItemsSource = folderColorChoices;
            FolderColorCombo.DisplayMemberPath = nameof(ColorChoice.Label);
            int fcIdx = folderColorChoices.FindIndex(c => c.Value == ResultItem.FolderColor);
            FolderColorCombo.SelectedIndex = fcIdx >= 0 ? fcIdx : 0;

            // フォルダの形・図案
            var folderShapeChoices = FolderIconRenderer.FolderShapeChoices
                .Select(c => new ShapeChoice(c.Value, c.Label))
                .ToList();
            FolderShapeCombo.ItemsSource = folderShapeChoices;
            FolderShapeCombo.DisplayMemberPath = nameof(ShapeChoice.Label);
            int fsIdx = folderShapeChoices.FindIndex(c => c.Value == ResultItem.FolderShape);
            FolderShapeCombo.SelectedIndex = fsIdx >= 0 ? fsIdx : 0;
        }
        finally
        {
            _isInitializing = false;
        }

        UpdateFieldState();
        UpdateLivePreview();
    }

    private void TypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }
        UpdateFieldState();
        UpdateLivePreview();
    }

    private void PreviewInput_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }
        UpdateLivePreview();
    }

    private void UpdateFieldState()
    {
        bool isApp = TypeCombo.SelectedItem is DockItemType.App;
        bool isFolder = TypeCombo.SelectedItem is DockItemType.Folder;

        ArgsBox.IsEnabled = isApp;
        WorkDirBox.IsEnabled = isApp;
        AdminCheck.IsEnabled = isApp;
        BrowsePathBtn.IsEnabled = TypeCombo.SelectedItem is not DockItemType.Url;

        Visibility folderVis = isFolder ? Visibility.Visible : Visibility.Collapsed;
        FolderColorLabel.Visibility = folderVis;
        FolderColorCombo.Visibility = folderVis;
        FolderShapeLabel.Visibility = folderVis;
        FolderShapeCombo.Visibility = folderVis;
    }

    private void UpdateLivePreview()
    {
        var tempItem = new DockItem
        {
            Type = TypeCombo.SelectedItem is DockItemType t ? t : DockItemType.App,
            Title = TitleBox.Text.Trim(),
            TargetPath = PathBox.Text.Trim(),
            Arguments = ArgsBox.Text.Trim(),
            CustomIconPath = IconBox.Text.Trim(),
            IconBackgroundColor = (IconBgCombo.SelectedItem as NullableColorChoice)?.Value,
            FolderColor = (FolderColorCombo.SelectedItem as ColorChoice)?.Value ?? IconCandyColor.None,
            FolderShape = (FolderShapeCombo.SelectedItem as ShapeChoice)?.Value ?? FolderIconShape.SystemDefault
        };

        IconCandyColor previewBg = tempItem.IconBackgroundColor ?? IconCandyColor.None;
        PreviewSlotBorder.Background = FolderIconRenderer.GetIconBackgroundBrush(previewBg);
        PreviewSlotBorder.BorderBrush = FolderIconRenderer.GetIconBorderBrush(previewBg);
        PreviewSlotBorder.BorderThickness = previewBg == IconCandyColor.None ? new Thickness(0) : new Thickness(1.0);
        PreviewIconImage.Source = IconExtractor.GetIcon(tempItem);
    }

    private void BrowsePathBtn_Click(object sender, RoutedEventArgs e)
    {
        if (TypeCombo.SelectedItem is DockItemType.Folder)
        {
            using var dialog = new Forms.FolderBrowserDialog();
            if (dialog.ShowDialog() == Forms.DialogResult.OK)
            {
                PathBox.Text = dialog.SelectedPath;
                if (string.IsNullOrWhiteSpace(TitleBox.Text))
                {
                    TitleBox.Text = new DirectoryInfo(dialog.SelectedPath).Name;
                }
            }
            return;
        }

        var ofd = new OpenFileDialog
        {
            Title = "起動するファイルを選択",
            Filter = "実行ファイル・ショートカット|*.exe;*.lnk;*.appref-ms;*.bat;*.cmd;*.ps1|すべてのファイル|*.*"
        };

        if (ofd.ShowDialog(this) == true)
        {
            PathBox.Text = ofd.FileName;
            if (string.IsNullOrWhiteSpace(TitleBox.Text))
            {
                TitleBox.Text = Path.GetFileNameWithoutExtension(ofd.FileName);
            }
            if (string.IsNullOrWhiteSpace(WorkDirBox.Text))
            {
                WorkDirBox.Text = Path.GetDirectoryName(ofd.FileName) ?? string.Empty;
            }
        }
    }

    private void BrowseIconBtn_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Title = "カスタムアイコンを選択",
            Filter = "画像・アイコン|*.png;*.ico;*.jpg;*.jpeg;*.exe|すべてのファイル|*.*"
        };
        if (ofd.ShowDialog(this) == true)
        {
            IconBox.Text = ofd.FileName;
        }
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PathBox.Text))
        {
            MessageBox.Show(this, "パスまたはURLを入力してください。", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ResultItem.Type = TypeCombo.SelectedItem is DockItemType t ? t : DockItemType.App;
        ResultItem.TargetPath = PathBox.Text.Trim();
        ResultItem.Title = string.IsNullOrWhiteSpace(TitleBox.Text)
            ? ResultItem.TargetPath
            : TitleBox.Text.Trim();
        ResultItem.Arguments = ArgsBox.Text.Trim();
        ResultItem.WorkingDirectory = WorkDirBox.Text.Trim();
        ResultItem.CustomIconPath = IconBox.Text.Trim();
        ResultItem.RunAsAdmin = AdminCheck.IsChecked == true;
        ResultItem.IconBackgroundColor = (IconBgCombo.SelectedItem as NullableColorChoice)?.Value;
        ResultItem.FolderColor = (FolderColorCombo.SelectedItem as ColorChoice)?.Value ?? IconCandyColor.None;
        ResultItem.FolderShape = (FolderShapeCombo.SelectedItem as ShapeChoice)?.Value ?? FolderIconShape.SystemDefault;

        DialogResult = true;
        Close();
    }

    private sealed record NullableColorChoice(IconCandyColor? Value, string Label);
    private sealed record ColorChoice(IconCandyColor Value, string Label);
    private sealed record ShapeChoice(FolderIconShape Value, string Label);
}
