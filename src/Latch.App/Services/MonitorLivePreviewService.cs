using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Latch.App.Native;
using Latch.Core.Layout;
using Latch.Core.Regions;

namespace Latch.App.Services;

/// <summary>
/// Captures monitor work areas as small JPEG thumbnails for the Workspace stage.
/// Uses StretchBlt so a 5120×1440 desktop is never copied at full resolution.
/// Unchanged frames are skipped. Buffers stay in memory and are reused.
/// </summary>
public sealed class MonitorLivePreviewService : IDisposable
{
    private const int MaxThumbWidth = 720;
    private const long JpegQuality = 52L;
    private const int SrcCopy = 0x00CC0020;
    private const int ColorOnColor = 3;

    private readonly MonitorService _monitors;
    private readonly object _gate = new();
    private readonly Dictionary<string, Bitmap> _thumbs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap> _desktopThumbs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastHashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PreviewJpeg> _jpegs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, NativeMethods.Rect> _lastLatchRects = new(StringComparer.OrdinalIgnoreCase);
    private int _bezelSignature;
    private int _lastComposedBezelSignature;
    private int _jpegSequence;
    private RectangleF _stageClientBounds;
    private IReadOnlyList<PreviewBezelBounds> _bezelClientBounds = [];
    private LayoutSession? _layouts;
    private Func<IReadOnlyList<OpenWindowInfo>>? _windowsProvider;
    private IReadOnlyList<OpenWindowInfo> _cachedPreviewWindows = [];
    private long _cachedPreviewWindowsTick;
    private readonly MemoryStream _jpegStream = new(48 * 1024);
    private readonly ImageCodecInfo? _jpegCodec;
    private readonly EncoderParameters _jpegParams;
    private readonly DxgiDesktopDuplicationCapture _dxgi = new();
    private int _captureBusy;
    private bool _disposed;

    public MonitorLivePreviewService(MonitorService monitors)
    {
        _monitors = monitors;
        _jpegCodec = ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
        _jpegParams = new EncoderParameters(1);
        _jpegParams.Param[0] = new EncoderParameter(Encoder.Quality, JpegQuality);
    }

    public void AttachSources(LayoutSession layouts, Func<IReadOnlyList<OpenWindowInfo>> windowsProvider)
    {
        _layouts = layouts;
        _windowsProvider = windowsProvider;
    }

    public void SetBezelClientBounds(IReadOnlyList<PreviewBezelBounds> bezels)
    {
        lock (_gate)
        {
            _bezelClientBounds = bezels;
            _bezelSignature = HashBezelBounds(bezels);
            _lastHashes.Clear();
        }
    }

    public void SetStageClientBounds(double left, double top, double width, double height)
    {
        lock (_gate)
        {
            _stageClientBounds = new RectangleF(
                (float)left,
                (float)top,
                (float)Math.Max(0, width),
                (float)Math.Max(0, height));
        }
    }

    public IReadOnlyList<MonitorLivePreviewFrame> CaptureAll(IntPtr latchHwnd)
    {
        if (_disposed || Interlocked.CompareExchange(ref _captureBusy, 1, 0) != 0)
        {
            return [];
        }

        try
        {
            var frames = new List<MonitorLivePreviewFrame>();
            foreach (var monitor in _monitors.GetMonitors())
            {
                var dataUrl = TryCaptureWorkArea(monitor, latchHwnd);
                if (!string.IsNullOrEmpty(dataUrl))
                {
                    frames.Add(new MonitorLivePreviewFrame(monitor.Key, dataUrl));
                }
            }

            return frames;
        }
        finally
        {
            Interlocked.Exchange(ref _captureBusy, 0);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_gate)
        {
            foreach (var thumb in _thumbs.Values)
            {
                thumb.Dispose();
            }

            foreach (var thumb in _desktopThumbs.Values)
            {
                thumb.Dispose();
            }

            _thumbs.Clear();
            _desktopThumbs.Clear();
            _lastHashes.Clear();
            _jpegs.Clear();
            _lastLatchRects.Clear();
            _jpegParams.Dispose();
            _jpegStream.Dispose();
            _dxgi.Dispose();
        }
    }

    private string? TryCaptureWorkArea(MonitorInfoDto monitor, IntPtr latchHwnd)
    {
        var workArea = monitor.WorkArea;
        var monitorKey = monitor.Key;
        var srcW = (int)Math.Round(workArea.Width);
        var srcH = (int)Math.Round(workArea.Height);
        if (srcW < 8 || srcH < 8)
        {
            return null;
        }

        var scale = Math.Min(1.0, MaxThumbWidth / (double)srcW);
        var thumbW = Math.Max(8, (int)Math.Round(srcW * scale));
        var thumbH = Math.Max(8, (int)Math.Round(srcH * scale));

        try
        {
            lock (_gate)
            {
                var desktop = GetOrCreateDesktopThumb(monitorKey, thumbW, thumbH);
                var captured = CaptureDesktop(
                    monitor,
                    desktop,
                    workArea,
                    srcW,
                    srcH,
                    thumbW,
                    thumbH,
                    scale);
                if (!captured && !_desktopThumbs.ContainsKey(monitorKey))
                {
                    return null;
                }

                var latchRect = default(NativeMethods.Rect);
                var hasLatchRect = latchHwnd != IntPtr.Zero
                    && NativeMethods.GetWindowRect(latchHwnd, out latchRect);
                if (_dxgi.LastAcquireWasIdle
                    && _lastHashes.ContainsKey(monitorKey)
                    && _jpegs.ContainsKey(monitorKey)
                    && _lastComposedBezelSignature == _bezelSignature
                    && (!hasLatchRect
                        || (_lastLatchRects.TryGetValue(monitorKey, out var previousRect)
                            && previousRect.Left == latchRect.Left
                            && previousRect.Top == latchRect.Top
                            && previousRect.Right == latchRect.Right
                            && previousRect.Bottom == latchRect.Bottom)))
                {
                    return null;
                }

                var thumb = GetOrCreateThumb(monitorKey, thumbW, thumbH);
                using (var g = Graphics.FromImage(thumb))
                {
                    g.DrawImageUnscaled(desktop, 0, 0);
                }

                // Keep Latch's real window chrome in the thumbnail, then cover
                // only the live monitor bezels so the miniature stage cannot recurse.
                PaintStaticMonitorBezels(thumb, workArea, latchHwnd, scale);
                DrawLatchWindowSides(thumb, workArea, latchHwnd, scale);

                var hash = HashThumb(thumb);
                if (hasLatchRect)
                {
                    _lastLatchRects[monitorKey] = latchRect;
                }

                _lastComposedBezelSignature = _bezelSignature;
                if (_lastHashes.TryGetValue(monitorKey, out var previous) && previous == hash)
                {
                    return null;
                }

                _lastHashes[monitorKey] = hash;
                return StoreJpegFrame(monitorKey, thumb);
            }
        }
        catch
        {
            return null;
        }
    }

    private static bool FallbackCapture(
        Bitmap thumb,
        RegionRect workArea,
        int srcW,
        int srcH,
        int thumbW,
        int thumbH)
    {
        try
        {
            using var full = new Bitmap(srcW, srcH, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(full))
            {
                g.CopyFromScreen(
                    (int)Math.Round(workArea.X),
                    (int)Math.Round(workArea.Y),
                    0,
                    0,
                    new Size(srcW, srcH),
                    CopyPixelOperation.SourceCopy);
            }

            using var tg = Graphics.FromImage(thumb);
            tg.DrawImage(full, 0, 0, thumbW, thumbH);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private Bitmap GetOrCreateThumb(string monitorKey, int width, int height) =>
        GetOrCreateBitmap(_thumbs, monitorKey, width, height);

    private Bitmap GetOrCreateDesktopThumb(string monitorKey, int width, int height) =>
        GetOrCreateBitmap(_desktopThumbs, monitorKey, width, height);

    private static Bitmap GetOrCreateBitmap(
        Dictionary<string, Bitmap> cache,
        string monitorKey,
        int width,
        int height)
    {
        if (cache.TryGetValue(monitorKey, out var existing)
            && existing.Width == width
            && existing.Height == height)
        {
            return existing;
        }

        existing?.Dispose();
        var created = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        cache[monitorKey] = created;
        return created;
    }

    private bool CaptureDesktop(
        MonitorInfoDto monitor,
        Bitmap desktop,
        RegionRect workArea,
        int srcW,
        int srcH,
        int thumbW,
        int thumbH,
        double scale)
    {
        var captured = _dxgi.TryCaptureWorkArea(monitor, desktop, scale);
        if (captured)
        {
            return true;
        }

        if (_dxgi.LastAcquireWasIdle && _desktopThumbs.ContainsKey(monitor.Key))
        {
            return true;
        }

        return StretchCapture(desktop, workArea, srcW, srcH, thumbW, thumbH)
            || FallbackCapture(desktop, workArea, srcW, srcH, thumbW, thumbH);
    }

    private static bool StretchCapture(
        Bitmap thumb,
        RegionRect workArea,
        int srcW,
        int srcH,
        int thumbW,
        int thumbH)
    {
        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            using var g = Graphics.FromImage(thumb);
            var destDc = g.GetHdc();
            try
            {
                SetStretchBltMode(destDc, ColorOnColor);
                return StretchBlt(
                    destDc,
                    0,
                    0,
                    thumbW,
                    thumbH,
                    screenDc,
                    (int)Math.Round(workArea.X),
                    (int)Math.Round(workArea.Y),
                    srcW,
                    srcH,
                    SrcCopy);
            }
            finally
            {
                g.ReleaseHdc(destDc);
            }
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void DrawLatchWindowSides(
        Bitmap frame,
        RegionRect workArea,
        IntPtr latchHwnd,
        double scale)
    {
        if (latchHwnd == IntPtr.Zero
            || !NativeMethods.IsWindowVisible(latchHwnd)
            || NativeMethods.IsIconic(latchHwnd)
            || !NativeMethods.GetWindowRect(latchHwnd, out var rect))
        {
            return;
        }

        var left = (int)Math.Round((rect.Left - workArea.X) * scale);
        var top = (int)Math.Round((rect.Top - workArea.Y) * scale);
        var width = Math.Max(2, (int)Math.Round((rect.Right - rect.Left) * scale));
        var height = Math.Max(2, (int)Math.Round((rect.Bottom - rect.Top) * scale));
        using var dest = Graphics.FromImage(frame);
        dest.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        using var border = new Pen(Color.FromArgb(240, 232, 234, 240), Math.Max(1.5f, (float)(scale * 10)));
        dest.DrawRectangle(border, left, top, Math.Max(1, width - 1), Math.Max(1, height - 1));
    }

    private void PaintStaticMonitorBezels(
        Bitmap frame,
        RegionRect workArea,
        IntPtr latchHwnd,
        double scale)
    {
        if (latchHwnd == IntPtr.Zero || _bezelClientBounds.Count == 0)
        {
            return;
        }

        var dpi = NativeMethods.GetDpiForWindow(latchHwnd);
        var dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;
        var clientOrigin = new NativeMethods.POINT();
        if (!NativeMethods.ClientToScreen(latchHwnd, ref clientOrigin))
        {
            return;
        }

        var monitors = _monitors.GetMonitors();
        var windows = GetPreviewWindows();

        using var g = Graphics.FromImage(frame);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var bezelBrush = new SolidBrush(Color.FromArgb(255, 22, 24, 30));
        using var zoneBrush = new SolidBrush(Color.FromArgb(255, 32, 35, 44));
        using var zonePen = new Pen(Color.FromArgb(180, 90, 94, 104), 1);
        using var textBrush = new SolidBrush(Color.FromArgb(235, 236, 238, 242));
        using var font = new Font("Segoe UI", 6f, FontStyle.Bold);

        foreach (var bezel in _bezelClientBounds)
        {
            var monitor = monitors.FirstOrDefault(m =>
                string.Equals(m.Key, bezel.MonitorKey, StringComparison.OrdinalIgnoreCase));
            if (monitor is null || bezel.Width < 8 || bezel.Height < 8)
            {
                continue;
            }

            var screenX = clientOrigin.X + (bezel.Left * dpiScale);
            var screenY = clientOrigin.Y + (bezel.Top * dpiScale);
            var destX = (int)Math.Round((screenX - workArea.X) * scale) - 1;
            var destY = (int)Math.Round((screenY - workArea.Y) * scale) - 1;
            var destW = Math.Max(1, (int)Math.Round(bezel.Width * dpiScale * scale)) + 2;
            var destH = Math.Max(1, (int)Math.Round(bezel.Height * dpiScale * scale)) + 2;
            destX = Math.Clamp(destX, 0, frame.Width);
            destY = Math.Clamp(destY, 0, frame.Height);
            destW = Math.Min(destW, frame.Width - destX);
            destH = Math.Min(destH, frame.Height - destY);
            if (destW < 4 || destH < 4)
            {
                continue;
            }

            g.FillRectangle(bezelBrush, destX, destY, destW, destH);

            var layout = _layouts?.GetActive(monitor.Key, monitor.WorkArea);
            var leaves = layout is null
                ? []
                : RegionGeometry.Flatten(
                    layout,
                    new RegionRect(0, 0, monitor.WorkArea.Width, monitor.WorkArea.Height));

            for (var i = 0; i < leaves.Count; i++)
            {
                var leaf = leaves[i];
                var zx = destX + (int)Math.Round((leaf.X / Math.Max(1, monitor.WorkArea.Width)) * destW) + 2;
                var zy = destY + (int)Math.Round((leaf.Y / Math.Max(1, monitor.WorkArea.Height)) * destH) + 2;
                var zw = Math.Max(4, (int)Math.Round((leaf.Width / Math.Max(1, monitor.WorkArea.Width)) * destW) - 4);
                var zh = Math.Max(4, (int)Math.Round((leaf.Height / Math.Max(1, monitor.WorkArea.Height)) * destH) - 4);
                g.FillRectangle(zoneBrush, zx, zy, zw, zh);
                g.DrawRectangle(zonePen, zx, zy, zw, zh);
                g.DrawString((i + 1).ToString(), font, textBrush, zx + 4, zy + 3);

                var labels = windows
                    .Where(w => w.Monitor is not null
                        && string.Equals(w.Monitor.Key, monitor.Key, StringComparison.OrdinalIgnoreCase))
                    .Select(w => string.IsNullOrWhiteSpace(w.ExeName) ? w.Title : w.ExeName.Replace(".exe", "", StringComparison.OrdinalIgnoreCase))
                    .Take(3)
                    .ToArray();
                // Occupant labels are approximate; the real stage cards stay in the live Latch window.
                if (labels.Length > 0 && i == 0)
                {
                    g.DrawString(string.Join(" · ", labels), font, textBrush, zx + 4, zy + 18);
                }
            }
        }
    }

    private IReadOnlyList<OpenWindowInfo> GetPreviewWindows()
    {
        var now = Environment.TickCount64;
        if (now - _cachedPreviewWindowsTick < 750)
        {
            return _cachedPreviewWindows;
        }

        _cachedPreviewWindows = _windowsProvider?.Invoke() ?? [];
        _cachedPreviewWindowsTick = now;
        return _cachedPreviewWindows;
    }

    private static int HashThumb(Bitmap thumb)
    {
        var data = thumb.LockBits(
            new Rectangle(0, 0, thumb.Width, thumb.Height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppRgb);
        try
        {
            unchecked
            {
                var hash = 17;
                var stride = data.Stride;
                var height = thumb.Height;
                var widthBytes = thumb.Width * 4;
                // Sample every 8th row and every 8th pixel — cheap change detection.
                for (var y = 0; y < height; y += 8)
                {
                    var row = data.Scan0 + (y * stride);
                    for (var x = 0; x < widthBytes; x += 32)
                    {
                        hash = (hash * 31) + Marshal.ReadInt32(row, x);
                    }
                }

                return hash;
            }
        }
        finally
        {
            thumb.UnlockBits(data);
        }
    }

    public bool TryGetJpeg(string monitorKey, out byte[] bytes)
    {
        lock (_gate)
        {
            if (_jpegs.TryGetValue(monitorKey, out var jpeg))
            {
                bytes = jpeg.Bytes;
                return true;
            }
        }

        bytes = [];
        return false;
    }

    private string StoreJpegFrame(string monitorKey, Bitmap thumb)
    {
        _jpegStream.SetLength(0);
        if (_jpegCodec is null)
        {
            thumb.Save(_jpegStream, ImageFormat.Jpeg);
        }
        else
        {
            thumb.Save(_jpegStream, _jpegCodec, _jpegParams);
        }

        var bytes = _jpegStream.ToArray();
        var sequence = ++_jpegSequence;
        _jpegs[monitorKey] = new PreviewJpeg(bytes, sequence);
        return "https://appassets.latch.local/preview/"
            + Uri.EscapeDataString(monitorKey)
            + ".jpg?v="
            + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static int HashBezelBounds(IReadOnlyList<PreviewBezelBounds> bezels)
    {
        unchecked
        {
            var hash = 17;
            foreach (var bezel in bezels)
            {
                hash = (hash * 31) + StringComparer.OrdinalIgnoreCase.GetHashCode(bezel.MonitorKey);
                hash = (hash * 31) + bezel.Left.GetHashCode();
                hash = (hash * 31) + bezel.Top.GetHashCode();
                hash = (hash * 31) + bezel.Width.GetHashCode();
                hash = (hash * 31) + bezel.Height.GetHashCode();
            }

            return hash;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(
        IntPtr hdcDest,
        int xDest,
        int yDest,
        int wDest,
        int hDest,
        IntPtr hdcSrc,
        int xSrc,
        int ySrc,
        int wSrc,
        int hSrc,
        int rop);
}

public sealed record MonitorLivePreviewFrame(string MonitorKey, string Url);

internal sealed record PreviewJpeg(byte[] Bytes, int Sequence);

public sealed record PreviewBezelBounds(
    string MonitorKey,
    double Left,
    double Top,
    double Width,
    double Height);
