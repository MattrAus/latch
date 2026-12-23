using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Latch.App.Native;
using Latch.App.Services;
using Latch.Core.Regions;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MediaColor = System.Windows.Media.Color;
using MediaFontFamily = System.Windows.Media.FontFamily;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfCursors = System.Windows.Input.Cursors;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace Latch.App.Overlay;

/// <summary>
/// Compact Latch-owned zone picker positioned near a window's maximize caption button.
/// Hit-testable (unlike HighlightOverlayWindow) so the user can click a zone cell.
/// </summary>
public partial class SnapFlyoutWindow : Window
{
    private const double OuterMarginDip = 6.0;

    private static readonly Duration OpenDuration = new(TimeSpan.FromMilliseconds(112));
    private static readonly Duration CellHoverDuration = new(TimeSpan.FromMilliseconds(90));

    private readonly WindowsThemeService _theme;
    private readonly List<FlyoutCellVisual> _cells = [];
    private IntPtr _hwnd;
    private int _hoveredIndex = -1;
    private bool _animateCells = true;

    private MediaColor _cellIdleColor;
    private MediaColor _cellHoverColor;
    private MediaColor _borderIdleColor;
    private MediaColor _borderHoverColor;
    private MediaColor _cellTextIdleColor;
    private MediaColor _cellTextHoverColor;

    public SnapFlyoutWindow(WindowsThemeService theme)
    {
        _theme = theme;
        InitializeComponent();
        ApplySurfaceTheme();

        _theme.Changed += OnThemeChanged;
        Closed += (_, _) => _theme.Changed -= OnThemeChanged;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = NativeMethods.GetWindowStyle(_hwnd, NativeMethods.GWL_EXSTYLE);
            // Hit-testable + no activate — clicks go to cells without stealing focus from the target app.
            NativeMethods.SetWindowStyle(
                _hwnd,
                NativeMethods.GWL_EXSTYLE,
                (ex | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST)
                & ~NativeMethods.WS_EX_TRANSPARENT);
        };
    }

    public IntPtr OverlayHwnd =>
        _hwnd != IntPtr.Zero ? _hwnd : new WindowInteropHelper(this).EnsureHandle();

    public event Action<int>? ZoneChosen;

    public event Action? PointerLeft;

    public void ShowForLayout(
        RegionLayout layout,
        RegionRect workArea,
        int anchorScreenX,
        int anchorScreenY,
        string? layoutName,
        bool animate = true)
    {
        _animateCells = animate;
        ApplySurfaceTheme();
        CaptionText.Text = string.IsNullOrWhiteSpace(layoutName)
            ? "Latch zones"
            : $"Latch · {layoutName}";

        BuildCells(layout, workArea);
        UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(this);
        var widthPx = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var heightPx = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        if (widthPx <= 0 || heightPx <= 0)
        {
            // First show before measure — force a pass.
            Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            Arrange(new Rect(DesiredSize));
            widthPx = (int)Math.Ceiling(DesiredSize.Width * dpi.DpiScaleX);
            heightPx = (int)Math.Ceiling(DesiredSize.Height * dpi.DpiScaleY);
        }

        var marginX = (int)Math.Round(OuterMarginDip * dpi.DpiScaleX);
        var marginY = (int)Math.Round(OuterMarginDip * dpi.DpiScaleY);

        // Prefer below the maximize button; flip above if near the bottom of the work area.
        var flippedAbove = false;
        var left = anchorScreenX - widthPx + 8 + marginX;
        var top = anchorScreenY + 6 - marginY;
        if (top + heightPx > workArea.Y + workArea.Height - 8)
        {
            top = anchorScreenY - heightPx - 6 + marginY;
            flippedAbove = true;
        }

        var minLeft = workArea.X + 8 - marginX;
        var maxLeft = Math.Max(minLeft, workArea.X + workArea.Width - widthPx - 8 + marginX);
        var minTop = workArea.Y + 8 - marginY;
        var maxTop = Math.Max(minTop, workArea.Y + workArea.Height - heightPx - 8 + marginY);

        left = (int)Math.Clamp(left, minLeft, maxLeft);
        top = (int)Math.Clamp(top, minTop, maxTop);

        var wasVisible = IsVisible;
        if (!wasVisible)
        {
            Show();
        }

        var hwnd = OverlayHwnd;
        // Always reassert TOPMOST — HWND_TOP can slip under ShellExperienceHost's snap layouts.
        NativeMethods.SetWindowPos(
            hwnd,
            (IntPtr)NativeMethods.HWND_TOPMOST,
            left,
            top,
            widthPx,
            heightPx,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

        PlayOpenMotion(animate && !wasVisible, flippedAbove);
    }

    public bool ContainsScreenPoint(int x, int y)
    {
        if (!IsVisible || !NativeMethods.GetWindowRect(OverlayHwnd, out var rect))
        {
            return false;
        }

        return CaptionButtonBounds.ContainsPoint(rect, x, y);
    }

    public void HideFlyout()
    {
        _hoveredIndex = -1;
        Chrome.BeginAnimation(OpacityProperty, null);
        ChromeTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        Chrome.Opacity = 1.0;
        ChromeTranslate.Y = 0.0;

        ZoneCanvas.Children.Clear();
        _cells.Clear();
        if (IsVisible)
        {
            Hide();
        }
    }

    private void PlayOpenMotion(bool animate, bool flippedAbove)
    {
        Chrome.BeginAnimation(OpacityProperty, null);
        ChromeTranslate.BeginAnimation(TranslateTransform.YProperty, null);

        if (!animate)
        {
            Chrome.Opacity = 1.0;
            ChromeTranslate.Y = 0.0;
            return;
        }

        var slideFromY = flippedAbove ? 4.5 : -4.5;
        Chrome.Opacity = 0.0;
        ChromeTranslate.Y = slideFromY;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Chrome.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0.0, 1.0, OpenDuration) { EasingFunction = ease });
        ChromeTranslate.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(slideFromY, 0.0, OpenDuration) { EasingFunction = ease });
    }

    private void BuildCells(RegionLayout layout, RegionRect workArea)
    {
        ZoneCanvas.Children.Clear();
        _cells.Clear();
        _hoveredIndex = -1;

        var leaves = RegionGeometry.Flatten(
            layout,
            new RegionRect(0, 0, workArea.Width, workArea.Height));
        if (leaves.Count == 0)
        {
            return;
        }

        const double canvasW = 228;
        const double canvasH = 124;
        ZoneCanvas.Width = canvasW;
        ZoneCanvas.Height = canvasH;
        ZoneCountText.Text = leaves.Count == 1 ? "1 zone" : $"{leaves.Count} zones";

        var scale = Math.Min(canvasW / Math.Max(1, workArea.Width), canvasH / Math.Max(1, workArea.Height));
        var contentW = workArea.Width * scale;
        var contentH = workArea.Height * scale;
        var offsetX = (canvasW - contentW) / 2;
        var offsetY = (canvasH - contentH) / 2;
        var labelFont = new MediaFontFamily("Segoe UI Variable Display, Segoe UI");

        for (var i = 0; i < leaves.Count; i++)
        {
            var leaf = leaves[i];
            var index = i;
            var fillBrush = new SolidColorBrush(_cellIdleColor);
            var borderBrush = new SolidColorBrush(_borderIdleColor);
            var textBrush = new SolidColorBrush(_cellTextIdleColor);
            var scaleTransform = new ScaleTransform(1.0, 1.0);

            var labelBlock = new TextBlock
            {
                Text = (index + 1).ToString(),
                FontFamily = labelFont,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = textBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Typography.SetNumeralAlignment(labelBlock, FontNumeralAlignment.Tabular);

            var cell = new Border
            {
                Width = Math.Max(8, (leaf.Width * scale) - 3),
                Height = Math.Max(8, (leaf.Height * scale) - 3),
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1.25),
                BorderBrush = borderBrush,
                Background = fillBrush,
                RenderTransformOrigin = new WpfPoint(0.5, 0.5),
                RenderTransform = scaleTransform,
                Cursor = WpfCursors.Hand,
                Tag = index,
                Child = labelBlock,
            };

            cell.MouseEnter += (_, _) => SetHover(index);
            cell.MouseLeave += (_, _) =>
            {
                if (_hoveredIndex == index)
                {
                    SetHover(-1);
                }
            };
            cell.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                ZoneChosen?.Invoke(index);
            };

            Canvas.SetLeft(cell, offsetX + (leaf.X * scale) + 1.5);
            Canvas.SetTop(cell, offsetY + (leaf.Y * scale) + 1.5);
            ZoneCanvas.Children.Add(cell);
            _cells.Add(new FlyoutCellVisual(index, fillBrush, borderBrush, textBrush, scaleTransform));
        }
    }

    private void OnThemeChanged()
    {
        ApplySurfaceTheme();
        if (IsVisible && _cells.Count > 0)
        {
            SetHover(_hoveredIndex);
        }
    }

    private void ApplySurfaceTheme()
    {
        if (_theme.IsDarkTheme)
        {
            ChromeBackgroundBrush.Color = MediaColor.FromArgb(238, 15, 19, 28);
            ChromeBorderBrush.Color = WindowsThemeService.WithAlpha(_theme.AccentLightColor, 76);
            ChromeShadow.Opacity = 0.50;
            CaptionText.Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 250, 252));
            ZoneCountBackgroundBrush.Color = WindowsThemeService.WithAlpha(_theme.AccentColor, 36);
            ZoneCountBorderBrush.Color = WindowsThemeService.WithAlpha(_theme.AccentLightColor, 80);
            ZoneCountText.Foreground = new SolidColorBrush(_theme.AccentLightColor);

            _cellIdleColor = MediaColor.FromArgb(30, 255, 255, 255);
            _cellHoverColor = WindowsThemeService.WithAlpha(_theme.AccentDarkColor, 185);
            _borderIdleColor = MediaColor.FromArgb(72, 203, 213, 225);
            _borderHoverColor = _theme.AccentLightColor;
            _cellTextIdleColor = MediaColor.FromArgb(225, 241, 245, 249);
            _cellTextHoverColor = Colors.White;
        }
        else
        {
            ChromeBackgroundBrush.Color = MediaColor.FromArgb(248, 250, 251, 253);
            ChromeBorderBrush.Color = WindowsThemeService.WithAlpha(_theme.AccentColor, 68);
            ChromeShadow.Opacity = 0.22;
            CaptionText.Foreground = new SolidColorBrush(MediaColor.FromRgb(15, 23, 42));
            ZoneCountBackgroundBrush.Color = WindowsThemeService.WithAlpha(_theme.AccentColor, 28);
            ZoneCountBorderBrush.Color = WindowsThemeService.WithAlpha(_theme.AccentColor, 72);
            ZoneCountText.Foreground = new SolidColorBrush(_theme.AccentButtonColor);

            _cellIdleColor = MediaColor.FromArgb(16, 15, 23, 42);
            _cellHoverColor = WindowsThemeService.WithAlpha(_theme.AccentColor, 56);
            _borderIdleColor = MediaColor.FromArgb(84, 100, 116, 139);
            _borderHoverColor = _theme.AccentButtonColor;
            _cellTextIdleColor = MediaColor.FromArgb(220, 30, 41, 59);
            _cellTextHoverColor = MediaColor.FromRgb(15, 23, 42);
        }
    }

    private void SetHover(int index)
    {
        _hoveredIndex = index;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        foreach (var cell in _cells)
        {
            var hot = cell.Index == index;
            var targetFill = hot ? _cellHoverColor : _cellIdleColor;
            var targetStroke = hot ? _borderHoverColor : _borderIdleColor;
            var targetText = hot ? _cellTextHoverColor : _cellTextIdleColor;
            var targetScale = hot ? 1.025 : 1.0;

            if (!_animateCells)
            {
                cell.Fill.BeginAnimation(SolidColorBrush.ColorProperty, null);
                cell.Stroke.BeginAnimation(SolidColorBrush.ColorProperty, null);
                cell.TextBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
                cell.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                cell.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                cell.Fill.Color = targetFill;
                cell.Stroke.Color = targetStroke;
                cell.TextBrush.Color = targetText;
                cell.Scale.ScaleX = targetScale;
                cell.Scale.ScaleY = targetScale;
                continue;
            }

            cell.Fill.BeginAnimation(
                SolidColorBrush.ColorProperty,
                new ColorAnimation(targetFill, CellHoverDuration) { EasingFunction = ease });
            cell.Stroke.BeginAnimation(
                SolidColorBrush.ColorProperty,
                new ColorAnimation(targetStroke, CellHoverDuration) { EasingFunction = ease });
            cell.TextBrush.BeginAnimation(
                SolidColorBrush.ColorProperty,
                new ColorAnimation(targetText, CellHoverDuration) { EasingFunction = ease });
            cell.Scale.BeginAnimation(
                ScaleTransform.ScaleXProperty,
                new DoubleAnimation(targetScale, CellHoverDuration) { EasingFunction = ease });
            cell.Scale.BeginAnimation(
                ScaleTransform.ScaleYProperty,
                new DoubleAnimation(targetScale, CellHoverDuration) { EasingFunction = ease });
        }
    }

    private void OnChromeMouseLeave(object sender, MouseEventArgs e)
    {
        // Pointer may still be over the maximize button — service decides whether to dismiss.
        PointerLeft?.Invoke();
    }

    private sealed record FlyoutCellVisual(
        int Index,
        SolidColorBrush Fill,
        SolidColorBrush Stroke,
        SolidColorBrush TextBrush,
        ScaleTransform Scale);
}
