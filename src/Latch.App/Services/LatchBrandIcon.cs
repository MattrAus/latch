using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Latch.App.Services;

/// <summary>
/// Draws the 3-pane Latch mark from the in-app title tile: a rounded square,
/// a tall accent pane on the left, and two stacked panes on the right.
/// Geometry matches the 24px grid in App.tsx (1.2fr / 1fr, 1px border, 4px padding, 2px gaps).
/// </summary>
public static class LatchBrandIcon
{
    public static readonly int[] FrameSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];

    // Dark tile composites bg-muted/70 and border-border over the dark titlebar.
    private static readonly Color DarkTile = Color.FromArgb(255, 0x23, 0x23, 0x23);
    private static readonly Color DarkBorder = Color.FromArgb(255, 0x36, 0x36, 0x36);
    private static readonly Color DarkUpperPane = Color.FromArgb(255, 0xB5, 0xB5, 0xB6);
    private static readonly Color DarkLowerPane = Color.FromArgb(255, 0x6C, 0x6C, 0x6D);

    // Light tile composites the same classes over the light titlebar.
    private static readonly Color LightTile = Color.FromArgb(255, 0xF5, 0xF5, 0xF7);
    private static readonly Color LightBorder = Color.FromArgb(255, 0xE4, 0xE4, 0xE9);
    private static readonly Color LightUpperPane = Color.FromArgb(255, 0x5A, 0x5A, 0x5D);
    private static readonly Color LightLowerPane = Color.FromArgb(255, 0xA8, 0xA8, 0xAA);

    // Default dark primary from the UI theme, used for the static multi-size icon.
    private static readonly Color StockAccent = Color.FromArgb(255, 0x4C, 0xC2, 0xFF);

    public readonly record struct MarkPalette(
        Color Tile,
        Color Border,
        Color Accent,
        Color UpperPane,
        Color LowerPane);

    public static MarkPalette ForTheme(bool isDark, Color accent) =>
        isDark
            ? new MarkPalette(DarkTile, DarkBorder, Opaque(accent), DarkUpperPane, DarkLowerPane)
            : new MarkPalette(LightTile, LightBorder, Opaque(accent), LightUpperPane, LightLowerPane);

    public static MarkPalette PaletteFor(WindowsThemeService theme)
    {
        // Match the Web UI title-mark (`bg-primary`): dark mode uses the luminous
        // accent shade, light mode uses the contrast-adjusted button fill.
        var accent = theme.IsDarkTheme ? theme.AccentLightColor : theme.AccentButtonColor;
        return ForTheme(theme.IsDarkTheme, Color.FromArgb(255, accent.R, accent.G, accent.B));
    }

    /// <summary>
    /// Builds independent big/small icons sized for WM_SETICON / GCLP_HICON.
    /// Caller owns both instances and must dispose them.
    /// </summary>
    public static (Icon Big, Icon Small) CreateShellIcons(MarkPalette palette) =>
        (CreateSizedIcon(palette, 256), CreateSizedIcon(palette, 16));

    public static Icon CreateSizedIcon(MarkPalette palette, int size)
    {
        var bytes = BuildIco(palette);
        // Icon(Stream, w, h) copies the ICO payload; the MemoryStream can be short-lived.
        using var stream = new MemoryStream(bytes, writable: false);
        return new Icon(stream, size, size);
    }

    public static MarkPalette StockPalette => ForTheme(isDark: true, StockAccent);

    public static Icon CreateIcon(MarkPalette palette)
    {
        using var stream = new MemoryStream(BuildIco(palette), writable: false);
        return new Icon(stream);
    }

    public static string CreatePngDataUrl(MarkPalette palette, int size)
    {
        using var bitmap = Render(size, palette);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
    }

    public static System.Windows.Media.Imaging.BitmapSource CreateBitmapSource(MarkPalette palette, int size)
    {
        using var bitmap = Render(size, palette);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        stream.Position = 0;
        var decoder = new System.Windows.Media.Imaging.PngBitmapDecoder(
            stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        frame.Freeze();
        return frame;
    }

    public static void SaveStockIcon(string path)
    {
        File.WriteAllBytes(path, BuildIco(StockPalette));
    }

    public static void SaveIcon(string path, MarkPalette palette)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Atomic replace so Explorer never reads a half-written .ico.
        var bytes = BuildIco(palette);
        var tempPath = path + ".tmp";
        File.WriteAllBytes(tempPath, bytes);
        File.Copy(tempPath, path, overwrite: true);
        File.Delete(tempPath);
    }

    public static byte[] BuildIco(MarkPalette palette)
    {
        var frames = new byte[FrameSizes.Length][];
        for (var i = 0; i < FrameSizes.Length; i++)
        {
            using var bitmap = Render(FrameSizes[i], palette);
            frames[i] = EncodeBmpIcon(bitmap);
        }

        var offset = 6 + (16 * frames.Length);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)frames.Length);
        for (var i = 0; i < frames.Length; i++)
        {
            var size = FrameSizes[i];
            var dim = size >= 256 ? (byte)0 : (byte)size;
            writer.Write(dim);
            writer.Write(dim);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(frames[i].Length);
            writer.Write(offset);
            offset += frames[i].Length;
        }

        for (var i = 0; i < frames.Length; i++)
        {
            writer.Write(frames[i]);
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static Color Opaque(Color color) => Color.FromArgb(255, color.R, color.G, color.B);

    private static Bitmap Render(int size, MarkPalette palette)
    {
        const int factor = 4;
        using var large = new Bitmap(size * factor, size * factor, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(large))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.Clear(Color.Transparent);
            DrawMark(graphics, size * factor, palette);
        }

        return DownsampleBox(large, factor);
    }

    private static void DrawMark(Graphics graphics, int size, MarkPalette palette)
    {
        var scale = size / 24f;
        var border = scale;
        var pad = 4f * scale;
        var gap = 2f * scale;
        var outerRadius = 5f * scale;
        var paneRadius = 1.5f * scale;

        using var borderBrush = new SolidBrush(palette.Border);
        using var tileBrush = new SolidBrush(palette.Tile);
        using var accentBrush = new SolidBrush(palette.Accent);
        using var upperBrush = new SolidBrush(palette.UpperPane);
        using var lowerBrush = new SolidBrush(palette.LowerPane);

        var outer = new RectangleF(0.5f, 0.5f, size - 1f, size - 1f);
        FillRoundRect(graphics, borderBrush, outer, outerRadius);

        var tile = new RectangleF(border, border, size - (2f * border), size - (2f * border));
        FillRoundRect(graphics, tileBrush, tile, Math.Max(0f, outerRadius - border));

        var content = size - (2f * (border + pad));
        if (content <= gap)
        {
            return;
        }

        var x = border + pad;
        var y = border + pad;
        var leftWidth = (content - gap) * (1.2f / 2.2f);
        var rightWidth = (content - gap) - leftWidth;
        var rowHeight = (content - gap) / 2f;
        var rightX = x + leftWidth + gap;

        FillRoundRect(graphics, accentBrush, new RectangleF(x, y, leftWidth, content), paneRadius);
        FillRoundRect(graphics, upperBrush, new RectangleF(rightX, y, rightWidth, rowHeight), paneRadius);
        FillRoundRect(
            graphics,
            lowerBrush,
            new RectangleF(rightX, y + rowHeight + gap, rightWidth, rowHeight),
            paneRadius);
    }

    private static void FillRoundRect(Graphics graphics, Brush brush, RectangleF rect, float radius)
    {
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        using var path = new GraphicsPath();
        var diameter = Math.Min(Math.Max(0f, radius * 2f), Math.Min(rect.Width, rect.Height));
        if (diameter <= 0.5f)
        {
            path.AddRectangle(rect);
        }
        else
        {
            path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
            path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
        }

        graphics.FillPath(brush, path);
    }

    private static Bitmap DownsampleBox(Bitmap source, int factor)
    {
        var width = source.Width / factor;
        var height = source.Height / factor;
        var dest = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var srcData = source.LockBits(
            new Rectangle(0, 0, source.Width, source.Height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        var dstData = dest.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var srcStride = srcData.Stride;
            var dstStride = dstData.Stride;
            var srcBytes = new byte[srcStride * source.Height];
            var dstBytes = new byte[dstStride * height];
            Marshal.Copy(srcData.Scan0, srcBytes, 0, srcBytes.Length);

            var samples = factor * factor;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var blue = 0;
                    var green = 0;
                    var red = 0;
                    var alpha = 0;
                    var sy = y * factor;
                    var sx = x * factor;
                    for (var ky = 0; ky < factor; ky++)
                    {
                        var row = ((sy + ky) * srcStride) + (sx * 4);
                        for (var kx = 0; kx < factor; kx++)
                        {
                            var i = row + (kx * 4);
                            var sampleAlpha = srcBytes[i + 3];
                            blue += srcBytes[i] * sampleAlpha;
                            green += srcBytes[i + 1] * sampleAlpha;
                            red += srcBytes[i + 2] * sampleAlpha;
                            alpha += sampleAlpha;
                        }
                    }

                    var o = (y * dstStride) + (x * 4);
                    if (alpha == 0)
                    {
                        continue;
                    }

                    dstBytes[o] = (byte)(blue / alpha);
                    dstBytes[o + 1] = (byte)(green / alpha);
                    dstBytes[o + 2] = (byte)(red / alpha);
                    dstBytes[o + 3] = (byte)(alpha / samples);
                }
            }

            Marshal.Copy(dstBytes, 0, dstData.Scan0, dstBytes.Length);
        }
        finally
        {
            source.UnlockBits(srcData);
            dest.UnlockBits(dstData);
        }

        return dest;
    }

    private static byte[] EncodeBmpIcon(Bitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var xorStride = width * 4;
        var maskStride = ((width + 31) / 32) * 4;
        var xorSize = xorStride * height;
        var maskSize = maskStride * height;
        var bytes = new byte[40 + xorSize + maskSize];

        WriteInt(bytes, 0, 40);
        WriteInt(bytes, 4, width);
        WriteInt(bytes, 8, height * 2);
        WriteShort(bytes, 12, 1);
        WriteShort(bytes, 14, 32);
        WriteInt(bytes, 20, xorSize + maskSize);

        var data = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var stride = data.Stride;
            var src = new byte[stride * height];
            Marshal.Copy(data.Scan0, src, 0, src.Length);
            for (var y = 0; y < height; y++)
            {
                var srcRow = y * stride;
                var dstRow = 40 + ((height - 1 - y) * xorStride);
                var maskRow = 40 + xorSize + ((height - 1 - y) * maskStride);
                for (var x = 0; x < width; x++)
                {
                    var s = srcRow + (x * 4);
                    var d = dstRow + (x * 4);
                    bytes[d] = src[s];
                    bytes[d + 1] = src[s + 1];
                    bytes[d + 2] = src[s + 2];
                    bytes[d + 3] = src[s + 3];
                    if (src[s + 3] < 128)
                    {
                        bytes[maskRow + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                    }
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bytes;
    }

    private static void WriteInt(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }

    private static void WriteShort(byte[] buffer, int offset, short value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
    }
}
