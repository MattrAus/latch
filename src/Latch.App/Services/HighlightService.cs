using Latch.App.Native;
using Latch.App.Overlay;
using Latch.Core.Layout;
using Latch.Core.Regions;

namespace Latch.App.Services;

public sealed class HighlightService(
    MonitorService monitors,
    LayoutSession layouts,
    ConfigService config,
    WindowsThemeService theme) : IDisposable
{
    private readonly List<HighlightOverlayWindow> _windows = [];
    private HighlightOverlayWindow? _hoverWindow;
    private HighlightOverlayWindow? _previewWindow;
    private string? _lastHoverKey;
    private string _lastHoverSpanKey = string.Empty;
    private string? _previewMonitorKey;
    private string? _previewLayoutName;

    private bool AreAnimationsEnabled =>
        config.General.AnimateWindowSnap && NativeMethods.AreClientAreaAnimationsEnabled();

    public void FlashMonitor(string? monitorKey = null, TimeSpan? duration = null, string? captionOverride = null)
    {
        ClearPresetPreview(animate: false);

        var targets = monitors.GetMonitors();
        if (monitorKey is not null)
        {
            targets = targets.Where(m => m.Key == monitorKey).ToList();
        }
        else
        {
            var cursor = monitors.FromCursor();
            if (cursor is not null)
            {
                targets = [cursor];
            }
        }

        var flashFor = duration ?? TimeSpan.FromMilliseconds(1250);
        var animate = AreAnimationsEnabled;
        foreach (var monitor in targets)
        {
            var layout = layouts.GetActive(monitor.Key, monitor.WorkArea);
            var caption = captionOverride ?? $"Layout: {layout.Name ?? "Layout"}";
            var window = AcquireWindow(monitor.Key);
            window.ShowLayout(
                monitor.Key,
                monitor.WorkArea,
                layout,
                caption,
                flashFor,
                highlightedZoneIndex: -1,
                gapPx: config.General.ZoneGapPx,
                animate: animate,
                mode: OverlayVisualMode.Flash);
        }
    }

    public void FlashLayout(MonitorInfoDto monitor, RegionLayout layout, TimeSpan? duration = null)
    {
        ClearPresetPreview(animate: false);

        var window = AcquireWindow(monitor.Key);
        window.ShowLayout(
            monitor.Key,
            monitor.WorkArea,
            layout,
            $"Layout: {layout.Name ?? "Layout"}",
            duration ?? TimeSpan.FromMilliseconds(1250),
            highlightedZoneIndex: -1,
            gapPx: config.General.ZoneGapPx,
            animate: AreAnimationsEnabled,
            mode: OverlayVisualMode.Flash);
    }

    public void PreviewPreset(MonitorInfoDto monitor, RegionLayout layout)
    {
        if (_previewWindow is { IsVisible: true }
            && string.Equals(_previewMonitorKey, monitor.Key, StringComparison.OrdinalIgnoreCase)
            && string.Equals(_previewLayoutName, layout.Name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _previewWindow ??= new HighlightOverlayWindow(theme);
        if (_previewMonitorKey is not null
            && !string.Equals(_previewMonitorKey, monitor.Key, StringComparison.OrdinalIgnoreCase))
        {
            _previewWindow.HideOverlay(animate: false);
        }

        _previewMonitorKey = monitor.Key;
        _previewLayoutName = layout.Name;

        _previewWindow.ShowLayout(
            monitor.Key,
            monitor.WorkArea,
            layout,
            $"Preview: {layout.Name ?? "Layout"}",
            duration: null,
            highlightedZoneIndex: -1,
            gapPx: config.General.ZoneGapPx,
            animate: AreAnimationsEnabled,
            mode: OverlayVisualMode.Preview);
    }

    public void ClearPresetPreview(bool? animate = null)
    {
        _previewMonitorKey = null;
        _previewLayoutName = null;
        _previewWindow?.HideOverlay(animate: animate ?? AreAnimationsEnabled);
    }

    public void ShowDragHover(
        MonitorInfoDto monitor,
        RegionLayout layout,
        IReadOnlyList<int> hoveredZoneIndices)
    {
        ClearPresetPreview(animate: false);

        var spanKey = string.Join(",", hoveredZoneIndices);
        if (_hoverWindow is { IsVisible: true }
            && _lastHoverKey == monitor.Key
            && _lastHoverSpanKey == spanKey)
        {
            return;
        }

        _hoverWindow ??= new HighlightOverlayWindow(theme);
        if (_lastHoverKey is not null && _lastHoverKey != monitor.Key)
        {
            _hoverWindow.HideOverlay(animate: false);
        }

        _lastHoverKey = monitor.Key;
        _lastHoverSpanKey = spanKey;
        var primary = hoveredZoneIndices.Count > 0 ? hoveredZoneIndices[0] : -1;
        _hoverWindow.ShowLayout(
            monitor.Key,
            monitor.WorkArea,
            layout,
            $"Shift + Drag · {layout.Name ?? "Layout"}",
            duration: null,
            highlightedZoneIndex: primary,
            highlightedZoneIndices: hoveredZoneIndices,
            gapPx: config.General.ZoneGapPx,
            animate: AreAnimationsEnabled,
            mode: OverlayVisualMode.DragHover);
    }

    public void CompleteDragSnap(int landedZoneIndex)
    {
        _lastHoverKey = null;
        _lastHoverSpanKey = string.Empty;
        _hoverWindow?.PlaySnapLanding(landedZoneIndex, animate: AreAnimationsEnabled);
    }

    public void HideDragHover()
    {
        _lastHoverKey = null;
        _lastHoverSpanKey = string.Empty;
        _hoverWindow?.HideOverlay(animate: AreAnimationsEnabled);
    }

    private HighlightOverlayWindow AcquireWindow(string monitorKey)
    {
        var sameMonitor = _windows.FirstOrDefault(w => w.ActiveMonitorKey == monitorKey);
        if (sameMonitor is not null)
        {
            return sameMonitor;
        }

        var idle = _windows.FirstOrDefault(w => !w.IsVisible);
        if (idle is not null)
        {
            return idle;
        }

        var created = new HighlightOverlayWindow(theme);
        _windows.Add(created);
        return created;
    }

    public void Dispose()
    {
        _previewWindow?.Close();
        _previewWindow = null;
        _hoverWindow?.Close();
        _hoverWindow = null;
        foreach (var window in _windows)
        {
            window.Close();
        }

        _windows.Clear();
    }
}
