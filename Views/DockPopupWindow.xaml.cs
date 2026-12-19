using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MacDockLauncher.Models;
using MacDockLauncher.Services;
using Forms = System.Windows.Forms;

namespace MacDockLauncher.Views;

public partial class DockPopupWindow : Window
{
    /// <summary>グループポップアップ内からDockルートへアイテムをドラッグ取り出しする際のカスタムデータ形式</summary>
    public const string ExtractFromGroupFormat = "MacDockLauncher.ExtractFromGroup";

    private readonly DockConfig _config;
    private readonly Action _onConfigMutated;
    private readonly Action<DockItem> _onPinToDock;
    private readonly DockItem? _groupItem;
    private readonly bool _isRecentMode;
    private bool _suppressDeactivate;
    private bool _isClosing;
    private bool _isDraggingChild;
    private Point _childDragStart;
    private DockItem? _childDragCandidate;

    private DockPopupWindow(
        DockConfig config,
        DockItem? groupItem,
        bool isRecentMode,
        Action onConfigMutated,
        Action<DockItem> onPinToDock)
    {
        InitializeComponent();
        Closing += (_, _) => _isClosing = true;
        _config = config;
        _groupItem = groupItem;
        _isRecentMode = isRecentMode;
        _onConfigMutated = onConfigMutated;
        _onPinToDock = onPinToDock;

        ApplyTheme();

        if (_isRecentMode)
        {
            BuildRecentMode();
        }
        else if (_groupItem is not null)
        {
            BuildGroupMode();
        }
    }

    public static DockPopupWindow CreateForGroup(
        DockConfig config,
        DockItem groupItem,
        Action onConfigMutated,
        Action<DockItem> onPinToDock)
        => new(config, groupItem, isRecentMode: false, onConfigMutated, onPinToDock);

    public static DockPopupWindow CreateForRecent(
        DockConfig config,
        Action onConfigMutated,
        Action<DockItem> onPinToDock)
        => new(config, groupItem: null, isRecentMode: true, onConfigMutated, onPinToDock);

    public void ShowNearAnchor(FrameworkElement anchor)
    {
        Show();
        UpdateLayout();
        PositionNearAnchor(anchor);

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140));
        BeginAnimation(OpacityProperty, fade);
        Activate();
    }

    private void ApplyTheme()
    {
        bool isLight = _config.Theme == DockTheme.LightGlass;
        if (isLight)
        {
            PopupBorder.Background = new SolidColorBrush(Color.FromArgb(240, 248, 250, 252));
            PopupBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(140, 148, 163, 184));
            HeaderTitle.Foreground = new SolidColorBrush(Color.FromRgb(30, 58, 138));
            FooterHint.Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105));
        }
        else
        {
            PopupBorder.Background = new SolidColorBrush(Color.FromArgb(238, 22, 32, 50));
            PopupBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255));
            HeaderTitle.Foreground = Brushes.White;
            FooterHint.Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225));
        }
    }

    private Brush PrimaryTextBrush => _config.Theme == DockTheme.LightGlass
        ? new SolidColorBrush(Color.FromRgb(30, 41, 59))
        : Brushes.White;

    private Brush MutedTextBrush => _config.Theme == DockTheme.LightGlass
        ? new SolidColorBrush(Color.FromRgb(100, 116, 139))
        : new SolidColorBrush(Color.FromRgb(148, 163, 184));

    private Brush HoverCardBrush => _config.Theme == DockTheme.LightGlass
        ? new SolidColorBrush(Color.FromArgb(190, 219, 234, 254))
        : new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));

    // =========================================================
    // モード1: グループ展開 (Mac Launchpad / Stacks グリッド風)
    // =========================================================
    private void BuildGroupMode()
    {
        if (_groupItem is null)
        {
            return;
        }

        HeaderTitle.Text = $"📁 {_groupItem.Title}";
        FooterHint.Text = "ファイル・URLをここへドラッグ＆ドロップで追加できます。右クリックで編集・取り出し。";

        HeaderActions.Children.Clear();
        HeaderActions.Children.Add(CreateMiniHeaderButton("+ URL", () => AddChildItem(DockItemType.Url)));
        HeaderActions.Children.Add(CreateMiniHeaderButton("+ アプリ", () => AddChildItem(DockItemType.App)));

        RefreshGroupBody();
    }

    private void RefreshGroupBody()
    {
        BodyPanel.Children.Clear();
        if (_groupItem is null)
        {
            return;
        }

        if (_groupItem.Children.Count == 0)
        {
            BodyPanel.Children.Add(new TextBlock
            {
                Text = "グループは空です。\nアプリやURLをここへドロップするか、右上の「+ URL」「+ アプリ」から追加してください。",
                Foreground = MutedTextBrush,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 18, 4, 18),
                TextAlignment = TextAlignment.Center
            });
            return;
        }

        var grid = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 400 };
        foreach (DockItem child in _groupItem.Children)
        {
            grid.Children.Add(CreateGroupTile(child));
        }

        BodyPanel.Children.Add(grid);
    }

    private UIElement CreateGroupTile(DockItem child)
    {
        var img = new Image
        {
            Source = IconExtractor.GetIcon(child),
            Width = 44,
            Height = 44,
            Stretch = Stretch.Uniform
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        if (child.Type == DockItemType.Url && string.IsNullOrWhiteSpace(child.CustomIconPath))
        {
            _ = Task.Run(async () =>
            {
                ImageSource? fav = await IconExtractor.FetchUrlFaviconAsync(child).ConfigureAwait(false);
                if (fav is not null && !_isClosing)
                {
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        if (!_isClosing)
                        {
                            img.Source = fav;
                        }
                    });
                }
            });
        }

        var label = new TextBlock
        {
            Text = child.Title,
            Foreground = PrimaryTextBrush,
            FontSize = 11.5,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 78,
            Margin = new Thickness(0, 5, 0, 0)
        };

        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        stack.Children.Add(img);
        stack.Children.Add(label);

        var card = new Border
        {
            Width = 88,
            Padding = new Thickness(4, 8, 4, 8),
            Margin = new Thickness(3),
            CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            AllowDrop = true,
            Cursor = Cursors.Hand,
            ToolTip = $"{child.Title}\n{child.TargetPath}",
            Child = stack
        };

        card.MouseEnter += (_, _) => card.Background = HoverCardBrush;
        card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
        card.DragOver += (_, e) =>
        {
            if (_groupItem is not null && e.Data.GetDataPresent(ExtractFromGroupFormat))
            {
                string? payload = e.Data.GetData(ExtractFromGroupFormat) as string;
                string[] parts = (payload ?? string.Empty).Split('|');
                if (parts.Length == 2 && parts[0] == _groupItem.Id && parts[1] != child.Id)
                {
                    Point pt = e.GetPosition(card);
                    bool insertAfter = card.ActualWidth > 0 && pt.X >= card.ActualWidth / 2.0;
                    card.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                    card.BorderThickness = insertAfter ? new Thickness(0, 0, 3.5, 0) : new Thickness(3.5, 0, 0, 0);
                    e.Effects = DragDropEffects.Move;
                    e.Handled = true;
                    return;
                }
            }
        };
        card.DragLeave += (_, _) =>
        {
            card.BorderBrush = Brushes.Transparent;
            card.BorderThickness = new Thickness(0);
        };
        card.Drop += (_, e) =>
        {
            card.BorderBrush = Brushes.Transparent;
            card.BorderThickness = new Thickness(0);
            if (_groupItem is null || !e.Data.GetDataPresent(ExtractFromGroupFormat))
            {
                return;
            }

            string? payload = e.Data.GetData(ExtractFromGroupFormat) as string;
            string[] parts = (payload ?? string.Empty).Split('|');
            if (parts.Length == 2 && parts[0] == _groupItem.Id && parts[1] != child.Id)
            {
                DockItem? moved = _groupItem.Children.FirstOrDefault(c => c.Id == parts[1]);
                if (moved is not null)
                {
                    Point pt = e.GetPosition(card);
                    bool insertAfter = card.ActualWidth > 0 && pt.X >= card.ActualWidth / 2.0;
                    _groupItem.Children.Remove(moved);
                    int targetIdx = _groupItem.Children.IndexOf(child);
                    if (targetIdx < 0)
                    {
                        _groupItem.Children.Add(moved);
                    }
                    else
                    {
                        int insertIdx = Math.Clamp(insertAfter ? targetIdx + 1 : targetIdx, 0, _groupItem.Children.Count);
                        _groupItem.Children.Insert(insertIdx, moved);
                    }
                    _onConfigMutated();
                    RefreshGroupBody();
                    e.Effects = DragDropEffects.Move;
                    e.Handled = true;
                }
            }
        };
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _childDragStart = e.GetPosition(this);
            _childDragCandidate = child;
        };
        card.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed ||
                _childDragCandidate is null ||
                _isDraggingChild ||
                _groupItem is null)
            {
                return;
            }

            Point cur = e.GetPosition(this);
            if (Math.Abs(cur.X - _childDragStart.X) > 7 || Math.Abs(cur.Y - _childDragStart.Y) > 7)
            {
                _isDraggingChild = true;
                _suppressDeactivate = true;
                card.Opacity = 0.4;
                try
                {
                    // "グループID|子アイテムID" 形式でDockWindowへ受け渡す
                    var data = new DataObject(ExtractFromGroupFormat, $"{_groupItem.Id}|{_childDragCandidate.Id}");
                    DragDropEffects result = DragDrop.DoDragDrop(card, data, DragDropEffects.Move);
                    if (result == DragDropEffects.Move && !_isClosing)
                    {
                        RefreshGroupBody();
                    }
                }
                finally
                {
                    card.Opacity = 1.0;
                    _isDraggingChild = false;
                    _childDragCandidate = null;
                    _suppressDeactivate = false;
                }
            }
        };
        card.MouseLeftButtonUp += (_, _) =>
        {
            if (_isDraggingChild)
            {
                return;
            }
            _childDragCandidate = null;
            LaunchItemAndClose(child, forceAdmin: false);
        };

        var menu = new ContextMenu();
        menu.Opened += (_, _) => _suppressDeactivate = true;
        menu.Closed += (_, _) => _suppressDeactivate = false;

        var openMi = new MenuItem { Header = "開く" };
        openMi.Click += (_, _) => LaunchItemAndClose(child, forceAdmin: false);
        menu.Items.Add(openMi);

        if (child.Type == DockItemType.App)
        {
            var adminMi = new MenuItem { Header = "管理者として実行" };
            adminMi.Click += (_, _) => LaunchItemAndClose(child, forceAdmin: true);
            menu.Items.Add(adminMi);
        }

        if (child.Type is DockItemType.App or DockItemType.Folder &&
            !child.TargetPath.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            var expMi = new MenuItem { Header = "📂 エクスプローラーで開く" };
            expMi.Click += (_, _) =>
            {
                try { ItemLauncher.OpenInExplorer(child.TargetPath); SafeClose(); }
                catch (Exception ex) { DebugLogger.Error("OpenInExplorer", ex); MessageBox.Show(this, ex.Message, "エラー", MessageBoxButton.OK, MessageBoxImage.Error); }
            };
            menu.Items.Add(expMi);
        }

        menu.Items.Add(new Separator());

        var editMi = new MenuItem { Header = "編集..." };
        editMi.Click += (_, _) => EditChildItem(child);
        menu.Items.Add(editMi);

        if (_groupItem is not null && _groupItem.Children.Count > 1)
        {
            int curIdx = _groupItem.Children.IndexOf(child);
            var movePrevMi = new MenuItem { Header = "← 前へ移動", IsEnabled = curIdx > 0 };
            movePrevMi.Click += (_, _) =>
            {
                int idx = _groupItem.Children.IndexOf(child);
                if (idx > 0)
                {
                    (_groupItem.Children[idx - 1], _groupItem.Children[idx]) = (_groupItem.Children[idx], _groupItem.Children[idx - 1]);
                    _onConfigMutated();
                    RefreshGroupBody();
                }
            };
            menu.Items.Add(movePrevMi);

            var moveNextMi = new MenuItem { Header = "→ 後ろへ移動", IsEnabled = curIdx >= 0 && curIdx < _groupItem.Children.Count - 1 };
            moveNextMi.Click += (_, _) =>
            {
                int idx = _groupItem.Children.IndexOf(child);
                if (idx >= 0 && idx < _groupItem.Children.Count - 1)
                {
                    (_groupItem.Children[idx + 1], _groupItem.Children[idx]) = (_groupItem.Children[idx], _groupItem.Children[idx + 1]);
                    _onConfigMutated();
                    RefreshGroupBody();
                }
            };
            menu.Items.Add(moveNextMi);
        }

        // 別のグループへ移動サブメニュー
        if (_groupItem is not null)
        {
            List<DockItem> otherGroups = _config.Items
                .Where(x => x.Type == DockItemType.Group && x.Id != _groupItem.Id)
                .ToList();
            if (otherGroups.Count > 0)
            {
                var moveOtherGrp = new MenuItem { Header = "📁 別のグループへ移動" };
                foreach (DockItem dstGrp in otherGroups)
                {
                    DockItem capturedDst = dstGrp;
                    var opt = new MenuItem { Header = $"📁 {dstGrp.Title}" };
                    opt.Click += (_, _) =>
                    {
                        _groupItem.Children.Remove(child);
                        capturedDst.Children.Add(child);
                        _onConfigMutated();
                        RefreshGroupBody();
                    };
                    moveOtherGrp.Items.Add(opt);
                }
                menu.Items.Add(moveOtherGrp);
            }
        }

        var moveOutMi = new MenuItem { Header = "グループから出してDockへ置く" };
        moveOutMi.Click += (_, _) =>
        {
            if (_groupItem is not null)
            {
                _groupItem.Children.Remove(child);
                _onPinToDock(child);
                _onConfigMutated();
                RefreshGroupBody();
            }
        };
        menu.Items.Add(moveOutMi);

        var delMi = new MenuItem { Header = "削除" };
        delMi.Click += (_, _) =>
        {
            if (_groupItem is not null)
            {
                _groupItem.Children.Remove(child);
                _onConfigMutated();
                RefreshGroupBody();
            }
        };
        menu.Items.Add(delMi);

        card.ContextMenu = menu;
        return card;
    }

    private void AddChildItem(DockItemType type)
    {
        if (_groupItem is null)
        {
            return;
        }

        _suppressDeactivate = true;
        try
        {
            var dlg = new ItemEditDialog(new DockItem { Type = type }) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _groupItem.Children.Add(dlg.ResultItem);
                _onConfigMutated();
                RefreshGroupBody();
            }
        }
        finally
        {
            _suppressDeactivate = false;
            Activate();
        }
    }

    private void EditChildItem(DockItem child)
    {
        if (_groupItem is null)
        {
            return;
        }

        _suppressDeactivate = true;
        try
        {
            var dlg = new ItemEditDialog(child) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                int idx = _groupItem.Children.IndexOf(child);
                if (idx >= 0)
                {
                    _groupItem.Children[idx] = dlg.ResultItem;
                    IconExtractor.ClearCache();
                    _onConfigMutated();
                    RefreshGroupBody();
                }
            }
        }
        finally
        {
            _suppressDeactivate = false;
            Activate();
        }
    }

    // =========================================================
    // モード2: 最近使ったファイル・サーバー (Mac Stacks風リスト)
    // =========================================================
    private void BuildRecentMode()
    {
        HeaderTitle.Text = "🕒 最近使ったファイル・サーバー";
        FooterHint.Text = "クリックで開きます。右クリックでDockへ固定（ピン留め）できます。";

        HeaderActions.Children.Clear();
        HeaderActions.Children.Add(CreateMiniHeaderButton("更新", LoadRecentItemsAsync));

        LoadRecentItemsAsync();
    }

    private async void LoadRecentItemsAsync()
    {
        BodyPanel.Children.Clear();
        BodyPanel.Children.Add(new TextBlock
        {
            Text = "読み込み中...",
            Foreground = MutedTextBrush,
            FontSize = 12.5,
            Margin = new Thickness(4, 16, 4, 16),
            TextAlignment = TextAlignment.Center
        });

        int max = _config.RecentMaxCount;
        RecentSnapshot snap = await Task.Run(() => RecentItemsService.GetRecentSnapshot(max));
        var servers = snap.Servers;
        var files = snap.Files;

        BodyPanel.Children.Clear();

        if (servers.Count == 0 && files.Count == 0)
        {
            BodyPanel.Children.Add(new TextBlock
            {
                Text = "最近使ったファイルやサーバーが見つかりませんでした。",
                Foreground = MutedTextBrush,
                FontSize = 12.5,
                Margin = new Thickness(4, 16, 4, 16),
                TextAlignment = TextAlignment.Center
            });
            return;
        }

        if (servers.Count > 0)
        {
            BodyPanel.Children.Add(CreateSectionHeader("🌐 最近のサーバー・共有フォルダ"));
            foreach (RecentEntry entry in servers)
            {
                BodyPanel.Children.Add(CreateRecentRow(entry));
            }
        }

        if (files.Count > 0)
        {
            BodyPanel.Children.Add(CreateSectionHeader("📄 最近使ったファイル・フォルダ", topMargin: servers.Count > 0 ? 10 : 0));
            foreach (RecentEntry entry in files)
            {
                BodyPanel.Children.Add(CreateRecentRow(entry));
            }
        }
    }

    private UIElement CreateSectionHeader(string title, double topMargin = 0)
    {
        return new TextBlock
        {
            Text = title,
            Foreground = MutedTextBrush,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(4, topMargin, 4, 4)
        };
    }

    private UIElement CreateRecentRow(RecentEntry entry)
    {
        DockItem dockItem = entry.ToDockItem();

        var img = new Image
        {
            Source = IconExtractor.GetIcon(dockItem),
            Width = 26,
            Height = 26,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        var titleText = new TextBlock
        {
            Text = entry.Title,
            Foreground = PrimaryTextBrush,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var pathText = new TextBlock
        {
            Text = entry.TargetPath,
            Foreground = MutedTextBrush,
            FontSize = 10.5,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(titleText);
        textStack.Children.Add(pathText);

        var rowGrid = new DockPanel();
        DockPanel.SetDock(img, Dock.Left);
        rowGrid.Children.Add(img);
        rowGrid.Children.Add(textStack);

        var row = new Border
        {
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 1, 0, 1),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = entry.TargetPath,
            Child = rowGrid
        };

        row.MouseEnter += (_, _) => row.Background = HoverCardBrush;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) => LaunchItemAndClose(dockItem, forceAdmin: false);

        var menu = new ContextMenu();
        menu.Opened += (_, _) => _suppressDeactivate = true;
        menu.Closed += (_, _) => _suppressDeactivate = false;

        var openMi = new MenuItem { Header = "開く" };
        openMi.Click += (_, _) => LaunchItemAndClose(dockItem, forceAdmin: false);
        menu.Items.Add(openMi);

        var pinMi = new MenuItem { Header = "Dockにピン留め（固定登録）" };
        pinMi.Click += (_, _) =>
        {
            _onPinToDock(dockItem);
            SafeClose();
        };
        menu.Items.Add(pinMi);

        row.ContextMenu = menu;
        return row;
    }

    // =========================================================
    // 共通ヘルパー・D&D・位置決め
    // =========================================================
    private Button CreateMiniHeaderButton(string text, Action onClick)
    {
        bool isLight = _config.Theme == DockTheme.LightGlass;
        var btn = new Button
        {
            Content = text,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(4, 0, 0, 0),
            Cursor = Cursors.Hand,
            Foreground = isLight ? new SolidColorBrush(Color.FromRgb(30, 58, 138)) : Brushes.White,
            Background = isLight
                ? new SolidColorBrush(Color.FromArgb(200, 219, 234, 254))
                : new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
            BorderThickness = new Thickness(1)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void LaunchItemAndClose(DockItem item, bool forceAdmin)
    {
        try
        {
            ItemLauncher.Launch(item, forceAdmin);
            SafeClose();
        }
        catch (Exception ex)
        {
            DebugLogger.Error($"LaunchItemAndClose({item.Title})", ex);
            _suppressDeactivate = true;
            MessageBox.Show(this, $"「{item.Title}」を開けませんでした。\n{ex.Message}", "起動エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            _suppressDeactivate = false;
        }
    }

    public void SafeClose()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            Close();
        }
        catch (Exception ex)
        {
            DebugLogger.Error("DockPopupWindow.SafeClose", ex);
        }
    }

    private void PositionNearAnchor(FrameworkElement anchor)
    {
        Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        double scrLeft = screen.Bounds.Left / sx;
        double scrTop = screen.Bounds.Top / sy;
        double scrRight = screen.Bounds.Right / sx;
        double scrBottom = screen.Bounds.Bottom / sy;

        Point anchorScreen = anchor.PointToScreen(new Point(0, 0));
        double aLeft = anchorScreen.X / sx;
        double aTop = anchorScreen.Y / sy;
        double aW = anchor.ActualWidth;
        double aH = anchor.ActualHeight;

        double pW = ActualWidth;
        double pH = ActualHeight;

        double left = aLeft + (aW - pW) / 2.0;
        double top = aTop + (aH - pH) / 2.0;

        switch (_config.Edge)
        {
            case DockEdge.Top:
                top = aTop + aH + 8;
                break;
            case DockEdge.Bottom:
                top = aTop - pH - 8;
                break;
            case DockEdge.Left:
                left = aLeft + aW + 8;
                break;
            case DockEdge.Right:
                left = aLeft - pW - 8;
                break;
        }

        // 画面外にはみ出さないようクランプ
        Left = Math.Clamp(left, scrLeft + 4, Math.Max(scrLeft + 4, scrRight - pW - 4));
        Top = Math.Clamp(top, scrTop + 4, Math.Max(scrTop + 4, scrBottom - pH - 4));
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (!_isRecentMode && _groupItem is not null && DropClassifier.CanAcceptDrop(e.Data))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (_isRecentMode || _groupItem is null)
        {
            return;
        }

        List<DockItem> droppedItems = DropClassifier.ExtractFromDataObject(e.Data);
        if (droppedItems.Count > 0)
        {
            _groupItem.Children.AddRange(droppedItems);
            _onConfigMutated();
            RefreshGroupBody();

            foreach (DockItem item in droppedItems)
            {
                if (!DropClassifier.IsFallbackHostTitle(item))
                {
                    continue;
                }

                DockItem captured = item;
                _ = Task.Run(async () =>
                {
                    string? fetchedTitle = await FaviconService.FetchPageTitleAsync(captured.TargetPath).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(fetchedTitle))
                    {
                        return;
                    }

                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        if (!DropClassifier.IsFallbackHostTitle(captured))
                        {
                            return;
                        }

                        captured.Title = fetchedTitle;
                        _onConfigMutated();
                        if (!_isClosing)
                        {
                            RefreshGroupBody();
                        }
                    });
                });
            }
        }
        e.Handled = true;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SafeClose();
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_suppressDeactivate && !_isClosing)
        {
            // WmActivateコールバック内での直接CloseによるInvalidOperationExceptionを防止
            _ = Dispatcher.BeginInvoke(SafeClose);
        }
    }
}

