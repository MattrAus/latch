using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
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
    private static readonly WpfFontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    private static readonly WpfFontFamily TextFont = new("Segoe UI Variable Text, Segoe UI");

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

        var leaves = RegionGeometry.CollectLeaves(_layout, bounds);
        var dividers = RegionGeometry.CollectDividers(_layout, bounds);

        for (var i = 0; i < leaves.Count; i++)
        {
            var leafVisual = CreateLeafVisual(leaves[i], i, leaves.Count > 1);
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
            visual.CardBorder.CornerRadius = ResolveCardCornerRadius(boxW, boxH);
            Canvas.SetLeft(visual.CardBorder, boxX);
            Canvas.SetTop(visual.CardBorder, boxY);

            var isActiveVisual = (_dragging && isAffectedByDrag) || (!_dragging && selected);
            var isHoveredOnly = !_dragging && !selected && visual.IsHovered;

            if (_dragging)
            {
                visual.CardBorder.Cursor = WpfCursors.Arrow;
                visual.CardBorder.BorderThickness = new Thickness(isAffectedByDrag ? 2.0 : 1.25);
                SetBrushColor(visual.CardStroke, isAffectedByDrag
                    ? WindowsThemeService.WithAlpha(accentBright, 230)
                    : MediaColor.FromArgb(115, 71, 85, 105));
                SetBrushColor(visual.CardFill, isAffectedByDrag
                    ? WindowsThemeService.WithAlpha(accentDark, 68)
                    : MediaColor.FromArgb(30, 15, 23, 42));
            }
            else if (selected)
            {
                visual.CardBorder.Cursor = WpfCursors.Hand;
                visual.CardBorder.BorderThickness = new Thickness(2.5);
                SetBrushColor(visual.CardStroke, accentBright);
                SetBrushColor(visual.CardFill, WindowsThemeService.WithAlpha(accentDark, 78));
            }
            else if (visual.IsHovered)
            {
                visual.CardBorder.Cursor = WpfCursors.Hand;
                visual.CardBorder.BorderThickness = new Thickness(1.75);
                SetBrushColor(visual.CardStroke, WindowsThemeService.WithAlpha(accentBright, 150));
                SetBrushColor(visual.CardFill, MediaColor.FromArgb(46, 20, 30, 48));
            }
            else
            {
                visual.CardBorder.Cursor = WpfCursors.Hand;
                visual.CardBorder.BorderThickness = new Thickness(1.5);
                SetBrushColor(visual.CardStroke, MediaColor.FromArgb(120, 71, 85, 105));
                SetBrushColor(visual.CardFill, MediaColor.FromArgb(28, 15, 23, 42));
            }

            if (isActiveVisual)
            {
                SetBrushColor(visual.PlaqueFill, MediaColor.FromArgb(218, 15, 20, 30));
                SetBrushColor(visual.PlaqueStroke, WindowsThemeService.WithAlpha(accentBright, _dragging ? (byte)160 : (byte)155));
                SetBrushColor(visual.TitleBrush, MediaColor.FromArgb(255, 248, 250, 252));
                SetBrushColor(visual.DimsBrush, _dragging
                    ? MediaColor.FromArgb(196, 226, 232, 240)
                    : MediaColor.FromArgb(184, 214, 224, 236));
                SetBrushColor(visual.DimsSeparatorBrush, _dragging
                    ? MediaColor.FromArgb(128, 148, 163, 184)
                    : MediaColor.FromArgb(120, 148, 163, 184));
            }
            else if (isHoveredOnly)
            {
                SetBrushColor(visual.PlaqueFill, MediaColor.FromArgb(210, 16, 21, 31));
                SetBrushColor(visual.PlaqueStroke, WindowsThemeService.WithAlpha(accentBright, 105));
                SetBrushColor(visual.TitleBrush, MediaColor.FromArgb(245, 241, 245, 249));
                SetBrushColor(visual.DimsBrush, MediaColor.FromArgb(178, 203, 213, 225));
                SetBrushColor(visual.DimsSeparatorBrush, MediaColor.FromArgb(115, 148, 163, 184));
            }
            else
            {
                SetBrushColor(visual.PlaqueFill, _dragging
                    ? MediaColor.FromArgb(192, 15, 19, 28)
                    : MediaColor.FromArgb(196, 15, 19, 28));
                SetBrushColor(visual.PlaqueStroke, _dragging
                    ? MediaColor.FromArgb(34, 255, 255, 255)
                    : MediaColor.FromArgb(38, 255, 255, 255));
                SetBrushColor(visual.TitleBrush, _dragging
                    ? MediaColor.FromArgb(205, 203, 213, 225)
                    : MediaColor.FromArgb(218, 226, 232, 240));
                SetBrushColor(visual.DimsBrush, _dragging
                    ? MediaColor.FromArgb(160, 186, 199, 214)
                    : MediaColor.FromArgb(168, 186, 199, 214));
                SetBrushColor(visual.DimsSeparatorBrush, _dragging
                    ? MediaColor.FromArgb(95, 148, 163, 184)
                    : MediaColor.FromArgb(100, 148, 163, 184));
            }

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

            var wText = wPx.ToString(CultureInfo.InvariantCulture);
            var hText = hPx.ToString(CultureInfo.InvariantCulture);
            if (!string.Equals(visual.WidthRun.Text, wText, StringComparison.Ordinal))
            {
                visual.WidthRun.Text = wText;
            }

            if (!string.Equals(visual.HeightRun.Text, hText, StringComparison.Ordinal))
            {
                visual.HeightRun.Text = hText;
            }

            if (!string.Equals(visual.AspectText.Text, aspectLabel, StringComparison.Ordinal))
            {
                visual.AspectText.Text = aspectLabel;
            }

            if (isRatioSnapped)
            {
                SetBrushColor(visual.AspectFill, accent);
                SetBrushColor(visual.AspectStroke, accentBright);
                SetBrushColor(visual.AspectTextBrush, accentFg);
            }
            else if (isActiveVisual)
            {
                SetBrushColor(visual.AspectFill, WindowsThemeService.WithAlpha(accentDark, 140));
                SetBrushColor(visual.AspectStroke, WindowsThemeService.WithAlpha(accentBright, _dragging ? (byte)155 : (byte)150));
                SetBrushColor(visual.AspectTextBrush, MediaColor.FromArgb(255, 248, 250, 252));
            }
            else if (isHoveredOnly)
            {
                SetBrushColor(visual.AspectFill, WindowsThemeService.WithAlpha(accentDark, 90));
                SetBrushColor(visual.AspectStroke, WindowsThemeService.WithAlpha(accentBright, 105));
                SetBrushColor(visual.AspectTextBrush, MediaColor.FromArgb(238, 226, 232, 240));
            }
            else
            {
                SetBrushColor(visual.AspectFill, _dragging
                    ? MediaColor.FromArgb(22, 255, 255, 255)
                    : MediaColor.FromArgb(24, 255, 255, 255));
                SetBrushColor(visual.AspectStroke, _dragging
                    ? MediaColor.FromArgb(42, 255, 255, 255)
                    : MediaColor.FromArgb(46, 255, 255, 255));
                SetBrushColor(visual.AspectTextBrush, _dragging
                    ? MediaColor.FromArgb(200, 203, 213, 225)
                    : MediaColor.FromArgb(210, 203, 213, 225));
            }

            var isUltraTiny = boxW < 40 || boxH < 32;
            var isMicro = !isUltraTiny && (boxW < 112 || boxH < 60);
            var isCompact = !isUltraTiny && !isMicro && (boxW < 180 || boxH < 104);
            var isVeryCompact = isCompact && (boxW < 140 || boxH < 84);

            if (isUltraTiny)
            {
                visual.LabelPlaque.Visibility = Visibility.Collapsed;
                visual.TelemetryPanel.Visibility = Visibility.Collapsed;
                visual.ActionBar.Visibility = Visibility.Collapsed;
                visual.ActionBar.Opacity = 0.0;
                visual.ActionBar.IsHitTestVisible = false;
                continue;
            }

            visual.LabelPlaque.Visibility = Visibility.Visible;

            if (isMicro)
            {
                var useShortNumeral = boxW < 88;
                visual.ZoneTitleText.Text = useShortNumeral ? $"{i + 1}" : $"Zone {i + 1}";
                visual.ZoneTitleText.FontFamily = useShortNumeral ? TextFont : DisplayFont;
                visual.ZoneTitleText.FontSize = useShortNumeral ? 13.0 : 14.0;
                visual.LabelPlaque.CornerRadius = new CornerRadius(useShortNumeral ? 7 : 8);
                visual.LabelPlaque.Padding = useShortNumeral
                    ? new Thickness(8, 3, 8, 3)
                    : new Thickness(10, 5, 10, 5);
                visual.TelemetryPanel.Visibility = Visibility.Collapsed;
                visual.ActionBar.Visibility = Visibility.Collapsed;
                visual.ActionBar.Opacity = 0.0;
                visual.ActionBar.IsHitTestVisible = false;
                continue;
            }

            visual.ZoneTitleText.Text = $"Zone {i + 1}";
            visual.ZoneTitleText.FontFamily = DisplayFont;
            visual.ZoneTitleText.FontSize = isVeryCompact
                ? 15.0
                : (isCompact
                    ? 17.0
                    : (selected && !_dragging ? 20.5 : (isAffectedByDrag ? 19.5 : 18.5)));

            visual.LabelPlaque.CornerRadius = new CornerRadius(isCompact ? 10 : 12);
            visual.LabelPlaque.Padding = isVeryCompact
                ? new Thickness(10, 6, 10, 6)
                : (isCompact
                    ? new Thickness(12, 8, 12, 8)
                    : new Thickness(16, 10, 16, 10));

            visual.DimensionsText.FontSize = isVeryCompact ? 11.0 : (isCompact ? 11.5 : 12.0);
            visual.AspectText.FontSize = isCompact ? 10.5 : 11.0;
            visual.AspectBadge.CornerRadius = new CornerRadius(isCompact ? 5 : 6);
            visual.AspectBadge.Padding = isCompact
                ? new Thickness(6, 1.5, 6, 1.5)
                : new Thickness(7, 2, 7, 2);

            var compactStack = boxW < 208;
            visual.TelemetryPanel.Orientation = compactStack ? WpfOrientation.Vertical : WpfOrientation.Horizontal;
            visual.TelemetryPanel.Margin = new Thickness(0, isCompact ? 4 : 5, 0, 0);
            visual.TelemetryPanel.Opacity = 1.0;
            visual.AspectBadge.Margin = compactStack
                ? new Thickness(0, 4, 0, 0)
                : new Thickness(isCompact ? 7 : 8, 0, 0, 0);
            visual.AspectBadge.Visibility = !string.IsNullOrEmpty(aspectLabel)
                                            && (!compactStack || boxH >= (isCompact ? 116 : 122))
                ? Visibility.Visible
                : Visibility.Collapsed;

            var minTelemetryHeight = _dragging ? 74 : (selected || visual.IsHovered ? 78 : 84);
            visual.TelemetryPanel.Visibility = boxH < minTelemetryHeight
                ? Visibility.Collapsed
                : Visibility.Visible;

            var minHeightForActions = boxW < 240 ? 168 : 132;
            var canShowActionBar = boxW >= 144 && boxH >= minHeightForActions;
            visual.ActionBar.MaxWidth = Math.Max(120, boxW - 20);
            visual.ActionBar.Margin = new Thickness(0, isCompact ? 8 : 10, 0, 0);

            if (_dragging)
            {
                visual.ActionBar.Visibility = canShowActionBar ? Visibility.Visible : Visibility.Collapsed;
                visual.ActionBar.Opacity = 0.0;
                visual.ActionBar.IsHitTestVisible = false;
            }
            else if (selected || visual.IsHovered)
            {
                visual.ActionBar.Visibility = canShowActionBar ? Visibility.Visible : Visibility.Collapsed;
                visual.ActionBar.Opacity = canShowActionBar ? 1.0 : 0.0;
                visual.ActionBar.IsHitTestVisible = canShowActionBar;
            }
            else
            {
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

    private LeafCardVisual CreateLeafVisual(LeafHit leaf, int index, bool canRemove)
    {
        var cardFill = new SolidColorBrush();
        var cardStroke = new SolidColorBrush();
        var plaqueFill = new SolidColorBrush();
        var plaqueStroke = new SolidColorBrush();
        var titleBrush = new SolidColorBrush();
        var dimsBrush = new SolidColorBrush();
        var dimsSeparatorBrush = new SolidColorBrush();
        var aspectFill = new SolidColorBrush();
        var aspectStroke = new SolidColorBrush();
        var aspectTextBrush = new SolidColorBrush();

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 6, 8, 6),
            ClipToBounds = true,
            Background = cardFill,
            BorderBrush = cardStroke,
        };

        var infoStack = new StackPanel
        {
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var labelStack = new StackPanel
        {
            Orientation = WpfOrientation.Vertical,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        var titleText = new TextBlock
        {
            Text = $"Zone {index + 1}",
            FontFamily = DisplayFont,
            FontWeight = FontWeights.SemiBold,
            Foreground = titleBrush,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            IsHitTestVisible = false,
        };
        Typography.SetNumeralAlignment(titleText, FontNumeralAlignment.Tabular);

        var telemetryPanel = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        var widthRun = new Run();
        var separatorRun = new Run(" × ") { Foreground = dimsSeparatorBrush };
        var heightRun = new Run();

        var dimensionsText = new TextBlock
        {
            FontFamily = TextFont,
            FontSize = 12.0,
            FontWeight = FontWeights.Normal,
            Foreground = dimsBrush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            IsHitTestVisible = false,
        };
        Typography.SetNumeralAlignment(dimensionsText, FontNumeralAlignment.Tabular);
        dimensionsText.Inlines.Add(widthRun);
        dimensionsText.Inlines.Add(separatorRun);
        dimensionsText.Inlines.Add(heightRun);

        var aspectText = new TextBlock
        {
            FontFamily = TextFont,
            FontSize = 11.0,
            FontWeight = FontWeights.SemiBold,
            Foreground = aspectTextBrush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            IsHitTestVisible = false,
        };
        Typography.SetNumeralAlignment(aspectText, FontNumeralAlignment.Tabular);

        var aspectBadge = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1.0),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(8, 0, 0, 0),
            Background = aspectFill,
            BorderBrush = aspectStroke,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            IsHitTestVisible = false,
            Child = aspectText,
        };

        telemetryPanel.Children.Add(dimensionsText);
        telemetryPanel.Children.Add(aspectBadge);

        labelStack.Children.Add(titleText);
        labelStack.Children.Add(telemetryPanel);

        var labelPlaque = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1.0),
            Padding = new Thickness(16, 10, 16, 10),
            Background = plaqueFill,
            BorderBrush = plaqueStroke,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Child = labelStack,
        };

        var actionBar = new WrapPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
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

        infoStack.Children.Add(labelPlaque);
        infoStack.Children.Add(actionBar);
        card.Child = infoStack;

        var visual = new LeafCardVisual(
            card,
            cardFill,
            cardStroke,
            labelPlaque,
            plaqueFill,
            plaqueStroke,
            titleText,
            titleBrush,
            telemetryPanel,
            dimensionsText,
            dimsBrush,
            dimsSeparatorBrush,
            widthRun,
            heightRun,
            aspectBadge,
            aspectFill,
            aspectStroke,
            aspectText,
            aspectTextBrush,
            actionBar,
            leaf);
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

    private static void SetBrushColor(SolidColorBrush brush, MediaColor color)
    {
        if (brush.Color != color)
        {
            brush.Color = color;
        }
    }

    private static CornerRadius ResolveCardCornerRadius(double width, double height)
    {
        var minEdge = Math.Min(width, height);
        var radius = minEdge < 36.0
            ? Math.Max(4.0, Math.Round(minEdge / 3.0, 1))
            : 12.0;
        return new CornerRadius(radius);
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
        SolidColorBrush cardFill,
        SolidColorBrush cardStroke,
        Border labelPlaque,
        SolidColorBrush plaqueFill,
        SolidColorBrush plaqueStroke,
        TextBlock zoneTitleText,
        SolidColorBrush titleBrush,
        StackPanel telemetryPanel,
        TextBlock dimensionsText,
        SolidColorBrush dimsBrush,
        SolidColorBrush dimsSeparatorBrush,
        Run widthRun,
        Run heightRun,
        Border aspectBadge,
        SolidColorBrush aspectFill,
        SolidColorBrush aspectStroke,
        TextBlock aspectText,
        SolidColorBrush aspectTextBrush,
        WrapPanel actionBar,
        LeafHit leaf)
    {
        public Border CardBorder { get; } = cardBorder;

        public SolidColorBrush CardFill { get; } = cardFill;

        public SolidColorBrush CardStroke { get; } = cardStroke;

        public Border LabelPlaque { get; } = labelPlaque;

        public SolidColorBrush PlaqueFill { get; } = plaqueFill;

        public SolidColorBrush PlaqueStroke { get; } = plaqueStroke;

        public TextBlock ZoneTitleText { get; } = zoneTitleText;

        public SolidColorBrush TitleBrush { get; } = titleBrush;

        public StackPanel TelemetryPanel { get; } = telemetryPanel;

        public TextBlock DimensionsText { get; } = dimensionsText;

        public SolidColorBrush DimsBrush { get; } = dimsBrush;

        public SolidColorBrush DimsSeparatorBrush { get; } = dimsSeparatorBrush;

        public Run WidthRun { get; } = widthRun;

        public Run HeightRun { get; } = heightRun;

        public Border AspectBadge { get; } = aspectBadge;

        public SolidColorBrush AspectFill { get; } = aspectFill;

        public SolidColorBrush AspectStroke { get; } = aspectStroke;

        public TextBlock AspectText { get; } = aspectText;

        public SolidColorBrush AspectTextBrush { get; } = aspectTextBrush;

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
