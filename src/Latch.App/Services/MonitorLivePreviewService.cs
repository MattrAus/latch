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
    private RectangleF _stageClientBounds;
    private IReadOnlyList<PreviewBezelBounds> _bezelClientBounds = [];
    private LayoutSession? _layouts;
    private Func<IReadOnlyList<OpenWindowInfo>>? _windowsProvider;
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
                var captured = CaptureDesktopWithoutLatch(
                    monitor,
                    desktop,
                    workArea,
                    srcW,
                    srcH,
                    thumbW,
                    thumbH,
                    latchHwnd,
                    scale);
                if (!captured && !_desktopThumbs.ContainsKey(monitorKey))
                {
                    return null;
                }

                var thumb = GetOrCreateThumb(monitorKey, thumbW, thumbH);
                using (var g = Graphics.FromImage(thumb))
                {
                    g.DrawImageUnscaled(desktop, 0, 0);
                }

                CompositeLatchWindow(thumb, desktop, workArea, latchHwnd, scale);

                var hash = HashThumb(thumb);
                if (_lastHashes.TryGetValue(monitorKey, out var previous) && previous == hash)
                {
                    return null;
                }

                _lastHashes[monitorKey] = hash;
                return EncodeJpegDataUrl(thumb);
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

    private bool CaptureDesktopWithoutLatch(
        MonitorInfoDto monitor,
        Bitmap desktop,
        RegionRect workArea,
        int srcW,
        int srcH,
        int thumbW,
        int thumbH,
        IntPtr latchHwnd,
        double scale)
    {
        var excluded = false;
        if (latchHwnd != IntPtr.Zero)
        {
            excluded = NativeMethods.SetWindowDisplayAffinity(
                latchHwnd,
                NativeMethods.WdaExcludeFromCapture);
        }

        try
        {
            var captured = _dxgi.TryCaptureWorkArea(monitor, desktop, scale);
            if (!captured)
            {
                if (_dxgi.LastAcquireWasIdle && _desktopThumbs.ContainsKey(monitor.Key))
                {
                    return true;
                }

                captured = StretchCapture(desktop, workArea, srcW, srcH, thumbW, thumbH)
                    || FallbackCapture(desktop, workArea, srcW, srcH, thumbW, thumbH);
            }

            return captured;
        }
        finally
        {
            if (excluded)
            {
                NativeMethods.SetWindowDisplayAffinity(latchHwnd, NativeMethods.WdaNone);
            }
        }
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

    private void CompositeLatchWindow(
        Bitmap frame,
        Bitmap desktopWithoutLatch,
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

        var winW = Math.Max(1, rect.Right - rect.Left);
        var winH = Math.Max(1, rect.Bottom - rect.Top);
        using var latchBmp = new Bitmap(winW, winH, PixelFormat.Format32bppRgb);
        var printed = false;
        using (var g = Graphics.FromImage(latchBmp))
        {
            var hdc = g.GetHdc();
            try
            {
                printed = NativeMethods.PrintWindow(latchHwnd, hdc, NativeMethods.PwRenderFullContent)
                    || NativeMethods.PrintWindow(latchHwnd, hdc, 0);
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }

            if (printed && LooksBlank(latchBmp))
            {
                printed = false;
            }

            if (!printed)
            {
                try
                {
                    g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(winW, winH), CopyPixelOperation.SourceCopy);
                    printed = true;
                }
                catch
                {
                    return;
                }
            }
        }

        if (!printed)
        {
            return;
        }

        PaintStaticMonitorBezels(latchBmp, latchHwnd, rect);

        var left = (int)Math.Round((rect.Left - workArea.X) * scale);
        var top = (int)Math.Round((rect.Top - workArea.Y) * scale);
        var width = Math.Max(1, (int)Math.Round(winW * scale));
        var height = Math.Max(1, (int)Math.Round(winH * scale));
        using var dest = Graphics.FromImage(frame);
        dest.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
        dest.DrawImage(latchBmp, left, top, width, height);
        using var border = new Pen(Color.FromArgb(230, 168, 112, 64), Math.Max(1f, (float)scale * 2f));
        dest.DrawRectangle(border, left, top, Math.Max(1, width - 1), Math.Max(1, height - 1));
    }

    private static bool LooksBlank(Bitmap bmp)
    {
        var dark = 0;
        var samples = 0;
        for (var y = bmp.Height / 8; y < bmp.Height; y += Math.Max(1, bmp.Height / 6))
        {
            for (var x = bmp.Width / 8; x < bmp.Width; x += Math.Max(1, bmp.Width / 6))
            {
                var c = bmp.GetPixel(x, y);
                samples++;
                if (c.R < 8 && c.G < 8 && c.B < 8)
                {
                    dark++;
                }
            }
        }

        return samples > 0 && dark >= samples - 1;
    }

    private void PaintStaticMonitorBezels(
        Bitmap latchBmp,
        IntPtr latchHwnd,
        NativeMethods.Rect windowRect)
    {
        if (_bezelClientBounds.Count == 0)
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
        var windows = _windowsProvider?.Invoke() ?? [];

        using var g = Graphics.FromImage(latchBmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var bezelBrush = new SolidBrush(Color.FromArgb(255, 22, 24, 30));
        using var zoneBrush = new SolidBrush(Color.FromArgb(255, 32, 35, 44));
        using var zonePen = new Pen(Color.FromArgb(180, 90, 94, 104), 1);
        using var textBrush = new SolidBrush(Color.FromArgb(235, 236, 238, 242));
        using var font = new Font("Segoe UI", 8f, FontStyle.Bold);

        foreach (var bezel in _bezelClientBounds)
        {
            var monitor = monitors.FirstOrDefault(m =>
                string.Equals(m.Key, bezel.MonitorKey, StringComparison.OrdinalIgnoreCase));
            if (monitor is null || bezel.Width < 8 || bezel.Height < 8)
            {
                continue;
            }

            var destX = (int)Math.Round(clientOrigin.X + (bezel.Left * dpiScale) - windowRect.Left);
            var destY = (int)Math.Round(clientOrigin.Y + (bezel.Top * dpiScale) - windowRect.Top);
            var destW = Math.Max(1, (int)Math.Round(bezel.Width * dpiScale));
            var destH = Math.Max(1, (int)Math.Round(bezel.Height * dpiScale));
            destX = Math.Clamp(destX, 0, latchBmp.Width);
            destY = Math.Clamp(destY, 0, latchBmp.Height);
            destW = Math.Min(destW, latchBmp.Width - destX);
            destH = Math.Min(destH, latchBmp.Height - destY);
            if (destW < 8 || destH < 8)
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

    private string EncodeJpegDataUrl(Bitmap thumb)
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

        return "data:image/jpeg;base64," + Convert.ToBase64String(
            _jpegStream.GetBuffer(),
            0,
            (int)_jpegStream.Length);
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

public sealed record MonitorLivePreviewFrame(string MonitorKey, string DataUrl);

public sealed record PreviewBezelBounds(
    string MonitorKey,
    double Left,
    double Top,
    double Width,
    double Height);
