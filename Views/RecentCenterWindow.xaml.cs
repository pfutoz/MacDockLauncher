using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MacDockLauncher.Models;
using MacDockLauncher.Services;

namespace MacDockLauncher.Views;

public partial class RecentCenterWindow : Window
{
    private readonly DockConfig _config;
    private readonly Action<DockItem> _onPinToDock;
    private RecentSnapshot _snapshot = new();

    public RecentCenterWindow(DockConfig config, Action<DockItem> onPinToDock)
    {
        InitializeComponent();
        _config = config;
        _onPinToDock = onPinToDock;
        LoadDataAsync();
    }

    public async void LoadDataAsync()
    {
        StatusText.Text = "最近の項目を読み込み中...";
        int max = Math.Max(20, _config.RecentMaxCount);
        _snapshot = await Task.Run(() => RecentItemsService.GetRecentSnapshot(max));
        RenderAll();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RenderAll();
    }

    private void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        LoadDataAsync();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void RenderAll()
    {
        string q = (SearchBox.Text ?? string.Empty).Trim();

        List<RecentEntry> files = Filter(_snapshot.Files, q);
        List<RecentEntry> servers = Filter(_snapshot.Servers, q);
        List<RecentEntry> urls = Filter(_snapshot.Urls, q);
        List<RecentEntry> apps = Filter(_snapshot.Apps, q);

        TabFiles.Header = $"📄 ファイル ({files.Count})";
        TabServers.Header = $"🌐 サーバー ({servers.Count})";
        TabUrls.Header = $"🔗 URL ({urls.Count})";
        TabApps.Header = $"🚀 アプリ ({apps.Count})";

        RenderSinglePanel(FilesPanel, files, "最近使ったファイル・フォルダはありません。");
        RenderSinglePanel(ServersPanel, servers, "最近アクセスしたサーバー・共有フォルダはありません。");
        RenderSinglePanel(UrlsPanel, urls, "最近のURL履歴はありません（DockからURLを開くと自動で記録されます）。");
        RenderSinglePanel(AppsPanel, apps, "最近使ったアプリはありません。");

        AllPanel.Children.Clear();
        AddCategoryBlock(AllPanel, "🌐 サーバー・共有フォルダ", servers);
        AddCategoryBlock(AllPanel, "🚀 最近使った・起動中のアプリ", apps);
        AddCategoryBlock(AllPanel, "🔗 最近のURL", urls);
        AddCategoryBlock(AllPanel, "📄 最近使ったファイル・フォルダ", files);

        if (AllPanel.Children.Count == 0)
        {
            AllPanel.Children.Add(CreateEmptyHint("該当する項目が見つかりませんでした。"));
        }

        int total = files.Count + servers.Count + urls.Count + apps.Count;
        StatusText.Text = $"合計 {total} 件表示中（行をダブルクリックで開く / 📂でエクスプローラー表示）";
    }

    private static List<RecentEntry> Filter(List<RecentEntry> source, string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return source;
        }

        return source
            .Where(e => e.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        e.TargetPath.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void RenderSinglePanel(StackPanel panel, List<RecentEntry> entries, string emptyMessage)
    {
        panel.Children.Clear();
        if (entries.Count == 0)
        {
            panel.Children.Add(CreateEmptyHint(emptyMessage));
            return;
        }

        foreach (RecentEntry entry in entries)
        {
            panel.Children.Add(CreateEntryRow(entry));
        }
    }

    private void AddCategoryBlock(StackPanel panel, string heading, List<RecentEntry> entries)
    {
        if (entries.Count == 0)
        {
            return;
        }

        panel.Children.Add(new TextBlock
        {
            Text = $"{heading} ({entries.Count})",
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(30, 58, 138)),
            Margin = new Thickness(4, panel.Children.Count > 0 ? 14 : 2, 4, 6)
        });

        foreach (RecentEntry entry in entries.Take(10))
        {
            panel.Children.Add(CreateEntryRow(entry));
        }
    }

    private UIElement CreateEntryRow(RecentEntry entry)
    {
        DockItem dockItem = entry.ToDockItem();

        var img = new Image
        {
            Source = IconExtractor.GetIcon(dockItem),
            Width = 28,
            Height = 28,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        if (dockItem.Type == DockItemType.Url)
        {
            _ = Task.Run(async () =>
            {
                ImageSource? fav = await IconExtractor.FetchUrlFaviconAsync(dockItem).ConfigureAwait(false);
                if (fav is not null)
                {
                    _ = Dispatcher.BeginInvoke(() => img.Source = fav);
                }
            });
        }

        var titleText = new TextBlock
        {
            Text = entry.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var pathText = new TextBlock
        {
            Text = entry.TargetPath,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        infoStack.Children.Add(titleText);
        infoStack.Children.Add(pathText);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };

        var openBtn = new Button
        {
            Content = "開く",
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 6, 0),
            Style = (Style)FindResource("PrimaryButton")
        };
        openBtn.Click += (_, _) => LaunchSafely(dockItem);
        actions.Children.Add(openBtn);

        if (entry.CanOpenInExplorer)
        {
            var expBtn = new Button
            {
                Content = "📂 エクスプローラー",
                Padding = new Thickness(8, 4, 8, 4),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 6, 0),
                Style = (Style)FindResource("ModernButton"),
                ToolTip = "エクスプローラーで場所を開く"
            };
            expBtn.Click += (_, _) => OpenInExplorerSafely(entry.TargetPath);
            actions.Children.Add(expBtn);
        }

        var pinBtn = new Button
        {
            Content = "📌 Dock追加",
            Padding = new Thickness(8, 4, 8, 4),
            FontSize = 11.5,
            Style = (Style)FindResource("ModernButton"),
            ToolTip = "Dockへ固定登録"
        };
        pinBtn.Click += (_, _) =>
        {
            _onPinToDock(dockItem);
            StatusText.Text = $"✅ 「{entry.Title}」をDockに固定登録しました。";
        };
        actions.Children.Add(pinBtn);

        var grid = new DockPanel();
        DockPanel.SetDock(img, Dock.Left);
        DockPanel.SetDock(actions, Dock.Right);
        grid.Children.Add(img);
        grid.Children.Add(actions);
        grid.Children.Add(infoStack);

        var border = new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 6),
            Cursor = Cursors.Hand,
            Child = grid
        };

        border.MouseEnter += (_, _) => border.Background = new SolidColorBrush(Color.FromRgb(239, 246, 255));
        border.MouseLeave += (_, _) => border.Background = Brushes.White;
        border.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                LaunchSafely(dockItem);
            }
        };

        return border;
    }

    private static TextBlock CreateEmptyHint(string message) => new()
    {
        Text = message,
        Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
        FontSize = 13,
        Margin = new Thickness(8, 24, 8, 24),
        TextAlignment = TextAlignment.Center
    };

    private void LaunchSafely(DockItem item)
    {
        try
        {
            ItemLauncher.Launch(item);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"「{item.Title}」を開けませんでした。\n{ex.Message}", "起動エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenInExplorerSafely(string targetPath)
    {
        try
        {
            ItemLauncher.OpenInExplorer(targetPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"エクスプローラーで開けませんでした。\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

