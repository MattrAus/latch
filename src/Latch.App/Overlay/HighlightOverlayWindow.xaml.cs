using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.App.Services;
using Latch.Core.Aspect;
using Latch.Core.Regions;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MediaColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace Latch.App.Overlay;

public enum OverlayVisualMode
{
    Flash,
    Preview,
    DragHover,
}

public partial class HighlightOverlayWindow : Window
{
    private const double CardInsetDip = 4.0;
    private const double CardCornerRadiusDip = 12.0;
    private const double TopHeaderTopDip = 18.0;

    private static readonly Duration EntranceDuration = new(TimeSpan.FromMilliseconds(115));
    private static readonly Duration GlideDuration = new(TimeSpan.FromMilliseconds(145));
    private static readonly Duration StateFadeDuration = new(TimeSpan.FromMilliseconds(125));
    private static readonly Duration DismissDuration = new(TimeSpan.FromMilliseconds(100));
    private static readonly Duration LandingDuration = new(TimeSpan.FromMilliseconds(150));
    private static readonly WpfFontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    private static readonly WpfFontFamily TextFont = new("Segoe UI Variable Text, Segoe UI");
    private static readonly WpfFontFamily MonoFont = new("Cascadia Mono, Consolas, Segoe UI");

    private readonly WindowsThemeService _theme;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _closeCompleteTimer;
    private readonly List<ZoneCardVisual> _zoneVisuals = [];
    private readonly HashSet<int> _activeTargetIndices = [];
    private readonly SolidColorBrush _backdropBrush = new();

    private Border? _activeHighlightFrame;
    private SolidColorBrush? _activeHighlightFill;
    private SolidColorBrush? _activeHighlightStroke;
    private ScaleTransform? _activeHighlightScale;

    private Border? _placementSilhouetteFrame;
    private SolidColorBrush? _placementSilhouetteFill;
    private SolidColorBrush? _placementSilhouetteStroke;
    private RegionRect? _lastPlacementPreviewPhysical;

    private Border? _captionCard;
    private SolidColorBrush? _captionFillBrush;
    private SolidColorBrush? _captionStrokeBrush;
    private SolidColorBrush? _captionTagFillBrush;
    private SolidColorBrush? _captionTagStrokeBrush;
    private SolidColorBrush? _captionTagTextBrush;
    private SolidColorBrush? _captionTitleBrush;
    private SolidColorBrush? _captionHintBrush;

    private OverlayPalette _palette;
    private MediaColor _renderedAccent;
    private bool _renderedIsDark;
    private bool _sceneBuilt;
    private bool _lastWasTimedFlash;
    private bool _closingAnimationActive;
    private bool _highlightVisible;
    private int _renderedGapPx = -1;
    private OverlayVisualMode _renderedMode = OverlayVisualMode.Flash;
    private string _renderedTitle = string.Empty;
    private RegionRect _renderedMonitorBounds;
    private bool _hasRenderedMonitorBounds;
    private int _generation;

    public HighlightOverlayWindow(WindowsThemeService theme)
    {
        _theme = theme;
        _palette = BuildPalette(theme);
        InitializeComponent();

        BackdropScrim.Background = _backdropBrush;

        _hideTimer = new DispatcherTimer();
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            HideOverlay(animate: NativeMethods.AreClientAreaAnimationsEnabled());
        };

        _closeCompleteTimer = new DispatcherTimer();
        _closeCompleteTimer.Tick += OnCloseCompleteTick;

        _theme.Changed += OnThemeChanged;
        Closed += (_, _) => _theme.Changed -= OnThemeChanged;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowStyle(
                hwnd,
                NativeMethods.GWL_EXSTYLE,
                ex | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT);
        };
    }

    public string? ActiveMonitorKey { get; private set; }

    /// <summary>
    /// True when the overlay HWND is shown, not mid-dismiss, and RootHost is actually painted.
    /// Prefer this over <see cref="Window.IsVisible"/> — animated hide leaves IsVisible true at opacity 0.
    /// </summary>
    public bool IsInteractivelyVisible =>
        IsVisible && !_closingAnimationActive && RootHost.Opacity > 0.01;

    /// <summary>
    /// Pre-creates the Win32 HWND on <paramref name="monitorPhysical"/> and builds the zone card visual tree
    /// while keeping the overlay hidden so the first Shift+Drag press renders in a single frame.
    /// </summary>
    public void PrepareScene(
        string monitorKey,
        RegionRect monitorPhysical,
        RegionLayout layout,
        string? caption,
        int gapPx,
        OverlayVisualMode mode)
    {
        if (IsVisible || _closingAnimationActive)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        EnsureMonitorPlacement(hwnd, monitorPhysical, showWindow: false);

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        var dipW = monitorPhysical.Width / scaleX;
        var dipH = monitorPhysical.Height / scaleY;

        var (appliedLeaves, dipRects) = ComputeLeafRects(layout, monitorPhysical, gapPx, scaleX, scaleY);
        var resolvedTitle = ResolveBannerTitle(layout, caption);

        if (CanReuseScene(monitorKey, dipW, dipH, gapPx, mode, resolvedTitle, dipRects))
        {
            return;
        }

        ActiveMonitorKey = monitorKey;
        _lastWasTimedFlash = false;
        _renderedGapPx = gapPx;
        _renderedMode = mode;
        _renderedTitle = resolvedTitle;
        _renderedAccent = _theme.AccentColor;
        _renderedIsDark = _theme.IsDarkTheme;
        _palette = BuildPalette(_theme);

        BuildScene(
            dipW,
            dipH,
            appliedLeaves,
            dipRects,
            resolvedTitle,
            mode,
            targetIndices: []);
    }

    public void ShowLayout(
        string monitorKey,
        RegionRect monitorPhysical,
        RegionLayout layout,
        string? caption,
        TimeSpan? duration,
        int highlightedZoneIndex = -1,
        IReadOnlyList<int>? highlightedZoneIndices = null,
        int gapPx = 0,
        bool animate = true,
        OverlayVisualMode mode = OverlayVisualMode.Flash,
        RegionRect? placementPreviewPhysical = null)
    {
        _hideTimer.Stop();
        _closeCompleteTimer.Stop();

        // Cancel an in-flight dismiss so the next show cannot inherit RootHost opacity 0.
        if (_closingAnimationActive)
        {
            _closingAnimationActive = false;
            SetOpacityImmediate(RootHost, 1.0);
            SetOpacityImmediate(BackdropScrim, 1.0);
        }

        var wasVisible = IsVisible && !_closingAnimationActive && RootHost.Opacity > 0.01;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();

        if (!wasVisible)
        {
            EnsureMonitorPlacement(hwnd, monitorPhysical, showWindow: false);
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        var dipW = monitorPhysical.Width / scaleX;
        var dipH = monitorPhysical.Height / scaleY;

        var (appliedLeaves, dipRects) = ComputeLeafRects(layout, monitorPhysical, gapPx, scaleX, scaleY);
        var nextTargets = NormalizeTargetIndices(highlightedZoneIndex, highlightedZoneIndices, dipRects.Count);
        var resolvedTitle = ResolveBannerTitle(layout, caption);

        if (duration is null
            && !_lastWasTimedFlash
            && CanReuseScene(monitorKey, dipW, dipH, gapPx, mode, resolvedTitle, dipRects))
        {
            TransitionHighlightedZones(nextTargets, animate: wasVisible && animate, forceRefresh: !wasVisible);
            UpdatePlacementSilhouette(monitorPhysical, placementPreviewPhysical, scaleX, scaleY, animate: false);

            var needsReveal = !wasVisible || RootHost.Opacity < 0.01;
            if (needsReveal)
            {
                SetOpacityImmediate(BackdropScrim, 1.0);
                if (animate)
                {
                    SetOpacityImmediate(RootHost, 0.0);
                    if (!IsVisible)
                    {
                        Show();
                    }

                    EnsureMonitorPlacement(hwnd, monitorPhysical, showWindow: true, forceZOrder: true);
                    AnimateOpacity(RootHost, 1.0, EntranceDuration, EasingMode.EaseOut);
                }
                else
                {
                    SetOpacityImmediate(RootHost, 1.0);
                    if (!IsVisible)
                    {
                        Show();
                    }

                    EnsureMonitorPlacement(hwnd, monitorPhysical, showWindow: true, forceZOrder: true);
                }
            }
            else
            {
                EnsureMonitorPlacement(hwnd, monitorPhysical, showWindow: true, forceZOrder: true);
            }

            return;
        }

        _generation++;
        _closingAnimationActive = false;
        ActiveMonitorKey = monitorKey;
        _lastWasTimedFlash = duration is not null;
        _renderedGapPx = gapPx;
        _renderedMode = mode;
        _renderedTitle = resolvedTitle;
        _renderedAccent = _theme.AccentColor;
        _renderedIsDark = _theme.IsDarkTheme;
        _palette = BuildPalette(_theme);

        BuildScene(
            dipW,
            dipH,
            appliedLeaves,
            dipRects,
            resolvedTitle,
            mode,
            nextTargets);

        UpdatePlacementSilhouette(monitorPhysical, placementPreviewPhysical, scaleX, scaleY, animate: false);

        SetOpacityImmediate(BackdropScrim, 1.0);
        if (animate)
        {
            SetOpacityImmediate(RootHost, 0.0);
            if (!IsVisible)
            {
                Show();
            }

            EnsureMonitorPlacement(hwnd, monitorPhysical, showWindow: true, forceZOrder: true);
            AnimateOpacity(RootHost, 1.0, EntranceDuration, EasingMode.EaseOut);

            if (_activeHighlightScale is not null && _highlightVisible)
            {
                SetScaleImmediate(_activeHighlightScale, 0.976);
                AnimateScale(_activeHighlightScale, 1.0, GlideDuration, EasingMode.EaseOut);
            }
        }
        else
        {
            SetOpacityImmediate(RootHost, 1.0);
            if (!IsVisible)
            {
                Show();
            }

            EnsureMonitorPlacement(hwnd, monitorPhysical, showWindow: true, forceZOrder: true);
        }

        if (duration is { } d)
        {
            _hideTimer.Interval = d;
            _hideTimer.Start();
        }
    }

    private void EnsureMonitorPlacement(
        IntPtr hwnd,
        RegionRect monitorPhysical,
        bool showWindow,
        bool forceZOrder = false)
    {
        var boundsMatch = _hasRenderedMonitorBounds
                          && Math.Abs(_renderedMonitorBounds.X - monitorPhysical.X) < 0.5
                          && Math.Abs(_renderedMonitorBounds.Y - monitorPhysical.Y) < 0.5
                          && Math.Abs(_renderedMonitorBounds.Width - monitorPhysical.Width) < 0.5
                          && Math.Abs(_renderedMonitorBounds.Height - monitorPhysical.Height) < 0.5;

        if (boundsMatch && !showWindow && !forceZOrder)
        {
            return;
        }

        _renderedMonitorBounds = monitorPhysical;
        _hasRenderedMonitorBounds = true;

        var flags = NativeMethods.SWP_NOACTIVATE;
        if (boundsMatch)
        {
            flags |= NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE;
        }

        if (showWindow)
        {
            flags |= NativeMethods.SWP_SHOWWINDOW;
        }

        NativeMethods.SetWindowPos(
            hwnd,
            (IntPtr)NativeMethods.HWND_TOPMOST,
            (int)monitorPhysical.X,
            (int)monitorPhysical.Y,
            (int)monitorPhysical.Width,
            (int)monitorPhysical.Height,
            flags);
    }

    private static (List<RegionRect> AppliedLeaves, List<Rect> DipRects) ComputeLeafRects(
        RegionLayout layout,
        RegionRect monitorPhysical,
        int gapPx,
        double scaleX,
        double scaleY)
    {
        var rawLeaves = RegionGeometry.Flatten(
            layout,
            new RegionRect(0, 0, monitorPhysical.Width, monitorPhysical.Height));

        var dipRects = new List<Rect>(rawLeaves.Count);
        var appliedLeaves = new List<RegionRect>(rawLeaves.Count);
        for (var i = 0; i < rawLeaves.Count; i++)
        {
            var leaf = RegionGeometry.ApplyGap(rawLeaves[i], gapPx);
            appliedLeaves.Add(leaf);
            var boxW = Math.Max(0, (leaf.Width / scaleX) - (CardInsetDip * 2));
            var boxH = Math.Max(0, (leaf.Height / scaleY) - (CardInsetDip * 2));
            var boxX = (leaf.X / scaleX) + CardInsetDip;
            var boxY = (leaf.Y / scaleY) + CardInsetDip;
            dipRects.Add(new Rect(boxX, boxY, boxW, boxH));
        }

        return (appliedLeaves, dipRects);
    }

    /// <summary>
    /// Plays a crisp ~150ms zone landing contract + dissolve as the window snaps into <paramref name="zoneIndex"/>
    /// (or the active multi-zone span if spanning).
    /// </summary>
    public void PlaySnapLanding(int zoneIndex, bool animate = true)
    {
        _hideTimer.Stop();
        _closeCompleteTimer.Stop();

        if (!IsVisible || !animate || !_sceneBuilt || zoneIndex < 0 || zoneIndex >= _zoneVisuals.Count)
        {
            HideImmediate();
            return;
        }

        var token = ++_generation;
        _closingAnimationActive = true;

        SetOpacityImmediate(RootHost, 1.0);

        var fastFade = new Duration(TimeSpan.FromMilliseconds(80));
        AnimateOpacity(BackdropScrim, 0.0, fastFade, EasingMode.EaseOut);

        for (var i = 0; i < _zoneVisuals.Count; i++)
        {
            AnimateOpacity(_zoneVisuals[i].Root, 0.0, fastFade, EasingMode.EaseOut);
        }

        if (_captionCard is not null)
        {
            AnimateOpacity(_captionCard, 0.0, fastFade, EasingMode.EaseOut);
        }

        if (_activeHighlightFrame is not null
            && _activeHighlightScale is not null
            && _activeHighlightFill is not null
            && _activeHighlightStroke is not null)
        {
            Rect targetRect;
            if (_activeTargetIndices.Count > 1 && _activeTargetIndices.Contains(zoneIndex))
            {
                var rects = new List<Rect>(_activeTargetIndices.Count);
                foreach (var idx in _activeTargetIndices)
                {
                    if (idx >= 0 && idx < _zoneVisuals.Count)
                    {
                        rects.Add(_zoneVisuals[idx].DipRect);
                    }
                }

                targetRect = rects.Count > 0 ? UnionRects(rects) : _zoneVisuals[zoneIndex].DipRect;
            }
            else
            {
                targetRect = _zoneVisuals[zoneIndex].DipRect;
            }

            _activeHighlightFrame.CornerRadius = ResolveCardCornerRadius(targetRect);

            if (!_highlightVisible)
            {
                PositionElementImmediate(_activeHighlightFrame, targetRect);
                _highlightVisible = true;
            }
            else
            {
                GlideElementTo(_activeHighlightFrame, targetRect, new Duration(TimeSpan.FromMilliseconds(90)));
            }

            AnimateColor(_activeHighlightStroke, _palette.LandingFrameStroke, fastFade);
            AnimateColor(_activeHighlightFill, WindowsThemeService.WithAlpha(_palette.GlideFrameStroke, 0), LandingDuration);

            SetScaleImmediate(_activeHighlightScale, 1.012);
            AnimateScale(_activeHighlightScale, 0.992, LandingDuration, EasingMode.EaseOut);

            SetOpacityImmediate(_activeHighlightFrame, 1.0);
            AnimateOpacity(_activeHighlightFrame, 0.0, LandingDuration, EasingMode.EaseIn);
        }

        _closeCompleteTimer.Tag = token;
        _closeCompleteTimer.Interval = TimeSpan.FromMilliseconds(160);
        _closeCompleteTimer.Start();
    }

    public void HideOverlay(bool animate = false)
    {
        _hideTimer.Stop();
        _closeCompleteTimer.Stop();

        if (!IsVisible || !animate)
        {
            HideImmediate();
            return;
        }

        var token = ++_generation;
        _closingAnimationActive = true;
        AnimateOpacity(RootHost, 0.0, DismissDuration, EasingMode.EaseOut);

        _closeCompleteTimer.Tag = token;
        _closeCompleteTimer.Interval = TimeSpan.FromMilliseconds(110);
        _closeCompleteTimer.Start();
    }

    private void OnCloseCompleteTick(object? sender, EventArgs e)
    {
        _closeCompleteTimer.Stop();
        if (_closeCompleteTimer.Tag is int token && token == _generation)
        {
            HideImmediate();
        }
    }

    private void HideImmediate()
    {
        _generation++;
        _hideTimer.Stop();
        _closeCompleteTimer.Stop();
        _closingAnimationActive = false;
        _lastWasTimedFlash = false;

        SetOpacityImmediate(RootHost, 1.0);
        SetOpacityImmediate(BackdropScrim, 1.0);

        for (var i = 0; i < _zoneVisuals.Count; i++)
        {
            SetOpacityImmediate(_zoneVisuals[i].Root, 1.0);
        }

        if (_captionCard is not null)
        {
            SetOpacityImmediate(_captionCard, 1.0);
        }

        if (_activeHighlightFill is not null)
        {
            SetColorImmediate(_activeHighlightFill, _palette.GlideFrameFill);
        }

        if (_activeHighlightStroke is not null)
        {
            SetColorImmediate(_activeHighlightStroke, _palette.GlideFrameStroke);
        }

        if (_activeHighlightScale is not null)
        {
            SetScaleImmediate(_activeHighlightScale, 1.0);
        }

        if (IsVisible)
        {
            Hide();
        }
    }

    private bool CanReuseScene(
        string monitorKey,
        double dipW,
        double dipH,
        int gapPx,
        OverlayVisualMode mode,
        string bannerTitle,
        IReadOnlyList<Rect> dipRects)
    {
        if (!_sceneBuilt
            || ActiveMonitorKey != monitorKey
            || _renderedGapPx != gapPx
            || _renderedMode != mode
            || !string.Equals(_renderedTitle, bannerTitle, StringComparison.Ordinal)
            || _renderedAccent != _theme.AccentColor
            || _renderedIsDark != _theme.IsDarkTheme
            || _zoneVisuals.Count != dipRects.Count
            || Math.Abs(RootCanvas.Width - dipW) > 0.5
            || Math.Abs(RootCanvas.Height - dipH) > 0.5)
        {
            return false;
        }

        for (var i = 0; i < dipRects.Count; i++)
        {
            var existing = _zoneVisuals[i].DipRect;
            var next = dipRects[i];
            if (Math.Abs(existing.X - next.X) > 0.5
                || Math.Abs(existing.Y - next.Y) > 0.5
                || Math.Abs(existing.Width - next.Width) > 0.5
                || Math.Abs(existing.Height - next.Height) > 0.5)
            {
                return false;
            }
        }

        return true;
    }

    private void BuildScene(
        double dipW,
        double dipH,
        IReadOnlyList<RegionRect> appliedLeaves,
        IReadOnlyList<Rect> dipRects,
        string bannerTitle,
        OverlayVisualMode mode,
        HashSet<int> targetIndices)
    {
        RootCanvas.Children.Clear();
        _zoneVisuals.Clear();
        _activeTargetIndices.Clear();
        foreach (var idx in targetIndices)
        {
            _activeTargetIndices.Add(idx);
        }

        RootCanvas.Width = dipW;
        RootCanvas.Height = dipH;
        SetColorImmediate(_backdropBrush, ResolveBackdropColor(mode));

        var monoFont = ResolveMonoFont();

        for (var i = 0; i < dipRects.Count; i++)
        {
            var leaf = appliedLeaves[i];
            var rect = dipRects[i];
            var isTarget = _activeTargetIndices.Contains(i);

            var cardFill = new SolidColorBrush(ResolveCardFill(isTarget, mode));
            var cardStroke = new SolidColorBrush(ResolveCardStroke(isTarget, mode));
            var plaqueFill = new SolidColorBrush(ResolvePlaqueFill(isTarget, mode));
            var plaqueStroke = new SolidColorBrush(ResolvePlaqueStroke(isTarget, mode));
            var titleBrush = new SolidColorBrush(ResolveTitleColor(isTarget, mode));
            var dimsBrush = new SolidColorBrush(ResolveDimsColor(isTarget, mode));
            var dimsSeparatorBrush = new SolidColorBrush(ResolveDimsSeparatorColor(isTarget, mode));
            var aspectFill = new SolidColorBrush(ResolveAspectFill(isTarget, mode));
            var aspectStroke = new SolidColorBrush(ResolveAspectStroke(isTarget, mode));
            var aspectTextBrush = new SolidColorBrush(ResolveAspectTextColor(isTarget, mode));
            var initialScale = isTarget && mode != OverlayVisualMode.DragHover ? 1.05 : 1.0;
            var contentScale = new ScaleTransform(initialScale, initialScale);

            var cardBorder = new Border
            {
                Width = rect.Width,
                Height = rect.Height,
                CornerRadius = ResolveCardCornerRadius(rect),
                BorderThickness = ResolveCardBorderThickness(isTarget, mode),
                BorderBrush = cardStroke,
                Background = cardFill,
                Padding = new Thickness(8, 6, 8, 6),
                ClipToBounds = true,
                IsHitTestVisible = false,
            };

            var wPx = (int)Math.Round(leaf.Width);
            var hPx = (int)Math.Round(leaf.Height);
            var aspectLabel = DescribeZoneAspect(wPx, hPx);

            var isMicro = rect.Width < 116 || rect.Height < 58;
            if (isMicro)
            {
                if (rect.Width >= 36 && rect.Height >= 30)
                {
                    var microNumeral = new TextBlock
                    {
                        Text = $"{i + 1}",
                        FontFamily = TextFont,
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = titleBrush,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        IsHitTestVisible = false,
                    };
                    Typography.SetNumeralAlignment(microNumeral, FontNumeralAlignment.Tabular);

                    var microPlaque = new Border
                    {
                        CornerRadius = new CornerRadius(7),
                        BorderThickness = new Thickness(1.0),
                        Padding = new Thickness(8, 2, 8, 2),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Background = plaqueFill,
                        BorderBrush = plaqueStroke,
                        UseLayoutRounding = true,
                        SnapsToDevicePixels = true,
                        RenderTransformOrigin = new WpfPoint(0.5, 0.5),
                        RenderTransform = contentScale,
                        IsHitTestVisible = false,
                        Child = microNumeral,
                    };

                    cardBorder.Child = microPlaque;
                }
            }
            else
            {
                var isCompact = rect.Width < 176 || rect.Height < 96;
                var isVeryCompact = rect.Width < 136 || rect.Height < 78;

                var infoStack = new StackPanel
                {
                    Orientation = WpfOrientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                };

                var titleText = new TextBlock
                {
                    Text = $"Zone {i + 1}",
                    FontFamily = DisplayFont,
                    FontSize = isVeryCompact ? 14.5 : (isCompact ? 16.5 : 19.0),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = titleBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    IsHitTestVisible = false,
                };
                infoStack.Children.Add(titleText);

                if (rect.Height >= 80)
                {
                    var compactStack = rect.Width < 200;
                    var telemetryPanel = new StackPanel
                    {
                        Orientation = compactStack ? WpfOrientation.Vertical : WpfOrientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, isCompact ? 4 : 5, 0, 0),
                        IsHitTestVisible = false,
                    };

                    var dimensionsText = new TextBlock
                    {
                        FontFamily = TextFont,
                        FontSize = isVeryCompact ? 11.0 : (isCompact ? 11.5 : 12.0),
                        FontWeight = FontWeights.Normal,
                        Foreground = dimsBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        IsHitTestVisible = false,
                    };
                    Typography.SetNumeralAlignment(dimensionsText, FontNumeralAlignment.Tabular);
                    dimensionsText.Inlines.Add(new Run(wPx.ToString(CultureInfo.InvariantCulture)));
                    dimensionsText.Inlines.Add(new Run(" × ") { Foreground = dimsSeparatorBrush });
                    dimensionsText.Inlines.Add(new Run(hPx.ToString(CultureInfo.InvariantCulture)));
                    telemetryPanel.Children.Add(dimensionsText);

                    if (!string.IsNullOrEmpty(aspectLabel) && (!compactStack || rect.Height >= 114))
                    {
                        var aspectText = new TextBlock
                        {
                            Text = aspectLabel,
                            FontFamily = TextFont,
                            FontSize = isCompact ? 10.5 : 11.0,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = aspectTextBrush,
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            IsHitTestVisible = false,
                        };
                        Typography.SetNumeralAlignment(aspectText, FontNumeralAlignment.Tabular);

                        var aspectBadge = new Border
                        {
                            CornerRadius = new CornerRadius(isCompact ? 5 : 6),
                            BorderThickness = new Thickness(1.0),
                            Padding = isCompact
                                ? new Thickness(6, 1.5, 6, 1.5)
                                : new Thickness(7, 2, 7, 2),
                            Margin = compactStack
                                ? new Thickness(0, 4, 0, 0)
                                : new Thickness(isCompact ? 7 : 8, 0, 0, 0),
                            Background = aspectFill,
                            BorderBrush = aspectStroke,
                            UseLayoutRounding = true,
                            SnapsToDevicePixels = true,
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            IsHitTestVisible = false,
                            Child = aspectText,
                        };
                        telemetryPanel.Children.Add(aspectBadge);
                    }

                    infoStack.Children.Add(telemetryPanel);
                }

                var labelPlaque = new Border
                {
                    CornerRadius = new CornerRadius(isCompact ? 10 : 12),
                    BorderThickness = new Thickness(1.0),
                    Padding = isVeryCompact
                        ? new Thickness(10, 5, 10, 5)
                        : (isCompact
                            ? new Thickness(12, 7, 12, 7)
                            : new Thickness(16, 10, 16, 10)),
                    Background = plaqueFill,
                    BorderBrush = plaqueStroke,
                    UseLayoutRounding = true,
                    SnapsToDevicePixels = true,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    RenderTransformOrigin = new WpfPoint(0.5, 0.5),
                    RenderTransform = contentScale,
                    IsHitTestVisible = false,
                    Child = infoStack,
                };

                cardBorder.Child = labelPlaque;
            }

            Canvas.SetLeft(cardBorder, rect.X);
            Canvas.SetTop(cardBorder, rect.Y);
            RootCanvas.Children.Add(cardBorder);

            _zoneVisuals.Add(new ZoneCardVisual(
                cardBorder,
                rect,
                cardFill,
                cardStroke,
                plaqueFill,
                plaqueStroke,
                titleBrush,
                dimsBrush,
                dimsSeparatorBrush,
                aspectFill,
                aspectStroke,
                aspectTextBrush,
                contentScale));
        }

        // Gliding active-zone highlight frame layered above static zone cards and below top header bar
        _activeHighlightFill = new SolidColorBrush(_palette.GlideFrameFill);
        _activeHighlightStroke = new SolidColorBrush(_palette.GlideFrameStroke);
        _activeHighlightScale = new ScaleTransform(1.0, 1.0);

        _activeHighlightFrame = new Border
        {
            CornerRadius = new CornerRadius(CardCornerRadiusDip),
            BorderThickness = new Thickness(2.5),
            Background = _activeHighlightFill,
            BorderBrush = _activeHighlightStroke,
            RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            RenderTransform = _activeHighlightScale,
            IsHitTestVisible = false,
            Opacity = 0.0,
        };

        var highlightRects = CollectTargetRects(_activeTargetIndices, dipRects);
        if (highlightRects.Count > 0)
        {
            var unionRect = UnionRects(highlightRects);
            _activeHighlightFrame.CornerRadius = ResolveCardCornerRadius(unionRect);
            PositionElementImmediate(_activeHighlightFrame, unionRect);
            _activeHighlightFrame.Opacity = 1.0;
            _highlightVisible = true;
        }
        else
        {
            if (dipRects.Count > 0)
            {
                _activeHighlightFrame.CornerRadius = ResolveCardCornerRadius(dipRects[0]);
                PositionElementImmediate(_activeHighlightFrame, dipRects[0]);
            }

            _highlightVisible = false;
        }

        RootCanvas.Children.Add(_activeHighlightFrame);

        _placementSilhouetteFill = new SolidColorBrush(_palette.SilhouetteFill);
        _placementSilhouetteStroke = new SolidColorBrush(_palette.SilhouetteStroke);
        _placementSilhouetteFrame = new Border
        {
            CornerRadius = new CornerRadius(CardCornerRadiusDip),
            BorderThickness = new Thickness(2.0),
            Background = _placementSilhouetteFill,
            BorderBrush = _placementSilhouetteStroke,
            IsHitTestVisible = false,
            Opacity = 0.0,
        };
        RootCanvas.Children.Add(_placementSilhouetteFrame);

        // Top floating header bar matching RegionEditorWindow's TopToolbar (#F2141820, CornerRadius=12, 1px border, Top=18)
        if (!string.IsNullOrWhiteSpace(bannerTitle) && dipW >= 280 && dipH >= 180)
        {
            var (tagLabel, hintLabel) = ResolveHeaderLabels(mode, dipRects.Count);

            var bannerRow = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
            };

            _captionTagFillBrush = new SolidColorBrush(_palette.HeaderTagFill);
            _captionTagStrokeBrush = new SolidColorBrush(_palette.HeaderTagStroke);
            _captionTagTextBrush = new SolidColorBrush(_palette.HeaderTagText);

            var tagText = new TextBlock
            {
                Text = tagLabel,
                FontFamily = monoFont,
                FontSize = 11.0,
                FontWeight = FontWeights.SemiBold,
                Foreground = _captionTagTextBrush,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var tagBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1.0),
                Padding = new Thickness(8, 2, 8, 2),
                Background = _captionTagFillBrush,
                BorderBrush = _captionTagStrokeBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Child = tagText,
            };
            bannerRow.Children.Add(tagBadge);

            _captionTitleBrush = new SolidColorBrush(_palette.HeaderTitleText);
            var titleBlock = new TextBlock
            {
                Text = bannerTitle,
                FontSize = 16.0,
                FontWeight = FontWeights.SemiBold,
                Foreground = _captionTitleBrush,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            bannerRow.Children.Add(titleBlock);

            if (!string.IsNullOrEmpty(hintLabel) && dipW >= 640)
            {
                _captionHintBrush = new SolidColorBrush(_palette.HeaderHintText);
                var hintBlock = new TextBlock
                {
                    Text = $"  ·  {hintLabel}",
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = _captionHintBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                bannerRow.Children.Add(hintBlock);
            }

            _captionFillBrush = new SolidColorBrush(_palette.HeaderFill);
            _captionStrokeBrush = new SolidColorBrush(ResolveHeaderStroke(mode));

            _captionCard = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = _captionFillBrush,
                BorderBrush = _captionStrokeBrush,
                BorderThickness = new Thickness(1.0),
                Padding = new Thickness(14, 9, 16, 9),
                IsHitTestVisible = false,
                Child = bannerRow,
            };

            _captionCard.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            var cardW = _captionCard.DesiredSize.Width;
            var centeredLeft = Math.Max(16.0, (dipW - cardW) / 2.0);

            Canvas.SetLeft(_captionCard, centeredLeft);
            Canvas.SetTop(_captionCard, TopHeaderTopDip);
            RootCanvas.Children.Add(_captionCard);
        }

        _sceneBuilt = true;
        _lastPlacementPreviewPhysical = null;
    }

    private void UpdatePlacementSilhouette(
        RegionRect monitorPhysical,
        RegionRect? placementPreviewPhysical,
        double scaleX,
        double scaleY,
        bool animate)
    {
        if (_placementSilhouetteFrame is null)
        {
            return;
        }

        if (placementPreviewPhysical is not { } preview
            || preview.Width <= 0
            || preview.Height <= 0
            || _renderedMode != OverlayVisualMode.DragHover)
        {
            _lastPlacementPreviewPhysical = null;
            if (animate)
            {
                AnimateOpacity(_placementSilhouetteFrame, 0.0, DismissDuration, EasingMode.EaseOut);
            }
            else
            {
                SetOpacityImmediate(_placementSilhouetteFrame, 0.0);
            }

            return;
        }

        var dipRect = new Rect(
            (preview.X - monitorPhysical.X) / scaleX,
            (preview.Y - monitorPhysical.Y) / scaleY,
            Math.Max(1.0, preview.Width / scaleX),
            Math.Max(1.0, preview.Height / scaleY));

        _placementSilhouetteFrame.CornerRadius = ResolveCardCornerRadius(dipRect);
        if (!animate
            || _lastPlacementPreviewPhysical is null
            || _placementSilhouetteFrame.Opacity < 0.05)
        {
            PositionElementImmediate(_placementSilhouetteFrame, dipRect);
            SetOpacityImmediate(_placementSilhouetteFrame, 1.0);
        }
        else
        {
            GlideElementTo(_placementSilhouetteFrame, dipRect, GlideDuration);
            AnimateOpacity(_placementSilhouetteFrame, 1.0, EntranceDuration, EasingMode.EaseOut);
        }

        _lastPlacementPreviewPhysical = preview;
    }

    private void TransitionHighlightedZones(HashSet<int> nextTargets, bool animate, bool forceRefresh = false)
    {
        if (!forceRefresh && _activeTargetIndices.SetEquals(nextTargets))
        {
            return;
        }

        for (var i = 0; i < _zoneVisuals.Count; i++)
        {
            var wasTarget = _activeTargetIndices.Contains(i);
            var isNowTarget = nextTargets.Contains(i);
            if (forceRefresh || wasTarget != isNowTarget)
            {
                ApplyZoneCardState(_zoneVisuals[i], isTarget: isNowTarget, animate);
            }
        }

        _activeTargetIndices.Clear();
        foreach (var idx in nextTargets)
        {
            _activeTargetIndices.Add(idx);
        }

        if (_activeHighlightFrame is null || _activeHighlightScale is null)
        {
            return;
        }

        var highlightRects = new List<Rect>(_activeTargetIndices.Count);
        foreach (var idx in _activeTargetIndices)
        {
            if (idx >= 0 && idx < _zoneVisuals.Count)
            {
                highlightRects.Add(_zoneVisuals[idx].DipRect);
            }
        }

        if (highlightRects.Count > 0)
        {
            var unionRect = UnionRects(highlightRects);
            _activeHighlightFrame.CornerRadius = ResolveCardCornerRadius(unionRect);

            if (!animate)
            {
                PositionElementImmediate(_activeHighlightFrame, unionRect);
                SetScaleImmediate(_activeHighlightScale, 1.0);
                SetOpacityImmediate(_activeHighlightFrame, 1.0);
            }
            else if (!_highlightVisible)
            {
                PositionElementImmediate(_activeHighlightFrame, unionRect);
                SetScaleImmediate(_activeHighlightScale, 0.976);
                AnimateScale(_activeHighlightScale, 1.0, GlideDuration, EasingMode.EaseOut);
                AnimateOpacity(_activeHighlightFrame, 1.0, EntranceDuration, EasingMode.EaseOut);
            }
            else
            {
                GlideElementTo(_activeHighlightFrame, unionRect, GlideDuration);
                SetScaleImmediate(_activeHighlightScale, 0.99);
                AnimateScale(_activeHighlightScale, 1.0, GlideDuration, EasingMode.EaseOut);
                AnimateOpacity(_activeHighlightFrame, 1.0, EntranceDuration, EasingMode.EaseOut);
            }

            _highlightVisible = true;
        }
        else
        {
            if (animate)
            {
                AnimateOpacity(_activeHighlightFrame, 0.0, DismissDuration, EasingMode.EaseOut);
            }
            else
            {
                SetOpacityImmediate(_activeHighlightFrame, 0.0);
            }

            _highlightVisible = false;
        }
    }

    private void OnThemeChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(OnThemeChanged);
            return;
        }

        _renderedAccent = _theme.AccentColor;
        _renderedIsDark = _theme.IsDarkTheme;
        _palette = BuildPalette(_theme);

        if (!IsVisible || !_sceneBuilt || _closingAnimationActive)
        {
            return;
        }

        SetColorImmediate(_backdropBrush, ResolveBackdropColor(_renderedMode));

        for (var i = 0; i < _zoneVisuals.Count; i++)
        {
            ApplyZoneCardState(_zoneVisuals[i], isTarget: _activeTargetIndices.Contains(i), animate: false);
        }

        if (_activeHighlightFill is not null)
        {
            SetColorImmediate(_activeHighlightFill, _palette.GlideFrameFill);
        }

        if (_activeHighlightStroke is not null)
        {
            SetColorImmediate(_activeHighlightStroke, _palette.GlideFrameStroke);
        }

        if (_placementSilhouetteFill is not null)
        {
            SetColorImmediate(_placementSilhouetteFill, _palette.SilhouetteFill);
        }

        if (_placementSilhouetteStroke is not null)
        {
            SetColorImmediate(_placementSilhouetteStroke, _palette.SilhouetteStroke);
        }

        if (_captionFillBrush is not null)
        {
            SetColorImmediate(_captionFillBrush, _palette.HeaderFill);
        }

        if (_captionStrokeBrush is not null)
        {
            SetColorImmediate(_captionStrokeBrush, ResolveHeaderStroke(_renderedMode));
        }

        if (_captionTagFillBrush is not null)
        {
            SetColorImmediate(_captionTagFillBrush, _palette.HeaderTagFill);
        }

        if (_captionTagStrokeBrush is not null)
        {
            SetColorImmediate(_captionTagStrokeBrush, _palette.HeaderTagStroke);
        }

        if (_captionTagTextBrush is not null)
        {
            SetColorImmediate(_captionTagTextBrush, _palette.HeaderTagText);
        }

        if (_captionTitleBrush is not null)
        {
            SetColorImmediate(_captionTitleBrush, _palette.HeaderTitleText);
        }

        if (_captionHintBrush is not null)
        {
            SetColorImmediate(_captionHintBrush, _palette.HeaderHintText);
        }
    }

    private void ApplyZoneCardState(ZoneCardVisual visual, bool isTarget, bool animate)
    {
        if (_renderedMode != OverlayVisualMode.DragHover)
        {
            visual.Root.BorderThickness = ResolveCardBorderThickness(isTarget, _renderedMode);
        }

        var targetCardFill = ResolveCardFill(isTarget, _renderedMode);
        var targetCardStroke = ResolveCardStroke(isTarget, _renderedMode);
        var targetPlaqueFill = ResolvePlaqueFill(isTarget, _renderedMode);
        var targetPlaqueStroke = ResolvePlaqueStroke(isTarget, _renderedMode);
        var targetTitle = ResolveTitleColor(isTarget, _renderedMode);
        var targetDims = ResolveDimsColor(isTarget, _renderedMode);
        var targetDimsSep = ResolveDimsSeparatorColor(isTarget, _renderedMode);
        var targetAspectFill = ResolveAspectFill(isTarget, _renderedMode);
        var targetAspectStroke = ResolveAspectStroke(isTarget, _renderedMode);
        var targetAspectText = ResolveAspectTextColor(isTarget, _renderedMode);
        var targetScale = isTarget && _renderedMode != OverlayVisualMode.DragHover ? 1.05 : 1.0;

        if (!animate)
        {
            SetColorImmediate(visual.CardFill, targetCardFill);
            SetColorImmediate(visual.CardStroke, targetCardStroke);
            SetColorImmediate(visual.PlaqueFill, targetPlaqueFill);
            SetColorImmediate(visual.PlaqueStroke, targetPlaqueStroke);
            SetColorImmediate(visual.TitleBrush, targetTitle);
            SetColorImmediate(visual.DimsBrush, targetDims);
            SetColorImmediate(visual.DimsSeparatorBrush, targetDimsSep);
            SetColorImmediate(visual.AspectFill, targetAspectFill);
            SetColorImmediate(visual.AspectStroke, targetAspectStroke);
            SetColorImmediate(visual.AspectTextBrush, targetAspectText);
            SetScaleImmediate(visual.ContentScale, targetScale);
            return;
        }

        AnimateColor(visual.CardFill, targetCardFill, StateFadeDuration);
        AnimateColor(visual.CardStroke, targetCardStroke, StateFadeDuration);
        AnimateColor(visual.PlaqueFill, targetPlaqueFill, StateFadeDuration);
        AnimateColor(visual.PlaqueStroke, targetPlaqueStroke, StateFadeDuration);
        AnimateColor(visual.TitleBrush, targetTitle, StateFadeDuration);
        AnimateColor(visual.DimsBrush, targetDims, StateFadeDuration);
        AnimateColor(visual.DimsSeparatorBrush, targetDimsSep, StateFadeDuration);
        AnimateColor(visual.AspectFill, targetAspectFill, StateFadeDuration);
        AnimateColor(visual.AspectStroke, targetAspectStroke, StateFadeDuration);
        AnimateColor(visual.AspectTextBrush, targetAspectText, StateFadeDuration);
        AnimateScale(visual.ContentScale, targetScale, StateFadeDuration, EasingMode.EaseOut);
    }

    private MediaColor ResolveBackdropColor(OverlayVisualMode mode) =>
        mode switch
        {
            OverlayVisualMode.Flash => _palette.BackdropFlash,
            OverlayVisualMode.Preview => _palette.BackdropPreview,
            OverlayVisualMode.DragHover => _palette.BackdropDragHover,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

    private static Thickness ResolveCardBorderThickness(bool isTarget, OverlayVisualMode mode)
    {
        if (mode == OverlayVisualMode.DragHover)
        {
            return new Thickness(1.5);
        }

        if (isTarget)
        {
            return new Thickness(2.5);
        }

        return mode switch
        {
            OverlayVisualMode.Flash => new Thickness(1.75),
            OverlayVisualMode.Preview => new Thickness(1.75),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveCardFill(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return mode == OverlayVisualMode.DragHover
                ? _palette.CardActiveDragFill
                : _palette.CardActiveFill;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.CardFlashFill,
            OverlayVisualMode.Preview => _palette.CardPreviewFill,
            OverlayVisualMode.DragHover => _palette.CardIdleDragFill,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveCardStroke(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.CardActiveStroke;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.CardFlashStroke,
            OverlayVisualMode.Preview => _palette.CardPreviewStroke,
            OverlayVisualMode.DragHover => _palette.CardIdleStroke,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolvePlaqueFill(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.PlaqueActiveFill;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.PlaqueFlashFill,
            OverlayVisualMode.Preview => _palette.PlaquePreviewFill,
            OverlayVisualMode.DragHover => _palette.PlaqueIdleFill,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolvePlaqueStroke(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.PlaqueActiveStroke;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.PlaqueFlashStroke,
            OverlayVisualMode.Preview => _palette.PlaquePreviewStroke,
            OverlayVisualMode.DragHover => _palette.PlaqueIdleStroke,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveTitleColor(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.TitleActiveText;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.TitleFlashText,
            OverlayVisualMode.Preview => _palette.TitleFlashText,
            OverlayVisualMode.DragHover => _palette.TitleIdleText,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveDimsColor(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.DimsActiveText;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.DimsFlashText,
            OverlayVisualMode.Preview => _palette.DimsFlashText,
            OverlayVisualMode.DragHover => _palette.DimsIdleText,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveDimsSeparatorColor(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.DimsSepActiveText;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.DimsSepFlashText,
            OverlayVisualMode.Preview => _palette.DimsSepFlashText,
            OverlayVisualMode.DragHover => _palette.DimsSepIdleText,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveAspectFill(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.AspectActiveFill;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.AspectFlashFill,
            OverlayVisualMode.Preview => _palette.AspectPreviewFill,
            OverlayVisualMode.DragHover => _palette.AspectIdleFill,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveAspectStroke(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.AspectActiveStroke;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.AspectFlashStroke,
            OverlayVisualMode.Preview => _palette.AspectPreviewStroke,
            OverlayVisualMode.DragHover => _palette.AspectIdleStroke,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveAspectTextColor(bool isTarget, OverlayVisualMode mode)
    {
        if (isTarget)
        {
            return _palette.AspectActiveText;
        }

        return mode switch
        {
            OverlayVisualMode.Flash => _palette.AspectFlashText,
            OverlayVisualMode.Preview => _palette.AspectPreviewText,
            OverlayVisualMode.DragHover => _palette.AspectIdleText,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    private MediaColor ResolveHeaderStroke(OverlayVisualMode mode) =>
        mode switch
        {
            OverlayVisualMode.Flash => _palette.HeaderLineStroke,
            OverlayVisualMode.Preview => _palette.HeaderAccentStroke,
            OverlayVisualMode.DragHover => _palette.HeaderAccentStroke,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

    private static (string TagLabel, string HintLabel) ResolveHeaderLabels(OverlayVisualMode mode, int zoneCount) =>
        mode switch
        {
            OverlayVisualMode.Flash => ("Zones", $"{zoneCount} {(zoneCount == 1 ? "zone" : "zones")}"),
            OverlayVisualMode.Preview => ("Preview", "Click preset to apply"),
            OverlayVisualMode.DragHover => ("Drag snap", "Release to snap window"),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

    private static CornerRadius ResolveCardCornerRadius(Rect rect)
    {
        var minEdge = Math.Min(rect.Width, rect.Height);
        var radius = minEdge < 36.0
            ? Math.Max(4.0, Math.Round(minEdge / 3.0, 1))
            : CardCornerRadiusDip;
        return new CornerRadius(radius);
    }

    private static HashSet<int> NormalizeTargetIndices(
        int highlightedZoneIndex,
        IReadOnlyList<int>? highlightedZoneIndices,
        int leafCount)
    {
        var set = new HashSet<int>();
        if (highlightedZoneIndices is { Count: > 0 })
        {
            for (var i = 0; i < highlightedZoneIndices.Count; i++)
            {
                var idx = highlightedZoneIndices[i];
                if (idx >= 0 && idx < leafCount)
                {
                    set.Add(idx);
                }
            }
        }
        else if (highlightedZoneIndex >= 0 && highlightedZoneIndex < leafCount)
        {
            set.Add(highlightedZoneIndex);
        }

        return set;
    }

    private static List<Rect> CollectTargetRects(HashSet<int> targetIndices, IReadOnlyList<Rect> dipRects)
    {
        var rects = new List<Rect>(targetIndices.Count);
        foreach (var idx in targetIndices)
        {
            if (idx >= 0 && idx < dipRects.Count)
            {
                rects.Add(dipRects[idx]);
            }
        }

        return rects;
    }

    private static string ResolveBannerTitle(RegionLayout layout, string? caption)
    {
        var fallbackName = string.IsNullOrWhiteSpace(layout.Name) ? "My Layout" : layout.Name!;
        if (string.IsNullOrWhiteSpace(caption))
        {
            return fallbackName;
        }

        var trimmed = caption.Trim();
        foreach (var prefix in new[] { "Layout:", "Preview:", "Latch ·", "Hold Shift + release to Latch ·", "Shift + Drag ·" })
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var rest = trimmed[prefix.Length..].Trim();
                return string.IsNullOrEmpty(rest) ? fallbackName : rest;
            }
        }

        return trimmed;
    }

    /// <summary>
    /// Exact aspect label logic matching RegionEditorWindow.DescribeAspect.
    /// </summary>
    private static string DescribeZoneAspect(int width, int height)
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
            return $"{closest.Width}:{closest.Height}";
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

    private static WpfFontFamily ResolveMonoFont() => MonoFont;

    private static Rect UnionRects(IReadOnlyList<Rect> rects)
    {
        if (rects.Count == 0)
        {
            return default;
        }

        var minX = rects[0].X;
        var minY = rects[0].Y;
        var maxR = rects[0].Right;
        var maxB = rects[0].Bottom;
        for (var i = 1; i < rects.Count; i++)
        {
            var r = rects[i];
            minX = Math.Min(minX, r.X);
            minY = Math.Min(minY, r.Y);
            maxR = Math.Max(maxR, r.Right);
            maxB = Math.Max(maxB, r.Bottom);
        }

        return new Rect(minX, minY, maxR - minX, maxB - minY);
    }

    private static void PositionElementImmediate(FrameworkElement element, Rect rect)
    {
        element.BeginAnimation(Canvas.LeftProperty, null);
        element.BeginAnimation(Canvas.TopProperty, null);
        element.BeginAnimation(WidthProperty, null);
        element.BeginAnimation(HeightProperty, null);

        Canvas.SetLeft(element, rect.X);
        Canvas.SetTop(element, rect.Y);
        element.Width = rect.Width;
        element.Height = rect.Height;
    }

    private static void GlideElementTo(FrameworkElement element, Rect rect, Duration duration)
    {
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };

        element.BeginAnimation(
            Canvas.LeftProperty,
            new DoubleAnimation(rect.X, duration) { EasingFunction = ease });
        element.BeginAnimation(
            Canvas.TopProperty,
            new DoubleAnimation(rect.Y, duration) { EasingFunction = ease });
        element.BeginAnimation(
            WidthProperty,
            new DoubleAnimation(rect.Width, duration) { EasingFunction = ease });
        element.BeginAnimation(
            HeightProperty,
            new DoubleAnimation(rect.Height, duration) { EasingFunction = ease });
    }

    private static void SetOpacityImmediate(UIElement element, double opacity)
    {
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = opacity;
    }

    private static void AnimateOpacity(UIElement element, double to, Duration duration, EasingMode easingMode)
    {
        var anim = new DoubleAnimation(to, duration)
        {
            EasingFunction = new CubicEase { EasingMode = easingMode },
        };
        element.BeginAnimation(OpacityProperty, anim);
    }

    private static void SetScaleImmediate(ScaleTransform scale, double value)
    {
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = value;
        scale.ScaleY = value;
    }

    private static void AnimateScale(ScaleTransform scale, double to, Duration duration, EasingMode easingMode)
    {
        var ease = new CubicEase { EasingMode = easingMode };
        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(to, duration) { EasingFunction = ease });
        scale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(to, duration) { EasingFunction = ease });
    }

    private static void SetColorImmediate(SolidColorBrush brush, MediaColor color)
    {
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        brush.Color = color;
    }

    private static void AnimateColor(SolidColorBrush brush, MediaColor to, Duration duration)
    {
        var anim = new ColorAnimation(to, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
    }

    /// <summary>
    /// Palette directly aligned with RegionEditorWindow ("Edit Zones"):
    /// #B8090D12 dark translucent scrim, #0F172A / #141E30 / AccentDark translucent glass cards,
    /// #475569 slate &amp; AccentLight borders, #F8FAFC / #CBD5E1 / #94A3B8 typography, and #F2141820 top bar.
    /// </summary>
    private static OverlayPalette BuildPalette(WindowsThemeService theme)
    {
        var accentBright = theme.AccentLightColor;
        var accentDark = theme.AccentDarkColor;

        return new OverlayPalette(
            BackdropFlash: MediaColor.FromArgb(184, 9, 13, 18),
            BackdropPreview: MediaColor.FromArgb(176, 9, 13, 18),
            BackdropDragHover: MediaColor.FromArgb(132, 9, 13, 18),
            CardFlashFill: MediaColor.FromArgb(46, 20, 30, 48),
            CardPreviewFill: WindowsThemeService.WithAlpha(accentDark, 56),
            CardIdleDragFill: MediaColor.FromArgb(68, 15, 23, 42),
            CardActiveFill: WindowsThemeService.WithAlpha(accentDark, 78),
            CardActiveDragFill: WindowsThemeService.WithAlpha(accentDark, 98),
            CardFlashStroke: WindowsThemeService.WithAlpha(accentBright, 160),
            CardPreviewStroke: WindowsThemeService.WithAlpha(accentBright, 185),
            CardIdleStroke: MediaColor.FromArgb(135, 71, 85, 105),
            CardActiveStroke: accentBright,
            PlaqueIdleFill: MediaColor.FromArgb(196, 15, 19, 28),
            PlaqueFlashFill: MediaColor.FromArgb(204, 15, 19, 28),
            PlaquePreviewFill: MediaColor.FromArgb(208, 15, 19, 28),
            PlaqueActiveFill: MediaColor.FromArgb(218, 15, 20, 30),
            PlaqueIdleStroke: MediaColor.FromArgb(38, 255, 255, 255),
            PlaqueFlashStroke: MediaColor.FromArgb(50, 255, 255, 255),
            PlaquePreviewStroke: WindowsThemeService.WithAlpha(accentBright, 95),
            PlaqueActiveStroke: WindowsThemeService.WithAlpha(accentBright, 155),
            TitleActiveText: MediaColor.FromArgb(255, 248, 250, 252),
            TitleFlashText: MediaColor.FromArgb(245, 241, 245, 249),
            TitleIdleText: MediaColor.FromArgb(218, 226, 232, 240),
            DimsActiveText: MediaColor.FromArgb(192, 226, 232, 240),
            DimsFlashText: MediaColor.FromArgb(178, 203, 213, 225),
            DimsIdleText: MediaColor.FromArgb(168, 186, 199, 214),
            DimsSepActiveText: MediaColor.FromArgb(126, 148, 163, 184),
            DimsSepFlashText: MediaColor.FromArgb(115, 148, 163, 184),
            DimsSepIdleText: MediaColor.FromArgb(100, 148, 163, 184),
            AspectIdleFill: MediaColor.FromArgb(24, 255, 255, 255),
            AspectFlashFill: MediaColor.FromArgb(28, 255, 255, 255),
            AspectPreviewFill: WindowsThemeService.WithAlpha(accentDark, 90),
            AspectActiveFill: WindowsThemeService.WithAlpha(accentDark, 140),
            AspectIdleStroke: MediaColor.FromArgb(46, 255, 255, 255),
            AspectFlashStroke: MediaColor.FromArgb(54, 255, 255, 255),
            AspectPreviewStroke: WindowsThemeService.WithAlpha(accentBright, 105),
            AspectActiveStroke: WindowsThemeService.WithAlpha(accentBright, 150),
            AspectIdleText: MediaColor.FromArgb(210, 203, 213, 225),
            AspectFlashText: MediaColor.FromArgb(228, 218, 226, 236),
            AspectPreviewText: MediaColor.FromArgb(238, 226, 232, 240),
            AspectActiveText: MediaColor.FromArgb(255, 248, 250, 252),
            GlideFrameFill: WindowsThemeService.WithAlpha(accentDark, 28),
            GlideFrameStroke: accentBright,
            SilhouetteFill: WindowsThemeService.WithAlpha(accentBright, 36),
            SilhouetteStroke: WindowsThemeService.WithAlpha(Colors.White, 200),
            LandingFrameStroke: Colors.White,
            HeaderFill: MediaColor.FromArgb(242, 20, 24, 32),
            HeaderLineStroke: MediaColor.FromRgb(50, 50, 54),
            HeaderAccentStroke: WindowsThemeService.WithAlpha(accentBright, 115),
            HeaderTagFill: WindowsThemeService.WithAlpha(accentDark, 150),
            HeaderTagStroke: WindowsThemeService.WithAlpha(accentBright, 130),
            HeaderTagText: accentBright,
            HeaderTitleText: MediaColor.FromRgb(248, 250, 252),
            HeaderHintText: MediaColor.FromRgb(148, 163, 184));
    }

    private readonly record struct OverlayPalette(
        MediaColor BackdropFlash,
        MediaColor BackdropPreview,
        MediaColor BackdropDragHover,
        MediaColor CardFlashFill,
        MediaColor CardPreviewFill,
        MediaColor CardIdleDragFill,
        MediaColor CardActiveFill,
        MediaColor CardActiveDragFill,
        MediaColor CardFlashStroke,
        MediaColor CardPreviewStroke,
        MediaColor CardIdleStroke,
        MediaColor CardActiveStroke,
        MediaColor PlaqueIdleFill,
        MediaColor PlaqueFlashFill,
        MediaColor PlaquePreviewFill,
        MediaColor PlaqueActiveFill,
        MediaColor PlaqueIdleStroke,
        MediaColor PlaqueFlashStroke,
        MediaColor PlaquePreviewStroke,
        MediaColor PlaqueActiveStroke,
        MediaColor TitleActiveText,
        MediaColor TitleFlashText,
        MediaColor TitleIdleText,
        MediaColor DimsActiveText,
        MediaColor DimsFlashText,
        MediaColor DimsIdleText,
        MediaColor DimsSepActiveText,
        MediaColor DimsSepFlashText,
        MediaColor DimsSepIdleText,
        MediaColor AspectIdleFill,
        MediaColor AspectFlashFill,
        MediaColor AspectPreviewFill,
        MediaColor AspectActiveFill,
        MediaColor AspectIdleStroke,
        MediaColor AspectFlashStroke,
        MediaColor AspectPreviewStroke,
        MediaColor AspectActiveStroke,
        MediaColor AspectIdleText,
        MediaColor AspectFlashText,
        MediaColor AspectPreviewText,
        MediaColor AspectActiveText,
        MediaColor GlideFrameFill,
        MediaColor GlideFrameStroke,
        MediaColor SilhouetteFill,
        MediaColor SilhouetteStroke,
        MediaColor LandingFrameStroke,
        MediaColor HeaderFill,
        MediaColor HeaderLineStroke,
        MediaColor HeaderAccentStroke,
        MediaColor HeaderTagFill,
        MediaColor HeaderTagStroke,
        MediaColor HeaderTagText,
        MediaColor HeaderTitleText,
        MediaColor HeaderHintText);

    private sealed record ZoneCardVisual(
        Border Root,
        Rect DipRect,
        SolidColorBrush CardFill,
        SolidColorBrush CardStroke,
        SolidColorBrush PlaqueFill,
        SolidColorBrush PlaqueStroke,
        SolidColorBrush TitleBrush,
        SolidColorBrush DimsBrush,
        SolidColorBrush DimsSeparatorBrush,
        SolidColorBrush AspectFill,
        SolidColorBrush AspectStroke,
        SolidColorBrush AspectTextBrush,
        ScaleTransform ContentScale);
}
