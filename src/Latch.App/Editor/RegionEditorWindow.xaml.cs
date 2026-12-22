using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.App.Services;
using Latch.Core.Aspect;
using Latch.Core.Layout;
using Latch.Core.Presets;
using Latch.Core.Regions;
using MediaColor = System.Windows.Media.Color;
using WpfApplication = System.Windows.Application;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using WpfTextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;
using WpfCursors = System.Windows.Input.Cursors;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace Latch.App.Editor;

public partial class RegionEditorWindow : Window
{
    private const double DividerHitThicknessDip = 16.0;
    private const double TopToolbarSafeBottomDip = 136.0;

    private static readonly MediaColor FallbackAccent = MediaColor.FromRgb(0, 120, 212);
    private static readonly MediaColor FallbackAccentBright = MediaColor.FromRgb(76, 194, 255);
    private static readonly MediaColor FallbackAccentDark = MediaColor.FromRgb(0, 84, 148);
    private static readonly MediaColor FallbackAccentForeground = Colors.White;

    private readonly MonitorInfoDto _monitor;
    private readonly LayoutSession _session;
    private readonly WindowsThemeService? _theme;
    private readonly DispatcherTimer _dragWatchdogTimer;
    private readonly RegionLayout _initialLayout;
    private readonly string _initialPresetNameText;
    private readonly bool _startedFromBuiltin;
    private readonly List<LeafCardVisual> _leafVisuals = [];
    private readonly List<DividerHandleVisual> _dividerVisuals = [];

    private RegionLayout _layout;
    private RegionLayout? _dragStartLayout;
    private IReadOnlyList<int>? _selectedLeafPath;
    private IReadOnlyList<int>? _dragDividerPath;
    private DividerHit? _dragDivider;
    private SplitSnapResult? _snapResult;
    private WpfPoint _lastDragPosDip;
    private double _dragGrabOffsetPx;
    private bool _dragging;
    private bool _messageHooksRegistered;
    private bool _isClosing;
    private double _dpiX = 1;
    private double _dpiY = 1;

    public RegionEditorWindow(
        MonitorInfoDto monitor,
        LayoutSession session,
        WindowsThemeService? theme = null,
        RegionLayout? initialLayout = null)
    {
        _monitor = monitor;
        _session = session;
        _theme = theme;
        var resolvedStart = initialLayout
                            ?? session.GetActive(monitor.Key, monitor.WorkArea)
                            ?? BuiltinPresets.TwoWayHorizontal();
        _initialLayout = CloneLayout(resolvedStart);
        _layout = CloneLayout(resolvedStart);
        _startedFromBuiltin = _layout.Name is not null && ConfigService.IsBuiltinName(_layout.Name);
        InitializeComponent();

        _dragWatchdogTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _dragWatchdogTimer.Tick += (_, _) =>
        {
            if (!_dragging)
            {
                _dragWatchdogTimer.Stop();
                return;
            }

            if (Mouse.LeftButton != MouseButtonState.Pressed
                || (!NativeMethods.IsKeyDown(NativeMethods.VK_LBUTTON)
                    && !NativeMethods.IsKeyDown(NativeMethods.VK_RBUTTON)))
            {
                EndDrag();
            }
        };

        if (_theme is not null)
        {
            _theme.Changed += OnSystemThemeChanged;
        }

        _initialPresetNameText = _startedFromBuiltin
            ? $"{_layout.Name} (Custom)"
            : (string.IsNullOrWhiteSpace(_layout.Name) ? "My Layout" : _layout.Name);
        PresetNameBox.Text = _initialPresetNameText;

        SourceInitialized += OnEditorSourceInitialized;
        Loaded += OnEditorLoaded;
        ContentRendered += OnEditorContentRendered;
        PreviewKeyDown += OnWindowKeyDown;
        PreviewKeyUp += OnWindowKeyUp;
    }

    public RegionLayout ResultLayout => _layout;

    public bool Applied { get; private set; }

    public void BringEditorToFront(bool focusCanvas)
    {
        if (_isClosing)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var ex = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE);
            var cleanEx = ex & ~(NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT);
            if (cleanEx != ex)
            {
                NativeMethods.SetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE, cleanEx);
            }

            NativeMethods.BringWindowToTop(hwnd);
            NativeMethods.SetForegroundWindow(hwnd);
        }

        Activate();
        Focus();

        if (focusCanvas && !PresetNameBox.IsKeyboardFocusWithin)
        {
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetFocus(hwnd);
            }

            Keyboard.Focus(EditorCanvas);
        }
    }

    private void OnEditorSourceInitialized(object? sender, EventArgs e)
    {
        PositionOverMonitor();
        RegisterThreadKeyHooks();
        BringEditorToFront(focusCanvas: true);
    }

    private void OnEditorLoaded(object sender, RoutedEventArgs e)
    {
        PositionOverMonitor();
        var dpi = VisualTreeHelper.GetDpi(this);
        _dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        _dpiY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        _selectedLeafPath = RegionGeometry.CollectLeaves(_layout, _monitor.Bounds).FirstOrDefault()?.Path;

        RebuildScene();

        BringEditorToFront(focusCanvas: true);
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            () => BringEditorToFront(focusCanvas: !PresetNameBox.IsKeyboardFocusWithin));
    }

    private void OnEditorContentRendered(object? sender, EventArgs e)
    {
        BringEditorToFront(focusCanvas: !PresetNameBox.IsKeyboardFocusWithin);
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            () => BringEditorToFront(focusCanvas: !PresetNameBox.IsKeyboardFocusWithin));
    }

    private void RegisterThreadKeyHooks()
    {
        if (_messageHooksRegistered)
        {
            return;
        }

        ComponentDispatcher.ThreadPreprocessMessage += OnThreadPreprocessMessage;
        ComponentDispatcher.ThreadFilterMessage += OnThreadFilterMessage;
        _messageHooksRegistered = true;
    }

    private void UnregisterThreadKeyHooks()
    {
        if (!_messageHooksRegistered)
        {
            return;
        }

        ComponentDispatcher.ThreadPreprocessMessage -= OnThreadPreprocessMessage;
        ComponentDispatcher.ThreadFilterMessage -= OnThreadFilterMessage;
        _messageHooksRegistered = false;
    }

    private void OnThreadPreprocessMessage(ref MSG msg, ref bool handled)
    {
        if (handled || _isClosing || !IsVisible)
        {
            return;
        }

        if (msg.message is not (NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN))
        {
            return;
        }

        var vk = (int)(msg.wParam.ToInt64() & 0xFFFF);
        if (TryHandleEditorAcceleratorVirtualKey(vk))
        {
            handled = true;
        }
    }

    private void OnThreadFilterMessage(ref MSG msg, ref bool handled)
    {
        if (handled || _isClosing || !IsVisible)
        {
            return;
        }

        if (msg.message is not (NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN))
        {
            return;
        }

        var vk = (int)(msg.wParam.ToInt64() & 0xFFFF);
        if (TryHandleEditorAcceleratorVirtualKey(vk))
        {
            handled = true;
        }
    }

    private bool TryHandleEditorAcceleratorVirtualKey(int vk)
    {
        if (vk == NativeMethods.VK_ESCAPE)
        {
            if (_dragging)
            {
                CancelActiveDrag();
            }
            else
            {
                CancelAndClose();
            }

            return true;
        }

        if (vk == NativeMethods.VK_RETURN)
        {
            // If keyboard focus is explicitly on a button other than Save (e.g. Cancel, Reset, Split, Remove),
            // let that focused button handle Enter natively.
            if (Keyboard.FocusedElement is WpfButton focusedButton
                && !ReferenceEquals(focusedButton, SaveButton))
            {
                return false;
            }

            SaveAndClose();
            return true;
        }

        return false;
    }

    private void OnWindowKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (_isClosing)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            if (_dragging)
            {
                CancelActiveDrag();
            }
            else
            {
                CancelAndClose();
            }

            e.Handled = true;
            return;
        }

        if (key == Key.Enter)
        {
            if (Keyboard.FocusedElement is WpfButton focusedButton
                && !ReferenceEquals(focusedButton, SaveButton))
            {
                return;
            }

            SaveAndClose();
            e.Handled = true;
            return;
        }

        if (PresetNameBox.IsKeyboardFocusWithin)
        {
            return;
        }

        switch (key)
        {
            case Key.H:
                if (!_dragging)
                {
                    SplitSelected(SplitOrientation.Horizontal);
                    e.Handled = true;
                }

                break;
            case Key.V:
                if (!_dragging)
                {
                    SplitSelected(SplitOrientation.Vertical);
                    e.Handled = true;
                }

                break;
            case Key.Delete:
            case Key.Back:
                if (!_dragging)
                {
                    MergeSelected();
                    e.Handled = true;
                }

                break;
            case Key.LeftShift:
            case Key.RightShift:
                if (_dragging && !e.IsRepeat)
                {
                    ApplyDragAtPosition(_lastDragPosDip);
                }

                break;
        }
    }

    private void OnWindowKeyUp(object sender, WpfKeyEventArgs e)
    {
        if (_dragging && e.Key is Key.LeftShift or Key.RightShift)
        {
            ApplyDragAtPosition(_lastDragPosDip);
        }
    }

    private void PositionOverMonitor()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        Left = _monitor.Bounds.X / scaleX;
        Top = _monitor.Bounds.Y / scaleY;
        Width = _monitor.Bounds.Width / scaleX;
        Height = _monitor.Bounds.Height / scaleY;

        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.SetWindowPos(
            hwnd,
            (IntPtr)NativeMethods.HWND_TOPMOST,
            (int)_monitor.Bounds.X,
            (int)_monitor.Bounds.Y,
            (int)_monitor.Bounds.Width,
            (int)_monitor.Bounds.Height,
            NativeMethods.SWP_SHOWWINDOW);
    }

    /// <summary>
    /// Rebuilds canvas elements when zone topology (number/paths of leaves or dividers) changes.
    /// Never called during an active separator drag so pointer state and mouse capture stay intact.
    /// </summary>
    private void RebuildScene()
    {
        EditorCanvas.Children.Clear();
        _leafVisuals.Clear();
        _dividerVisuals.Clear();

        var bounds = _monitor.Bounds;
        var dipW = bounds.Width / _dpiX;
        var dipH = bounds.Height / _dpiY;
        EditorCanvas.Width = dipW;
        EditorCanvas.Height = dipH;
        HudCanvas.Width = dipW;
        HudCanvas.Height = dipH;

        var monoFont = ResolveMonoFont();
        var leaves = RegionGeometry.CollectLeaves(_layout, bounds);
        var dividers = RegionGeometry.CollectDividers(_layout, bounds);

        for (var i = 0; i < leaves.Count; i++)
        {
            var leafVisual = CreateLeafVisual(leaves[i], i, leaves.Count > 1, monoFont);
            _leafVisuals.Add(leafVisual);
            EditorCanvas.Children.Add(leafVisual.CardBorder);
        }

        foreach (var divider in dividers)
        {
            var dividerVisual = CreateDividerVisual(divider);
            _dividerVisuals.Add(dividerVisual);
            Canvas.SetZIndex(dividerVisual.HitBorder, 10);
            EditorCanvas.Children.Add(dividerVisual.HitBorder);
        }

        UpdateSceneVisuals(leaves, dividers);
    }

    /// <summary>
    /// Updates bounds, telemetry text, aspect badges, and HUD in-place at full frame rate without clearing Canvas children.
    /// </summary>
    private void UpdateSceneVisuals(
        IReadOnlyList<LeafHit>? precomputedLeaves = null,
        IReadOnlyList<DividerHit>? precomputedDividers = null)
    {
        var bounds = _monitor.Bounds;
        var leaves = precomputedLeaves ?? RegionGeometry.CollectLeaves(_layout, bounds);
        var dividers = precomputedDividers ?? RegionGeometry.CollectDividers(_layout, bounds);

        if (leaves.Count != _leafVisuals.Count || dividers.Count != _dividerVisuals.Count)
        {
            RebuildScene();
            return;
        }

        var accent = _theme?.AccentButtonColor ?? ResolveBrushColor("AccentBrush", FallbackAccent);
        var accentBright = _theme?.AccentLightColor ?? ResolveBrushColor("AccentBrightBrush", FallbackAccentBright);
        var accentDark = _theme?.AccentDarkColor ?? ResolveBrushColor("AccentSoftBrush", FallbackAccentDark);
        var accentFg = _theme?.AccentForegroundColor ?? ResolveBrushColor("AccentForegroundBrush", FallbackAccentForeground);
        var shiftDown = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

        for (var i = 0; i < leaves.Count; i++)
        {
            var leaf = leaves[i];
            var visual = _leafVisuals[i];
            visual.Leaf = leaf;

            var selected = _selectedLeafPath is not null && PathsEqual(_selectedLeafPath, leaf.Path);
            var isAffectedByDrag = _dragging
                                   && _dragDividerPath is not null
                                   && IsUnderPath(leaf.Path, _dragDividerPath);

            var boxW = Math.Max(0, (leaf.Bounds.Width / _dpiX) - 8);
            var boxH = Math.Max(0, (leaf.Bounds.Height / _dpiY) - 8);
            var boxX = ((leaf.Bounds.X - bounds.X) / _dpiX) + 4;
            var boxY = ((leaf.Bounds.Y - bounds.Y) / _dpiY) + 4;

            visual.CardBorder.Width = boxW;
            visual.CardBorder.Height = boxH;
            Canvas.SetLeft(visual.CardBorder, boxX);
            Canvas.SetTop(visual.CardBorder, boxY);

            if (_dragging)
            {
                visual.CardBorder.Cursor = WpfCursors.Arrow;
                visual.CardBorder.BorderThickness = new Thickness(isAffectedByDrag ? 2.0 : 1.25);
                visual.CardBorder.BorderBrush = new SolidColorBrush(isAffectedByDrag
                    ? WindowsThemeService.WithAlpha(accentBright, 230)
                    : MediaColor.FromArgb(115, 71, 85, 105));
                visual.CardBorder.Background = new SolidColorBrush(isAffectedByDrag
                    ? WindowsThemeService.WithAlpha(accentDark, 68)
                    : MediaColor.FromArgb(30, 15, 23, 42));
            }
            else if (selected)
            {
                visual.CardBorder.Cursor = WpfCursors.Hand;
                visual.CardBorder.BorderThickness = new Thickness(2.5);
                visual.CardBorder.BorderBrush = new SolidColorBrush(accentBright);
                visual.CardBorder.Background = new SolidColorBrush(WindowsThemeService.WithAlpha(accentDark, 78));
            }
            else if (visual.IsHovered)
            {
                visual.CardBorder.Cursor = WpfCursors.Hand;
                visual.CardBorder.BorderThickness = new Thickness(1.75);
                visual.CardBorder.BorderBrush = new SolidColorBrush(WindowsThemeService.WithAlpha(accentBright, 150));
                visual.CardBorder.Background = new SolidColorBrush(MediaColor.FromArgb(46, 20, 30, 48));
            }
            else
            {
                visual.CardBorder.Cursor = WpfCursors.Hand;
                visual.CardBorder.BorderThickness = new Thickness(1.5);
                visual.CardBorder.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(120, 71, 85, 105));
                visual.CardBorder.Background = new SolidColorBrush(MediaColor.FromArgb(28, 15, 23, 42));
            }

            visual.ZoneTitleText.Text = $"Zone {i + 1}";
            visual.ZoneTitleText.FontSize = boxW < 120 || boxH < 80
                ? 15
                : (selected && !_dragging ? 22 : (isAffectedByDrag ? 20 : 19));
            visual.ZoneTitleText.Foreground = new SolidColorBrush(
                (selected && !_dragging) || isAffectedByDrag
                    ? MediaColor.FromArgb(255, 248, 250, 252)
                    : (visual.IsHovered && !_dragging
                        ? MediaColor.FromArgb(235, 226, 232, 240)
                        : MediaColor.FromArgb(195, 203, 213, 225)));

            var wPx = (int)Math.Round(leaf.Bounds.Width);
            var hPx = (int)Math.Round(leaf.Bounds.Height);
            var snappedLabel = string.Empty;
            var isRatioSnapped = _dragging
                                 && shiftDown
                                 && _snapResult is { Snapped: true }
                                 && isAffectedByDrag
                                 && TryResolveSnappedAspectLabel(leaf, wPx, hPx, out snappedLabel);

            var aspectLabel = isRatioSnapped && !string.IsNullOrEmpty(snappedLabel)
                ? snappedLabel
                : DescribeAspect(wPx, hPx);

            visual.DimensionsText.Text = $"{wPx} × {hPx}";
            visual.AspectText.Text = aspectLabel;

            var compactStack = boxW < 180;
            visual.TelemetryPanel.Orientation = compactStack ? WpfOrientation.Vertical : WpfOrientation.Horizontal;
            visual.AspectBadge.Margin = compactStack
                ? new Thickness(0, 4, 0, 0)
                : new Thickness(8, 0, 0, 0);

            if (isRatioSnapped)
            {
                visual.AspectBadge.Background = new SolidColorBrush(accent);
                visual.AspectBadge.BorderBrush = new SolidColorBrush(accentBright);
                visual.AspectText.Foreground = new SolidColorBrush(accentFg);
            }
            else if (_dragging && isAffectedByDrag)
            {
                visual.AspectBadge.Background = new SolidColorBrush(WindowsThemeService.WithAlpha(accentDark, 130));
                visual.AspectBadge.BorderBrush = new SolidColorBrush(WindowsThemeService.WithAlpha(accentBright, 150));
                visual.AspectText.Foreground = new SolidColorBrush(MediaColor.FromArgb(255, 241, 245, 249));
            }
            else
            {
                visual.AspectBadge.Background = new SolidColorBrush(MediaColor.FromArgb(140, 15, 23, 42));
                visual.AspectBadge.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(110, 100, 116, 139));
                visual.AspectText.Foreground = new SolidColorBrush(MediaColor.FromArgb(230, 203, 213, 225));
            }

            var canShowActionBar = boxH >= 106 && boxW >= 132;
            visual.ActionBar.MaxWidth = Math.Max(120, boxW - 16);

            if (_dragging)
            {
                visual.DimensionsText.Foreground = new SolidColorBrush(isAffectedByDrag
                    ? MediaColor.FromArgb(255, 248, 250, 252)
                    : MediaColor.FromArgb(205, 148, 163, 184));
                visual.TelemetryPanel.Visibility = boxH < 52 ? Visibility.Collapsed : Visibility.Visible;
                visual.TelemetryPanel.Opacity = isAffectedByDrag ? 1.0 : 0.85;
                visual.TelemetryPanel.Margin = new Thickness(0, 6, 0, canShowActionBar ? 10 : 0);
                visual.ActionBar.Visibility = canShowActionBar ? Visibility.Visible : Visibility.Collapsed;
                visual.ActionBar.Opacity = 0.0;
                visual.ActionBar.IsHitTestVisible = false;
            }
            else if (selected || visual.IsHovered)
            {
                visual.DimensionsText.Foreground = new SolidColorBrush(MediaColor.FromArgb(235, 203, 213, 225));
                visual.TelemetryPanel.Visibility = boxH < 64 ? Visibility.Collapsed : Visibility.Visible;
                visual.TelemetryPanel.Opacity = 1.0;
                visual.TelemetryPanel.Margin = new Thickness(0, 5, 0, canShowActionBar ? 10 : 0);
                visual.ActionBar.Visibility = canShowActionBar ? Visibility.Visible : Visibility.Collapsed;
                visual.ActionBar.Opacity = canShowActionBar ? 1.0 : 0.0;
                visual.ActionBar.IsHitTestVisible = canShowActionBar;
            }
            else
            {
                visual.DimensionsText.Foreground = new SolidColorBrush(MediaColor.FromArgb(215, 148, 163, 184));
                visual.TelemetryPanel.Visibility = boxH < 72 ? Visibility.Collapsed : Visibility.Visible;
                visual.TelemetryPanel.Opacity = 0.85;
                visual.TelemetryPanel.Margin = new Thickness(0, 5, 0, canShowActionBar ? 10 : 0);
                visual.ActionBar.Visibility = canShowActionBar ? Visibility.Visible : Visibility.Collapsed;
                visual.ActionBar.Opacity = 0.0;
                visual.ActionBar.IsHitTestVisible = false;
            }
        }

        for (var i = 0; i < dividers.Count; i++)
        {
            var divider = dividers[i];
            var visual = _dividerVisuals[i];
            visual.Divider = divider;

            var isActiveDragDivider = _dragging
                                      && _dragDividerPath is not null
                                      && PathsEqual(_dragDividerPath, divider.Path);
            var highlighted = isActiveDragDivider || (!_dragging && visual.IsHovered);

            switch (divider.Orientation)
            {
                case SplitOrientation.Horizontal:
                {
                    var xDip = (divider.First.Right - bounds.X) / _dpiX;
                    var topDip = (divider.ParentBounds.Y - bounds.Y) / _dpiY;
                    var heightDip = Math.Max(0, divider.ParentBounds.Height / _dpiY);

                    visual.HitBorder.Width = DividerHitThicknessDip;
                    visual.HitBorder.Height = heightDip;
                    Canvas.SetLeft(visual.HitBorder, xDip - (DividerHitThicknessDip / 2.0));
                    Canvas.SetTop(visual.HitBorder, topDip);

                    visual.BarLine.Width = highlighted ? 6 : 4;
                    visual.BarLine.Height = Math.Max(0, heightDip - 8);
                    visual.GripPill.Width = highlighted ? 8 : 6;
                    visual.GripPill.Height = Math.Min(36, Math.Max(14, heightDip * 0.12));
                    break;
                }

                case SplitOrientation.Vertical:
                {
                    var yDip = (divider.First.Bottom - bounds.Y) / _dpiY;
                    var leftDip = (divider.ParentBounds.X - bounds.X) / _dpiX;
                    var widthDip = Math.Max(0, divider.ParentBounds.Width / _dpiX);

                    visual.HitBorder.Width = widthDip;
                    visual.HitBorder.Height = DividerHitThicknessDip;
                    Canvas.SetLeft(visual.HitBorder, leftDip);
                    Canvas.SetTop(visual.HitBorder, yDip - (DividerHitThicknessDip / 2.0));

                    visual.BarLine.Width = Math.Max(0, widthDip - 8);
                    visual.BarLine.Height = highlighted ? 6 : 4;
                    visual.GripPill.Width = Math.Min(36, Math.Max(14, widthDip * 0.12));
                    visual.GripPill.Height = highlighted ? 8 : 6;
                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(divider.Orientation), divider.Orientation, null);
            }

            visual.BarLine.Background = new SolidColorBrush(isActiveDragDivider
                ? accentBright
                : WindowsThemeService.WithAlpha(accentBright, highlighted ? (byte)240 : (byte)175));
            visual.GripPill.Background = new SolidColorBrush(highlighted
                ? Colors.White
                : WindowsThemeService.WithAlpha(Colors.White, 210));
        }

        UpdateDragHud(accentBright, shiftDown);
    }

    private void UpdateDragHud(MediaColor accentBright, bool shiftDown)
    {
        if (!_dragging || _dragDivider is not { } divider)
        {
            DragHudBadge.Visibility = Visibility.Collapsed;
            return;
        }

        var pctFirst = divider.Orientation switch
        {
            SplitOrientation.Horizontal => divider.ParentBounds.Width > 0
                ? (int)Math.Round((divider.First.Width / divider.ParentBounds.Width) * 100.0)
                : 50,
            SplitOrientation.Vertical => divider.ParentBounds.Height > 0
                ? (int)Math.Round((divider.First.Height / divider.ParentBounds.Height) * 100.0)
                : 50,
            _ => throw new ArgumentOutOfRangeException(nameof(divider.Orientation), divider.Orientation, null),
        };
        pctFirst = Math.Clamp(pctFirst, 1, 99);
        var pctSecond = 100 - pctFirst;

        DragHudSplitText.Text = $"{pctFirst}% / {pctSecond}%";

        if (shiftDown && _snapResult is { Snapped: true, MatchedRatio: { } snappedRatio })
        {
            DragHudHintText.Text = $"Locked {FormatRatioLabel(snappedRatio)}";
            DragHudHintText.Foreground = new SolidColorBrush(accentBright);
            DragHudBadge.BorderBrush = new SolidColorBrush(accentBright);
        }
        else if (shiftDown)
        {
            DragHudHintText.Text = "Snap active (16:9 · 21:9 · 4:3 · 1:1)";
            DragHudHintText.Foreground = new SolidColorBrush(MediaColor.FromArgb(255, 226, 232, 240));
            DragHudBadge.BorderBrush = new SolidColorBrush(WindowsThemeService.WithAlpha(accentBright, 190));
        }
        else
        {
            DragHudHintText.Text = "Shift: snap aspect ratio";
            DragHudHintText.Foreground = new SolidColorBrush(MediaColor.FromArgb(230, 148, 163, 184));
            DragHudBadge.BorderBrush = new SolidColorBrush(WindowsThemeService.WithAlpha(accentBright, 120));
        }

        DragHudBadge.Visibility = Visibility.Visible;
        DragHudBadge.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        var pillW = DragHudBadge.DesiredSize.Width;
        var pillH = DragHudBadge.DesiredSize.Height;

        var bounds = _monitor.Bounds;
        var dipW = bounds.Width / _dpiX;
        var dipH = bounds.Height / _dpiY;
        var parentLeftDip = (divider.ParentBounds.X - bounds.X) / _dpiX;
        var parentTopDip = (divider.ParentBounds.Y - bounds.Y) / _dpiY;
        var parentRightDip = parentLeftDip + (divider.ParentBounds.Width / _dpiX);
        var parentBottomDip = parentTopDip + (divider.ParentBounds.Height / _dpiY);

        double rawLeft;
        double rawTop;

        switch (divider.Orientation)
        {
            case SplitOrientation.Horizontal:
            {
                var lineXDip = (divider.First.Right - bounds.X) / _dpiX;
                rawLeft = lineXDip - (pillW / 2.0);

                var aboveCursorY = _lastDragPosDip.Y - pillH - 22.0;
                var minTop = Math.Max(TopToolbarSafeBottomDip, parentTopDip + 12.0);
                var maxTop = Math.Max(minTop, Math.Min(dipH - pillH - 16.0, parentBottomDip - pillH - 12.0));
                rawTop = aboveCursorY < minTop
                    ? Math.Min(maxTop, _lastDragPosDip.Y + 26.0)
                    : Math.Clamp(aboveCursorY, minTop, maxTop);
                break;
            }

            case SplitOrientation.Vertical:
            {
                var lineYDip = (divider.First.Bottom - bounds.Y) / _dpiY;
                var minLeft = Math.Max(14.0, parentLeftDip + 12.0);
                var maxLeft = Math.Max(minLeft, Math.Min(dipW - pillW - 14.0, parentRightDip - pillW - 12.0));
                rawLeft = Math.Clamp(_lastDragPosDip.X - (pillW / 2.0), minLeft, maxLeft);

                var aboveLineY = lineYDip - pillH - 18.0;
                rawTop = aboveLineY < TopToolbarSafeBottomDip
                    ? lineYDip + 18.0
                    : aboveLineY;
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(divider.Orientation), divider.Orientation, null);
        }

        var clampedLeft = Math.Clamp(rawLeft, 14.0, Math.Max(14.0, dipW - pillW - 14.0));
        var clampedTop = Math.Clamp(rawTop, TopToolbarSafeBottomDip, Math.Max(TopToolbarSafeBottomDip, dipH - pillH - 16.0));
        Canvas.SetLeft(DragHudBadge, clampedLeft);
        Canvas.SetTop(DragHudBadge, clampedTop);
    }

    private LeafCardVisual CreateLeafVisual(LeafHit leaf, int index, bool canRemove, WpfFontFamily monoFont)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
        };

        var infoStack = new StackPanel
        {
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var titleText = new TextBlock
        {
            Text = $"Zone {index + 1}",
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            IsHitTestVisible = false,
        };

        var telemetryPanel = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        var dimensionsText = new TextBlock
        {
            FontFamily = monoFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            IsHitTestVisible = false,
        };

        var aspectText = new TextBlock
        {
            FontFamily = monoFont,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            IsHitTestVisible = false,
        };

        var aspectBadge = new Border
        {
            CornerRadius = new CornerRadius(999),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            IsHitTestVisible = false,
            Child = aspectText,
        };

        telemetryPanel.Children.Add(dimensionsText);
        telemetryPanel.Children.Add(aspectBadge);

        var actionBar = new WrapPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
        };

        LeafCardVisual? visualRef = null;
        actionBar.Children.Add(MakeZoneActionButton(
            "Split Left / Right",
            () => SplitLeafAt(visualRef?.Leaf.Path, SplitOrientation.Horizontal)));
        actionBar.Children.Add(MakeZoneActionButton(
            "Split Top / Bottom",
            () => SplitLeafAt(visualRef?.Leaf.Path, SplitOrientation.Vertical)));

        if (canRemove)
        {
            actionBar.Children.Add(MakeZoneActionButton(
                "Remove",
                () => RemoveLeafAt(visualRef?.Leaf.Path),
                danger: true));
        }

        infoStack.Children.Add(titleText);
        infoStack.Children.Add(telemetryPanel);
        infoStack.Children.Add(actionBar);
        card.Child = infoStack;

        var visual = new LeafCardVisual(card, titleText, telemetryPanel, dimensionsText, aspectBadge, aspectText, actionBar, leaf);
        visualRef = visual;

        card.MouseEnter += (_, _) =>
        {
            visual.IsHovered = true;
            if (!_dragging)
            {
                UpdateSceneVisuals();
            }
        };

        card.MouseLeave += (_, _) =>
        {
            visual.IsHovered = false;
            if (!_dragging)
            {
                UpdateSceneVisuals();
            }
        };

        card.MouseLeftButtonDown += (_, e) =>
        {
            if (_dragging || IsInteractiveDescendant(e.OriginalSource as DependencyObject))
            {
                return;
            }

            _selectedLeafPath = visual.Leaf.Path;
            Keyboard.Focus(EditorCanvas);
            UpdateSceneVisuals();
            e.Handled = true;
        };

        return visual;
    }

    private DividerHandleVisual CreateDividerVisual(DividerHit divider)
    {
        var hitBorder = new Border
        {
            Background = WpfBrushes.Transparent,
            Cursor = divider.Orientation switch
            {
                SplitOrientation.Horizontal => WpfCursors.SizeWE,
                SplitOrientation.Vertical => WpfCursors.SizeNS,
                _ => throw new ArgumentOutOfRangeException(nameof(divider.Orientation), divider.Orientation, null),
            },
        };

        var hostGrid = new Grid();
        var barLine = new Border
        {
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        var gripPill = new Border
        {
            CornerRadius = new CornerRadius(999),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        hostGrid.Children.Add(barLine);
        hostGrid.Children.Add(gripPill);
        hitBorder.Child = hostGrid;

        var visual = new DividerHandleVisual(hitBorder, barLine, gripPill, divider);

        hitBorder.MouseEnter += (_, _) =>
        {
            visual.IsHovered = true;
            if (!_dragging)
            {
                UpdateSceneVisuals();
            }
        };

        hitBorder.MouseLeave += (_, _) =>
        {
            visual.IsHovered = false;
            if (!_dragging)
            {
                UpdateSceneVisuals();
            }
        };

        hitBorder.MouseLeftButtonDown += (_, e) => StartDividerDrag(visual.Divider, e);
        return visual;
    }

    private void StartDividerDrag(DividerHit divider, MouseButtonEventArgs e)
    {
        _dragStartLayout = CloneLayout(_layout);
        _dragDividerPath = divider.Path;
        _dragDivider = divider;
        _snapResult = null;
        _dragging = true;
        _lastDragPosDip = e.GetPosition(EditorCanvas);

        var clickPhysicalX = _monitor.Bounds.X + (_lastDragPosDip.X * _dpiX);
        var clickPhysicalY = _monitor.Bounds.Y + (_lastDragPosDip.Y * _dpiY);
        _dragGrabOffsetPx = divider.Orientation switch
        {
            SplitOrientation.Horizontal => divider.First.Right - clickPhysicalX,
            SplitOrientation.Vertical => divider.First.Bottom - clickPhysicalY,
            _ => throw new ArgumentOutOfRangeException(nameof(divider.Orientation), divider.Orientation, null),
        };

        EditorCanvas.Cursor = divider.Orientation switch
        {
            SplitOrientation.Horizontal => WpfCursors.SizeWE,
            SplitOrientation.Vertical => WpfCursors.SizeNS,
            _ => throw new ArgumentOutOfRangeException(nameof(divider.Orientation), divider.Orientation, null),
        };

        Keyboard.Focus(EditorCanvas);

        // Capture mouse on the persistent EditorCanvas — NEVER on a transient child element!
        EditorCanvas.CaptureMouse();
        _dragWatchdogTimer.Start();

        if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
        {
            ApplyDragAtPosition(_lastDragPosDip);
        }
        else
        {
            UpdateSceneVisuals();
        }

        e.Handled = true;
    }

    private void CancelActiveDrag()
    {
        if (_dragStartLayout is not null)
        {
            _layout = CloneLayout(_dragStartLayout);
        }

        EndDrag(redraw: true);
    }

    private void OnCanvasDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveDescendant(e.OriginalSource as DependencyObject))
        {
            return;
        }

        Keyboard.Focus(EditorCanvas);
    }

    private void OnWindowPreviewMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (_dragging && !IsLeftButtonPressed(e))
        {
            EndDrag();
        }
    }

    private void OnCanvasMove(object sender, WpfMouseEventArgs e)
    {
        if (!IsLeftButtonPressed(e))
        {
            if (_dragging)
            {
                EndDrag();
            }

            return;
        }

        if (!_dragging || _dragDividerPath is null)
        {
            return;
        }

        _lastDragPosDip = e.GetPosition(EditorCanvas);
        ApplyDragAtPosition(_lastDragPosDip);
    }

    private void ApplyDragAtPosition(WpfPoint posDip)
    {
        if (!_dragging || _dragDividerPath is null)
        {
            return;
        }

        var currentDivider = _dragDivider
                             ?? RegionGeometry.CollectDividers(_layout, _monitor.Bounds)
                                 .FirstOrDefault(d => PathsEqual(d.Path, _dragDividerPath));
        if (currentDivider is null)
        {
            EndDrag();
            return;
        }

        var parent = currentDivider.ParentBounds;
        var raw = currentDivider.Orientation switch
        {
            SplitOrientation.Horizontal => parent.Width > 0
                ? ((_monitor.Bounds.X + (posDip.X * _dpiX) + _dragGrabOffsetPx) - parent.X) / parent.Width
                : 0.5,
            SplitOrientation.Vertical => parent.Height > 0
                ? ((_monitor.Bounds.Y + (posDip.Y * _dpiY) + _dragGrabOffsetPx) - parent.Y) / parent.Height
                : 0.5,
            _ => throw new ArgumentOutOfRangeException(nameof(currentDivider.Orientation), currentDivider.Orientation, null),
        };

        var snapToAspect = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        double distance;
        if (snapToAspect)
        {
            var snap = SplitDistanceSolver.SnapDistance(
                parent,
                currentDivider.Orientation,
                raw,
                maxDistanceDelta: 0.06);
            distance = snap.Distance;
            _snapResult = snap.Snapped ? snap : null;
        }
        else
        {
            distance = SplitNode.ClampDistance(raw);
            _snapResult = null;
        }

        _layout = RegionGeometry.WithDistanceAtPath(_layout, _dragDividerPath, distance);

        var leaves = RegionGeometry.CollectLeaves(_layout, _monitor.Bounds);
        var dividers = RegionGeometry.CollectDividers(_layout, _monitor.Bounds);
        _dragDivider = dividers.FirstOrDefault(d => PathsEqual(d.Path, _dragDividerPath));
        UpdateSceneVisuals(leaves, dividers);
    }

    private void OnCanvasUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            EndDrag();
            e.Handled = true;
        }
    }

    private void OnWindowMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            EndDrag();
        }
    }

    private void OnCanvasLostMouseCapture(object sender, WpfMouseEventArgs e)
    {
        if (_dragging && !ReferenceEquals(Mouse.Captured, EditorCanvas))
        {
            EndDrag();
        }
    }

    private void OnWindowLostMouseCapture(object sender, WpfMouseEventArgs e)
    {
        if (_dragging && !ReferenceEquals(Mouse.Captured, EditorCanvas))
        {
            EndDrag();
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_dragging)
        {
            EndDrag();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosing = true;
        UnregisterThreadKeyHooks();
        if (_theme is not null)
        {
            _theme.Changed -= OnSystemThemeChanged;
        }

        EndDrag(redraw: false);
    }

    private void OnSystemThemeChanged()
    {
        if (IsLoaded && !_isClosing)
        {
            UpdateSceneVisuals();
        }
    }

    private void EndDrag(bool redraw = true)
    {
        var wasDragging = _dragging;
        _dragging = false;
        _dragStartLayout = null;
        _dragDividerPath = null;
        _dragDivider = null;
        _snapResult = null;
        _dragGrabOffsetPx = 0;
        _dragWatchdogTimer.Stop();
        EditorCanvas.Cursor = null;

        if (EditorCanvas.IsMouseCaptured)
        {
            EditorCanvas.ReleaseMouseCapture();
        }
        else if (Mouse.Captured is not null && ReferenceEquals(Mouse.Captured, this))
        {
            Mouse.Capture(null);
        }

        DragHudBadge.Visibility = Visibility.Collapsed;

        if (redraw && wasDragging && !_isClosing)
        {
            UpdateSceneVisuals();
        }
    }

    private static bool IsInteractiveDescendant(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is WpfButtonBase or WpfTextBoxBase)
            {
                return true;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private static bool IsLeftButtonPressed(WpfMouseEventArgs e) =>
        e.LeftButton == MouseButtonState.Pressed && Mouse.LeftButton == MouseButtonState.Pressed;

    private WpfButton MakeZoneActionButton(string label, Action onClick, bool danger = false)
    {
        var btn = new WpfButton
        {
            Style = (Style)WpfApplication.Current.FindResource(danger ? "DangerButton" : "SecondaryButton"),
            Content = label,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(3, 2, 3, 2),
            FontSize = 11.5,
        };
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            onClick();
            if (!_isClosing && !PresetNameBox.IsKeyboardFocusWithin)
            {
                Keyboard.Focus(EditorCanvas);
            }
        };
        return btn;
    }

    private bool TryResolveSnappedAspectLabel(LeafHit leaf, int width, int height, out string label)
    {
        label = string.Empty;
        if (_dragDividerPath is null || _snapResult is not { Snapped: true, MatchedRatio: { } matchedRatio })
        {
            return false;
        }

        if (leaf.Path.Count == _dragDividerPath.Count + 1 && _snapResult.MatchedPane is { } matchedPane)
        {
            var leafSide = leaf.Path[^1] == 0 ? PaneSide.First : PaneSide.Second;
            if (leafSide == matchedPane)
            {
                label = FormatRatioLabel(matchedRatio);
                return true;
            }
        }

        if (width > 0 && height > 0)
        {
            var actual = (double)width / height;
            foreach (var candidate in CommonAspectRatios.All)
            {
                if (Math.Abs(actual - candidate.Value) / candidate.Value <= 0.008)
                {
                    label = FormatRatioLabel(candidate);
                    return true;
                }
            }
        }

        return false;
    }

    private static string FormatRatioLabel(AspectRatio ratio) =>
        $"{ratio.Width}:{ratio.Height}";

    private static string DescribeAspect(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return string.Empty;
        }

        var actual = (double)width / height;
        var closest = CommonAspectRatios.All
            .OrderBy(r => Math.Abs(actual - r.Value) / r.Value)
            .First();

        if (Math.Abs(actual - closest.Value) / closest.Value <= 0.015)
        {
            return FormatRatioLabel(closest);
        }

        if (actual is >= 2.36 and <= 2.41)
        {
            return "21:9";
        }

        if (actual is >= 0.415 and <= 0.424)
        {
            return "9:21";
        }

        var gcd = Gcd(width, height);
        var rw = width / gcd;
        var rh = height / gcd;
        if (rw <= 24 && rh <= 24)
        {
            return $"{rw}:{rh}";
        }

        return string.Create(CultureInfo.InvariantCulture, $"{actual:0.00}:1");
    }

    private static int Gcd(int a, int b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0)
        {
            var t = a % b;
            a = b;
            b = t;
        }

        return Math.Max(1, a);
    }

    private static MediaColor ResolveBrushColor(string resourceKey, MediaColor fallback)
    {
        if (WpfApplication.Current?.Resources[resourceKey] is SolidColorBrush brush)
        {
            return brush.Color;
        }

        return fallback;
    }

    private static WpfFontFamily ResolveMonoFont()
    {
        if (WpfApplication.Current?.Resources["MonoFont"] is WpfFontFamily font)
        {
            return font;
        }

        return new WpfFontFamily("Cascadia Mono, Consolas, Segoe UI");
    }

    private static RegionLayout CloneLayout(RegionLayout source) =>
        new()
        {
            Name = source.Name,
            Splits = CloneSplitNode(source.Splits),
        };

    private static SplitNode? CloneSplitNode(SplitNode? node) =>
        node is null
            ? null
            : new SplitNode
            {
                Orientation = node.Orientation,
                Distance = node.Distance,
                Child1 = CloneSplitNode(node.Child1),
                Child2 = CloneSplitNode(node.Child2),
            };

    private void SplitSelected(SplitOrientation orientation) =>
        SplitLeafAt(_selectedLeafPath, orientation);

    private void SplitLeafAt(IReadOnlyList<int>? explicitPath, SplitOrientation orientation)
    {
        EndDrag(redraw: false);

        if (_layout.Splits is null)
        {
            _layout = RegionLayout.FromSplit(_layout.Name ?? "Custom", SplitNode.LeafSplit(orientation, 0.5));
            _selectedLeafPath = RegionGeometry.CollectLeaves(_layout, _monitor.Bounds).FirstOrDefault()?.Path;
            RebuildScene();
            return;
        }

        var targetPath = explicitPath
                         ?? _selectedLeafPath
                         ?? RegionGeometry.CollectLeaves(_layout, _monitor.Bounds).FirstOrDefault()?.Path;
        if (targetPath is null)
        {
            return;
        }

        _layout = RegionGeometry.SplitLeafAtPath(_layout, targetPath, orientation, 0.5);
        _selectedLeafPath = RegionGeometry.CollectLeaves(_layout, _monitor.Bounds)
            .FirstOrDefault(l => l.Path.Take(targetPath.Count).SequenceEqual(targetPath))?.Path;
        RebuildScene();
    }

    private void MergeSelected() =>
        RemoveLeafAt(_selectedLeafPath);

    private void RemoveLeafAt(IReadOnlyList<int>? explicitPath)
    {
        EndDrag(redraw: false);

        var leaves = RegionGeometry.CollectLeaves(_layout, _monitor.Bounds);
        var targetPath = explicitPath ?? _selectedLeafPath;
        if (targetPath is null || leaves.Count <= 1)
        {
            return;
        }

        _layout = RegionGeometry.RemoveLeafAtPath(_layout, targetPath);
        _selectedLeafPath = RegionGeometry.CollectLeaves(_layout, _monitor.Bounds).FirstOrDefault()?.Path;
        RebuildScene();
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        EndDrag(redraw: false);
        _layout = CloneLayout(_initialLayout);
        PresetNameBox.Text = _initialPresetNameText;
        _selectedLeafPath = RegionGeometry.CollectLeaves(_layout, _monitor.Bounds).FirstOrDefault()?.Path;
        RebuildScene();
        Keyboard.Focus(EditorCanvas);
    }

    private void OnSaveAndClose(object sender, RoutedEventArgs e) => SaveAndClose();

    private void SaveAndClose()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        EndDrag(redraw: false);

        var enteredName = PresetNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(enteredName))
        {
            enteredName = "My Layout";
        }

        // Never overwrite built-in presets; fork under a custom name instead.
        if (ConfigService.IsBuiltinName(enteredName))
        {
            enteredName = _session.NextUniquePresetName($"{enteredName} (Custom)");
        }

        var saved = new RegionLayout
        {
            Name = enteredName,
            Splits = _layout.Splits,
        };
        _session.AddOrReplacePreset(saved);
        _session.SetActive(_monitor.Key, saved);
        _layout = saved;
        Applied = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => CancelAndClose();

    private void CancelAndClose()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        Applied = false;
        EndDrag(redraw: false);
        Close();
    }

    private static bool IsUnderPath(IReadOnlyList<int> candidatePath, IReadOnlyList<int> ancestorPath)
    {
        if (candidatePath.Count <= ancestorPath.Count)
        {
            return false;
        }

        for (var i = 0; i < ancestorPath.Count; i++)
        {
            if (candidatePath[i] != ancestorPath[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool PathsEqual(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    private sealed class LeafCardVisual(
        Border cardBorder,
        TextBlock zoneTitleText,
        StackPanel telemetryPanel,
        TextBlock dimensionsText,
        Border aspectBadge,
        TextBlock aspectText,
        WrapPanel actionBar,
        LeafHit leaf)
    {
        public Border CardBorder { get; } = cardBorder;

        public TextBlock ZoneTitleText { get; } = zoneTitleText;

        public StackPanel TelemetryPanel { get; } = telemetryPanel;

        public TextBlock DimensionsText { get; } = dimensionsText;

        public Border AspectBadge { get; } = aspectBadge;

        public TextBlock AspectText { get; } = aspectText;

        public WrapPanel ActionBar { get; } = actionBar;

        public LeafHit Leaf { get; set; } = leaf;

        public bool IsHovered { get; set; }
    }

    private sealed class DividerHandleVisual(
        Border hitBorder,
        Border barLine,
        Border gripPill,
        DividerHit divider)
    {
        public Border HitBorder { get; } = hitBorder;

        public Border BarLine { get; } = barLine;

        public Border GripPill { get; } = gripPill;

        public DividerHit Divider { get; set; } = divider;

        public bool IsHovered { get; set; }
    }
}
