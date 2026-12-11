using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MacDockLauncher.Models;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace MacDockLauncher.Views;

public partial class ItemEditDialog : Window
{
    public DockItem ResultItem { get; private set; }

    public ItemEditDialog(DockItem item)
    {
        InitializeComponent();
        ResultItem = item.Clone();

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

        UpdateFieldState();
    }

    private void TypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateFieldState();
    }

    private void UpdateFieldState()
    {
        bool isApp = TypeCombo.SelectedItem is DockItemType.App;
        ArgsBox.IsEnabled = isApp;
        WorkDirBox.IsEnabled = isApp;
        AdminCheck.IsEnabled = isApp;
        BrowsePathBtn.IsEnabled = TypeCombo.SelectedItem is not DockItemType.Url;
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

        DialogResult = true;
        Close();
    }
}

