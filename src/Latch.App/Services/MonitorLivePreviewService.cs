using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Latch.App.Native;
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
    private readonly Dictionary<string, int> _lastHashes = new(StringComparer.OrdinalIgnoreCase);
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

            _thumbs.Clear();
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
                var thumb = GetOrCreateThumb(monitorKey, thumbW, thumbH);
                var captured = _dxgi.TryCaptureWorkArea(monitor, thumb, scale);
                if (!captured)
                {
                    if (_dxgi.LastAcquireWasIdle)
                    {
                        return null;
                    }

                    captured = StretchCapture(thumb, workArea, srcW, srcH, thumbW, thumbH)
                        || FallbackCapture(thumb, workArea, srcW, srcH, thumbW, thumbH);
                }

                if (!captured)
                {
                    return null;
                }

                MaskLatchWindow(thumb, workArea, latchHwnd, scale);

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

    private Bitmap GetOrCreateThumb(string monitorKey, int width, int height)
    {
        if (_thumbs.TryGetValue(monitorKey, out var existing)
            && existing.Width == width
            && existing.Height == height)
        {
            return existing;
        }

        existing?.Dispose();
        var created = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        _thumbs[monitorKey] = created;
        return created;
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

    private static void MaskLatchWindow(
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
        var right = (int)Math.Round((rect.Right - workArea.X) * scale);
        var bottom = (int)Math.Round((rect.Bottom - workArea.Y) * scale);
        left = Math.Clamp(left, 0, frame.Width);
        top = Math.Clamp(top, 0, frame.Height);
        right = Math.Clamp(right, 0, frame.Width);
        bottom = Math.Clamp(bottom, 0, frame.Height);
        if (right - left < 2 || bottom - top < 2)
        {
            return;
        }

        using var g = Graphics.FromImage(frame);
        using var brush = new SolidBrush(Color.FromArgb(255, 18, 20, 26));
        g.FillRectangle(brush, left, top, right - left, bottom - top);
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
