using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using Latch.App.Native;
using Latch.Core.Regions;

namespace Latch.App.Services;

/// <summary>
/// Captures each monitor work area as a small JPEG so the Workspace stage can show
/// a live thumbnail of windows sitting in their zones. Frames stay in memory only.
/// </summary>
public sealed class MonitorLivePreviewService
{
    private const int MaxThumbWidth = 960;
    private const long JpegQuality = 58L;

    private readonly MonitorService _monitors;
    private readonly object _gate = new();
    private int _captureBusy;

    public MonitorLivePreviewService(MonitorService monitors)
    {
        _monitors = monitors;
    }

    public IReadOnlyList<MonitorLivePreviewFrame> CaptureAll(IntPtr latchHwnd)
    {
        if (Interlocked.CompareExchange(ref _captureBusy, 1, 0) != 0)
        {
            return [];
        }

        try
        {
            var frames = new List<MonitorLivePreviewFrame>();
            foreach (var monitor in _monitors.GetMonitors())
            {
                var dataUrl = TryCaptureWorkArea(monitor.WorkArea, latchHwnd);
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

    private string? TryCaptureWorkArea(RegionRect workArea, IntPtr latchHwnd)
    {
        var srcW = (int)Math.Round(workArea.Width);
        var srcH = (int)Math.Round(workArea.Height);
        if (srcW < 8 || srcH < 8)
        {
            return null;
        }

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

            // Cover Latch's own dashboard so the stage doesn't recurse into itself.
            MaskLatchWindow(full, workArea, latchHwnd);

            var scale = Math.Min(1.0, MaxThumbWidth / (double)srcW);
            var thumbW = Math.Max(8, (int)Math.Round(srcW * scale));
            var thumbH = Math.Max(8, (int)Math.Round(srcH * scale));

            using var thumb = new Bitmap(thumbW, thumbH, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(full, 0, 0, thumbW, thumbH);
            }

            return EncodeJpegDataUrl(thumb);
        }
        catch
        {
            return null;
        }
    }

    private static void MaskLatchWindow(Bitmap frame, RegionRect workArea, IntPtr latchHwnd)
    {
        if (latchHwnd == IntPtr.Zero
            || !NativeMethods.IsWindowVisible(latchHwnd)
            || NativeMethods.IsIconic(latchHwnd)
            || !NativeMethods.GetWindowRect(latchHwnd, out var rect))
        {
            return;
        }

        var left = Math.Max(0, rect.Left - (int)Math.Round(workArea.X));
        var top = Math.Max(0, rect.Top - (int)Math.Round(workArea.Y));
        var right = Math.Min(frame.Width, rect.Right - (int)Math.Round(workArea.X));
        var bottom = Math.Min(frame.Height, rect.Bottom - (int)Math.Round(workArea.Y));
        if (right - left < 4 || bottom - top < 4)
        {
            return;
        }

        using var g = Graphics.FromImage(frame);
        using var brush = new SolidBrush(Color.FromArgb(255, 18, 20, 26));
        g.FillRectangle(brush, left, top, right - left, bottom - top);
    }

    private string EncodeJpegDataUrl(Bitmap thumb)
    {
        lock (_gate)
        {
            var codec = ImageCodecInfo.GetImageEncoders()
                .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var stream = new MemoryStream();
            if (codec is null)
            {
                thumb.Save(stream, ImageFormat.Jpeg);
            }
            else
            {
                using var encoderParams = new EncoderParameters(1);
                encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, JpegQuality);
                thumb.Save(stream, codec, encoderParams);
            }

            return "data:image/jpeg;base64," + Convert.ToBase64String(stream.ToArray());
        }
    }
}

public sealed record MonitorLivePreviewFrame(string MonitorKey, string DataUrl);
