using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace MacDockLauncher.Views;

/// <summary>
/// クラシック Mac OS X の Dock アイコンを外へ捨てたときの「ポフッ！」という煙アニメーションやで！
/// </summary>
public partial class PoofEffectWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    public PoofEffectWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => MakeClickThrough(this);
    }

    public static void PlayAtScreenPoint(double physicalX, double physicalY)
    {
        var win = new PoofEffectWindow();
        win.Show();

        DpiScale dpi = VisualTreeHelper.GetDpi(win);
        double sx = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        win.Left = (physicalX / sx) - (win.Width / 2.0);
        win.Top = (physicalY / sy) - (win.Height / 2.0);
        win.StartPoofAnimation();
    }

    private void StartPoofAnimation()
    {
        PoofCanvas.Children.Clear();
        const double cx = 68.0;
        const double cy = 68.0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(360);

        // 中央パフ + 周囲7つのもくもく雲パフ
        int puffCount = 8;
        for (int i = 0; i < puffCount; i++)
        {
            bool isCenter = i == 0;
            double angle = isCenter ? 0.0 : (i - 1) * (Math.PI * 2.0 / (puffCount - 1)) + 0.25;
            double radius = isCenter ? 0.0 : 28.0 + ((i % 2) * 8.0);
            double size = isCenter ? 46.0 : 30.0 + ((i % 3) * 6.0);

            var brush = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.45, 0.45),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(240, 255, 255, 255), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(190, 226, 232, 240), 0.65));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 203, 213, 225), 1.0));

            var scaleTx = new ScaleTransform(0.3, 0.3);
            var moveTx = new TranslateTransform(0, 0);
            var txGroup = new TransformGroup();
            txGroup.Children.Add(scaleTx);
            txGroup.Children.Add(moveTx);

            var puff = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = brush,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = txGroup
            };

            Canvas.SetLeft(puff, cx - size / 2.0);
            Canvas.SetTop(puff, cy - size / 2.0);
            PoofCanvas.Children.Add(puff);

            double targetX = Math.Cos(angle) * radius;
            double targetY = Math.Sin(angle) * radius;

            scaleTx.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.3, isCenter ? 1.45 : 1.25, duration) { EasingFunction = ease });
            scaleTx.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.3, isCenter ? 1.45 : 1.25, duration) { EasingFunction = ease });
            moveTx.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0.0, targetX, duration) { EasingFunction = ease });
            moveTx.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, targetY, duration) { EasingFunction = ease });

            var fade = new DoubleAnimation(0.95, 0.0, duration)
            {
                BeginTime = TimeSpan.FromMilliseconds(isCenter ? 30 : 50),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            if (i == puffCount - 1)
            {
                fade.Completed += (_, _) =>
                {
                    try { Close(); } catch { }
                };
            }
            puff.BeginAnimation(OpacityProperty, fade);
        }
    }

    internal static void MakeClickThrough(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}

/// <summary>
/// Dockアイコンを十分離れた位置までドラッグしたときにカーソル横へ出す「💨 離すとDockから削除」ガイドバッジやで。
/// </summary>
public sealed class DragRemoveBadgeWindow : Window
{
    public DragRemoveBadgeWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

        Content = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 5, 10, 5),
            Background = new SolidColorBrush(Color.FromArgb(228, 220, 38, 38)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = "💨 離すとDockから削除",
                Foreground = Brushes.White,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            }
        };

        SourceInitialized += (_, _) => PoofEffectWindow.MakeClickThrough(this);
    }

    public void MoveNearPhysicalCursor(double physicalX, double physicalY)
    {
        if (!IsVisible)
        {
            Show();
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        Left = (physicalX / sx) + 18.0;
        Top = (physicalY / sy) + 18.0;
    }
}
