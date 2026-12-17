using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MacDockLauncher.Models;
using MacDockLauncher.Services;
using Forms = System.Windows.Forms;

namespace MacDockLauncher.Views;

/// <summary>
/// グループアイコンやファイル履歴アイコンにカーソルを置いたままにすると、
/// ヌルッと伸びてそのまま1クリック起動できるホバー展開ウィンドウやで（多列折り返し対応）。
/// </summary>
public partial class HoverStackWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const double RowHeightDip = 42.0;

    private readonly DockConfig _config;
    private readonly Action<DockItem> _onLaunchItem;
    private bool _isClosing;
    private bool _isAnimatedOut;

    public string AnchorKey { get; }

    public event Action? PointerEntered;
    public event Action? PointerExited;

    public HoverStackWindow(
        DockConfig config,
        string anchorKey,
        string headerTitle,
        Action<DockItem> onLaunchItem)
    {
        InitializeComponent();
        _config = config;
        AnchorKey = anchorKey;
        _onLaunchItem = onLaunchItem;
        HeaderText.Text = headerTitle;

        SourceInitialized += OnSourceInitialized;
        Closing += (_, _) => _isClosing = true;
        ApplyTheme();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    public void ShowGroupItems(DockItem groupItem, FrameworkElement anchor)
    {
        List<StackDisplayEntry> entries = (groupItem.Children ?? new List<DockItem>())
            .Select(c => new StackDisplayEntry(c, c.Title, string.Empty))
            .ToList();

        PopulateAndShow(entries, anchor, emptyMessage: "グループは空です");
    }

    public void ShowRecentItems(FrameworkElement anchor)
    {
        // まず読み込み中プレースホルダで即時展開し、バックグラウンドで履歴を流し込む
        PopulateAndShow(new List<StackDisplayEntry>(), anchor, emptyMessage: "履歴を読み込み中...");

        int maxPerCat = Math.Clamp(_config.RecentMaxCount, 4, 30);
        _ = Task.Run(() => RecentItemsService.GetRecentSnapshot(maxPerCat))
            .ContinueWith(t =>
            {
                if (_isClosing || t.IsFaulted || t.Result is null)
                {
                    return;
                }

                RecentSnapshot snap = t.Result;
                var merged = new List<RecentEntry>();
                merged.AddRange(snap.Files);
                merged.AddRange(snap.Servers);
                merged.AddRange(snap.Urls);
                merged.AddRange(snap.Apps);

                List<StackDisplayEntry> entries = merged
                    .OrderByDescending(r => r.LastAccessed)
                    .Take(36)
                    .Select(r => new StackDisplayEntry(
                        r.ToDockItem(),
                        r.Title,
                        r.Category switch
                        {
                            RecentCategory.File => "ファイル",
                            RecentCategory.Server => "サーバー",
                            RecentCategory.Url => "URL",
                            RecentCategory.App => "アプリ",
                            _ => string.Empty
                        }))
                    .ToList();

                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_isClosing)
                    {
                        return;
                    }

                    BuildColumns(entries, anchor, emptyMessage: "最近使った項目はありません", animateRows: true);
                    UpdateLayout();
                    PositionNearAnchor(anchor);
                });
            });
    }

    public void CloseSmoothly()
    {
        if (_isClosing || _isAnimatedOut)
        {
            return;
        }

        _isAnimatedOut = true;
        var fadeOut = new DoubleAnimation(RootGrid.Opacity, 0.0, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) => SafeCloseImmediate();
        RootGrid.BeginAnimation(OpacityProperty, fadeOut);
    }

    public void SafeCloseImmediate()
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
            DebugLogger.Error("HoverStackWindow.SafeCloseImmediate", ex);
        }
    }

    private void PopulateAndShow(List<StackDisplayEntry> entries, FrameworkElement anchor, string emptyMessage)
    {
        BuildColumns(entries, anchor, emptyMessage, animateRows: true);
        Show();
        UpdateLayout();
        PositionNearAnchor(anchor);
        PlayOpenAnimation();
    }

    private void BuildColumns(List<StackDisplayEntry> entries, FrameworkElement anchor, string emptyMessage, bool animateRows)
    {
        ColumnsHost.Children.Clear();

        if (entries.Count == 0)
        {
            ColumnsHost.Children.Add(new TextBlock
            {
                Text = emptyMessage,
                Foreground = MutedTextBrush,
                FontSize = 12,
                Margin = new Thickness(8, 6, 8, 6)
            });
            return;
        }

        double availableHeight = CalculateAvailableHeightDip(anchor);
        HoverStackLayout layout = HoverStackLayoutCalculator.Calculate(
            entries.Count,
            availableHeight,
            RowHeightDip,
            maxColumns: 5);

        bool slideFromTop = _config.Edge != DockEdge.Bottom;
        int globalIndex = 0;

        for (int col = 0; col < layout.ColumnCount; col++)
        {
            var colPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = col > 0 ? new Thickness(8, 0, 0, 0) : new Thickness(0)
            };

            for (int r = 0; r < layout.RowsPerColumn && globalIndex < entries.Count; r++)
            {
                StackDisplayEntry entry = entries[globalIndex];
                UIElement rowEl = CreateItemRow(entry, globalIndex, slideFromTop, animateRows);
                colPanel.Children.Add(rowEl);
                globalIndex++;
            }

            ColumnsHost.Children.Add(colPanel);
        }
    }

    private UIElement CreateItemRow(StackDisplayEntry entry, int index, bool slideFromTop, bool animate)
    {
        var img = new Image
        {
            Source = IconExtractor.GetIcon(entry.Item),
            Width = 28,
            Height = 28,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        if (entry.Item.Type == DockItemType.Url && string.IsNullOrWhiteSpace(entry.Item.CustomIconPath))
        {
            _ = Task.Run(async () =>
            {
                ImageSource? fav = await IconExtractor.FetchUrlFaviconAsync(entry.Item).ConfigureAwait(false);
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

        var textStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center
        };
        textStack.Children.Add(new TextBlock
        {
            Text = entry.Title,
            Foreground = PrimaryTextBrush,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 175
        });

        if (!string.IsNullOrWhiteSpace(entry.SubLabel))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = entry.SubLabel,
                Foreground = MutedTextBrush,
                FontSize = 10,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 175
            });
        }

        var rowPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        rowPanel.Children.Add(img);
        rowPanel.Children.Add(textStack);

        var rowTx = new TranslateTransform(0, 0);
        var card = new Border
        {
            Width = 224,
            Height = RowHeightDip - 4,
            Padding = new Thickness(7, 4, 8, 4),
            Margin = new Thickness(0, 2, 0, 2),
            CornerRadius = new CornerRadius(9),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = $"{entry.Title}\n{entry.Item.TargetPath}",
            Child = rowPanel,
            RenderTransform = rowTx
        };

        card.MouseEnter += (_, _) => card.Background = HoverRowBrush;
        card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
        card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SafeCloseImmediate();
            _onLaunchItem(entry.Item);
        };

        if (animate)
        {
            int delayMs = Math.Min(140, index * 12);
            double startY = slideFromTop ? -10.0 : 10.0;
            rowTx.Y = startY;
            card.Opacity = 0.0;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var slideAnim = new DoubleAnimation(startY, 0.0, TimeSpan.FromMilliseconds(180))
            {
                BeginTime = TimeSpan.FromMilliseconds(delayMs),
                EasingFunction = ease
            };
            var fadeAnim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160))
            {
                BeginTime = TimeSpan.FromMilliseconds(delayMs),
                EasingFunction = ease
            };
            rowTx.BeginAnimation(TranslateTransform.YProperty, slideAnim);
            card.BeginAnimation(OpacityProperty, fadeAnim);
        }

        return card;
    }

    private void PlayOpenAnimation()
    {
        double startX = _config.Edge switch
        {
            DockEdge.Left => -18.0,
            DockEdge.Right => 18.0,
            _ => 0.0
        };
        double startY = _config.Edge switch
        {
            DockEdge.Top => -18.0,
            DockEdge.Bottom => 18.0,
            _ => 0.0
        };

        RootGrid.RenderTransformOrigin = _config.Edge switch
        {
            DockEdge.Top => new Point(0.5, 0.0),
            DockEdge.Bottom => new Point(0.5, 1.0),
            DockEdge.Left => new Point(0.0, 0.5),
            DockEdge.Right => new Point(1.0, 0.5),
            _ => new Point(0.5, 0.0)
        };

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(210);

        StackSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(startX, 0.0, dur) { EasingFunction = ease });
        StackSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 0.0, dur) { EasingFunction = ease });
        StackScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
        StackScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
        RootGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    private double CalculateAvailableHeightDip(FrameworkElement anchor)
    {
        Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double sy = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        double scrTop = screen.WorkingArea.Top / sy;
        double scrBottom = screen.WorkingArea.Bottom / sy;
        double scrHeight = Math.Max(260.0, scrBottom - scrTop);

        try
        {
            Point anchorScreen = anchor.PointToScreen(new Point(0, 0));
            double aTop = anchorScreen.Y / sy;
            double aH = anchor.ActualHeight;

            double rawAvail = _config.Edge switch
            {
                DockEdge.Top => (scrBottom - (aTop + aH)) - 90.0,
                DockEdge.Bottom => (aTop - scrTop) - 90.0,
                _ => scrHeight - 120.0
            };

            return Math.Clamp(rawAvail, 180.0, scrHeight - 100.0);
        }
        catch
        {
            return Math.Max(240.0, scrHeight * 0.72);
        }
    }

    private void PositionNearAnchor(FrameworkElement anchor)
    {
        Forms.Screen screen = ScreenEdgeMonitor.GetTargetScreen(_config.MonitorIndex);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        double scrLeft = screen.WorkingArea.Left / sx;
        double scrTop = screen.WorkingArea.Top / sy;
        double scrRight = screen.WorkingArea.Right / sx;
        double scrBottom = screen.WorkingArea.Bottom / sy;

        Point anchorScreen = anchor.PointToScreen(new Point(0, 0));
        double aLeft = anchorScreen.X / sx;
        double aTop = anchorScreen.Y / sy;
        double aW = anchor.ActualWidth;
        double aH = anchor.ActualHeight;

        double w = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double h = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        double left = aLeft + (aW - w) / 2.0;
        double top = aTop + (aH - h) / 2.0;

        switch (_config.Edge)
        {
            case DockEdge.Top:
                top = aTop + aH + 2;
                break;
            case DockEdge.Bottom:
                top = aTop - h - 2;
                break;
            case DockEdge.Left:
                left = aLeft + aW + 2;
                break;
            case DockEdge.Right:
                left = aLeft - w - 2;
                break;
        }

        Left = Math.Clamp(left, scrLeft + 4, Math.Max(scrLeft + 4, scrRight - w - 4));
        Top = Math.Clamp(top, scrTop + 4, Math.Max(scrTop + 4, scrBottom - h - 4));
    }

    private void ApplyTheme()
    {
        if (_config.Theme == DockTheme.LightGlass)
        {
            StackBorder.Background = new SolidColorBrush(Color.FromArgb(242, 248, 250, 252));
            StackBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(145, 148, 163, 184));
            HeaderText.Foreground = new SolidColorBrush(Color.FromRgb(30, 58, 138));
        }
        else
        {
            StackBorder.Background = new SolidColorBrush(Color.FromArgb(238, 22, 32, 50));
            StackBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(100, 255, 255, 255));
            HeaderText.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
        }
    }

    private Brush PrimaryTextBrush => _config.Theme == DockTheme.LightGlass
        ? new SolidColorBrush(Color.FromRgb(30, 41, 59))
        : Brushes.White;

    private Brush MutedTextBrush => _config.Theme == DockTheme.LightGlass
        ? new SolidColorBrush(Color.FromRgb(100, 116, 139))
        : new SolidColorBrush(Color.FromRgb(148, 163, 184));

    private Brush HoverRowBrush => _config.Theme == DockTheme.LightGlass
        ? new SolidColorBrush(Color.FromArgb(190, 219, 234, 254))
        : new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));

    private void Window_MouseEnter(object sender, MouseEventArgs e) => PointerEntered?.Invoke();

    private void Window_MouseLeave(object sender, MouseEventArgs e) => PointerExited?.Invoke();

    private sealed record StackDisplayEntry(DockItem Item, string Title, string SubLabel);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
