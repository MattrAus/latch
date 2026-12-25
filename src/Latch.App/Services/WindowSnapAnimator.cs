using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.Core.Regions;
using WpfApplication = System.Windows.Application;

namespace Latch.App.Services;

/// <summary>
/// Out-of-process window geometry interpolator. No injection; same class of Win32 window management as FancyZones.
/// Drives ~135ms quartic ease-out frames via SWP_ASYNCWINDOWPOS on the UI thread,
/// finishing with an authoritative DWM-compensated synchronous SetWindowPos frame.
/// </summary>
public sealed class WindowSnapAnimator : IDisposable
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMilliseconds(135);

    private const uint IntermediateSwpFlags =
        NativeMethods.SWP_NOZORDER
        | NativeMethods.SWP_NOACTIVATE
        | NativeMethods.SWP_NOOWNERZORDER
        | NativeMethods.SWP_ASYNCWINDOWPOS;

    private const uint AuthoritativeSwpFlags =
        NativeMethods.SWP_NOZORDER
        | NativeMethods.SWP_NOACTIVATE
        | NativeMethods.SWP_FRAMECHANGED;

    private const double MinTickSpacingMs = 2.5;

    private readonly ConfigService _config;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<IntPtr, ActiveSnapAnimation> _active = [];
    private bool _renderingHooked;
    private bool _inStep;
    private bool _disposed;

    public WindowSnapAnimator(ConfigService config)
    {
        _config = config;
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(8),
        };
        _timer.Tick += OnTimerTick;
    }

    /// <summary>
    /// True when both Latch config and Windows accessibility (SPI_GETCLIENTAREAANIMATION) allow motion.
    /// </summary>
    public bool AreAnimationsEnabled() =>
        _config.General.AnimateWindowSnap && NativeMethods.AreClientAreaAnimationsEnabled();

    public void Handle(WindowLifecycleEvent evt)
    {
        switch (evt.Kind)
        {
            case WindowLifecycleKind.MoveSizeStart:
            case WindowLifecycleKind.Destroyed:
            case WindowLifecycleKind.Hidden:
            case WindowLifecycleKind.Maximized:
                Cancel(evt.Hwnd);
                break;
            case WindowLifecycleKind.Shown:
            case WindowLifecycleKind.Foreground:
            case WindowLifecycleKind.MoveSizeEnd:
                break;
        }
    }

    public void Cancel(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        var removed = _active.Remove(hwnd) | _active.Remove(root);
        if (removed && _active.Count == 0)
        {
            StopLoop();
        }
    }

    public void CancelAll()
    {
        _active.Clear();
        StopLoop();
    }

    public bool TryGetActiveTarget(IntPtr hwnd, out RegionRect visibleTarget)
    {
        visibleTarget = default;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var root = WindowPlacement.GetRoot(hwnd);
        if (_active.TryGetValue(root, out var anim) || _active.TryGetValue(hwnd, out anim))
        {
            visibleTarget = anim.VisibleTarget;
            return true;
        }

        return false;
    }

    public bool Place(IntPtr hwnd, RegionRect visibleTarget, bool animate = true)
    {
        if (_disposed || hwnd == IntPtr.Zero || visibleTarget.Width <= 0 || visibleTarget.Height <= 0)
        {
            return false;
        }

        var dispatcher = WpfApplication.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            return dispatcher.Invoke(() => PlaceOnUiThread(hwnd, visibleTarget, animate));
        }

        return PlaceOnUiThread(hwnd, visibleTarget, animate);
    }

    private bool PlaceOnUiThread(IntPtr hwnd, RegionRect visibleTarget, bool animate)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        if (!NativeMethods.IsWindow(hwnd))
        {
            Cancel(hwnd);
            return false;
        }

        _active.Remove(hwnd, out var previousAnim);

        var wasIconic = NativeMethods.IsIconic(hwnd);
        var wasZoomed = !wasIconic && NativeMethods.IsZoomed(hwnd);

        RegionRect? preRestoreVisible = null;
        if (wasZoomed && WindowPlacement.TryGetVisibleBounds(hwnd, out var zoomedBounds))
        {
            preRestoreVisible = zoomedBounds;
        }

        if (wasIconic || wasZoomed)
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        var style = NativeMethods.GetWindowStyle(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_MAXIMIZE) != 0)
        {
            NativeMethods.SetWindowStyle(hwnd, NativeMethods.GWL_STYLE, style & ~NativeMethods.WS_MAXIMIZE);
        }

        if (!animate || wasIconic || !AreAnimationsEnabled())
        {
            if (_active.Count == 0)
            {
                StopLoop();
            }

            return ApplyAuthoritativePlacement(hwnd, visibleTarget);
        }

        if (!WindowPlacement.TryGetOuterRectForVisibleBounds(hwnd, visibleTarget, out var targetOuter))
        {
            targetOuter = visibleTarget;
        }

        RegionRect startOuter;
        if (wasZoomed && preRestoreVisible is { } zoomedVisible)
        {
            // Seed from the maximized on-screen bounds (compensated with the restored window's DWM shadow padding)
            // so restoring never flashes the old pre-maximize normal rect.
            if (!WindowPlacement.TryGetOuterRectForVisibleBounds(hwnd, zoomedVisible, out startOuter))
            {
                startOuter = zoomedVisible;
            }
        }
        else if (WindowPlacement.TryGetOuterRect(hwnd, out var currentOuter))
        {
            startOuter = currentOuter;
        }
        else if (previousAnim is not null)
        {
            startOuter = previousAnim.CurrentInterpolatedOuter;
        }
        else
        {
            if (_active.Count == 0)
            {
                StopLoop();
            }

            return ApplyAuthoritativePlacement(hwnd, visibleTarget);
        }

        if (!SnapMotionMath.ShouldAnimate(startOuter, targetOuter))
        {
            if (_active.Count == 0)
            {
                StopLoop();
            }

            return ApplyAuthoritativePlacement(hwnd, visibleTarget);
        }

        var initialPixel = SnapMotionMath.ToPixelRect(startOuter);
        if (wasZoomed)
        {
            // Immediately pin to the restored full-monitor starting frame before DWM composites
            // the stale rcNormalPosition from SW_RESTORE.
            NativeMethods.SetWindowPos(
                hwnd,
                IntPtr.Zero,
                initialPixel.X,
                initialPixel.Y,
                initialPixel.Width,
                initialPixel.Height,
                IntermediateSwpFlags);
        }

        var now = Stopwatch.GetTimestamp();
        _active[hwnd] = new ActiveSnapAnimation
        {
            Hwnd = hwnd,
            StartOuter = startOuter,
            CurrentInterpolatedOuter = startOuter,
            TargetOuter = targetOuter,
            VisibleTarget = visibleTarget,
            StartTimestamp = now,
            LastStepTimestamp = 0,
            DurationMs = DefaultDuration.TotalMilliseconds,
            SawMouseReleased = !NativeMethods.IsKeyDown(NativeMethods.VK_LBUTTON),
            LastAppliedRect = initialPixel,
        };

        EnsureLoopRunning();
        return true;
    }

    public static bool ApplyAuthoritativePlacement(IntPtr hwnd, RegionRect visibleTarget)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        if (!WindowPlacement.TryGetOuterRectForVisibleBounds(hwnd, visibleTarget, out var outer))
        {
            outer = visibleTarget;
        }

        return NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            (int)Math.Round(outer.X),
            (int)Math.Round(outer.Y),
            (int)Math.Round(outer.Width),
            (int)Math.Round(outer.Height),
            AuthoritativeSwpFlags);
    }

    private void OnTimerTick(object? sender, EventArgs e) => StepAnimations();

    private void OnRendering(object? sender, EventArgs e) => StepAnimations();

    private void StepAnimations()
    {
        // Guard against synchronous re-entrancy: calling SetWindowPos on Latch's own MainWindow
        // dispatches WM_SIZE -> HwndTarget.OnResize -> MediaContext.Resize -> CompositionTarget.Rendering
        // synchronously on this UI thread while StepAnimations is mid-iteration.
        if (_inStep || _disposed)
        {
            return;
        }

        if (_active.Count == 0)
        {
            StopLoop();
            return;
        }

        _inStep = true;
        try
        {
            // Snapshot keys into a local array so mutations to _active (from completion,
            // cancellation, or synchronous WndProc callbacks) never invalidate iteration.
            var keys = new IntPtr[_active.Count];
            _active.Keys.CopyTo(keys, 0);

            var now = Stopwatch.GetTimestamp();
            for (var i = 0; i < keys.Length; i++)
            {
                var hwnd = keys[i];
                if (!_active.TryGetValue(hwnd, out var anim))
                {
                    continue;
                }

                if (!NativeMethods.IsWindow(hwnd)
                    || !NativeMethods.IsWindowVisible(hwnd)
                    || NativeMethods.IsIconic(hwnd))
                {
                    _active.Remove(hwnd);
                    continue;
                }

                if (IsUserGrabbingWindow(anim))
                {
                    _active.Remove(hwnd);
                    continue;
                }

                var elapsedMs = Stopwatch.GetElapsedTime(anim.StartTimestamp, now).TotalMilliseconds;
                var rawT = SnapMotionMath.NormalizeProgress(elapsedMs, anim.DurationMs);

                if (rawT >= 1.0)
                {
                    _active.Remove(hwnd);
                    ApplyAuthoritativePlacement(hwnd, anim.VisibleTarget);
                    continue;
                }

                if (anim.LastStepTimestamp != 0
                    && Stopwatch.GetElapsedTime(anim.LastStepTimestamp, now).TotalMilliseconds < MinTickSpacingMs)
                {
                    continue;
                }

                anim.LastStepTimestamp = now;
                var interpolated = SnapMotionMath.InterpolateRect(anim.StartOuter, anim.TargetOuter, rawT);
                anim.CurrentInterpolatedOuter = interpolated;

                var pixel = SnapMotionMath.ToPixelRect(interpolated);
                if (pixel == anim.LastAppliedRect)
                {
                    continue;
                }

                anim.LastAppliedRect = pixel;
                if (!NativeMethods.SetWindowPos(
                        hwnd,
                        IntPtr.Zero,
                        pixel.X,
                        pixel.Y,
                        pixel.Width,
                        pixel.Height,
                        IntermediateSwpFlags))
                {
                    // Target may be elevated / inaccessible; stop retrying intermediate ticks.
                    if (_active.TryGetValue(hwnd, out var current) && ReferenceEquals(current, anim))
                    {
                        _active.Remove(hwnd);
                    }
                }
            }

            if (_active.Count == 0)
            {
                StopLoop();
            }
        }
        finally
        {
            _inStep = false;
        }
    }

    private static bool IsUserGrabbingWindow(ActiveSnapAnimation anim)
    {
        var leftDown = NativeMethods.IsKeyDown(NativeMethods.VK_LBUTTON);
        if (!anim.SawMouseReleased)
        {
            if (!leftDown)
            {
                anim.SawMouseReleased = true;
            }

            return false;
        }

        if (!leftDown || !NativeMethods.GetCursorPos(out var pt))
        {
            return false;
        }

        var hitRoot = WindowPlacement.GetRoot(NativeMethods.WindowFromPoint(pt));
        if (hitRoot != anim.Hwnd || !NativeMethods.GetWindowRect(anim.Hwnd, out var rect))
        {
            return false;
        }

        // Detect presses in the non-client caption strip or outer resize borders before MOVESIZESTART fires.
        var captionBand = Math.Max(44, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYCAPTION)
                                       + NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSIZEFRAME)
                                       + 12);
        var borderBand = Math.Max(10, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSIZEFRAME) + 4);

        var inCaption = pt.Y >= rect.Top && pt.Y <= rect.Top + captionBand;
        var nearBorder = pt.X <= rect.Left + borderBand
                         || pt.X >= rect.Right - borderBand
                         || pt.Y >= rect.Bottom - borderBand;
        return inCaption || nearBorder;
    }

    private void EnsureLoopRunning()
    {
        if (!_renderingHooked)
        {
            CompositionTarget.Rendering += OnRendering;
            _renderingHooked = true;
        }

        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private void StopLoop()
    {
        if (_renderingHooked)
        {
            CompositionTarget.Rendering -= OnRendering;
            _renderingHooked = false;
        }

        if (_timer.IsEnabled)
        {
            _timer.Stop();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        CancelAll();
        _timer.Tick -= OnTimerTick;
    }

    private sealed class ActiveSnapAnimation
    {
        public required IntPtr Hwnd { get; init; }

        public required RegionRect StartOuter { get; init; }

        public required RegionRect CurrentInterpolatedOuter { get; set; }

        public required RegionRect TargetOuter { get; init; }

        public required RegionRect VisibleTarget { get; init; }

        public required long StartTimestamp { get; init; }

        public required long LastStepTimestamp { get; set; }

        public required double DurationMs { get; init; }

        public required bool SawMouseReleased { get; set; }

        public required PixelRect LastAppliedRect { get; set; }
    }
}
