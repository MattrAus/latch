using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

var input = args.Length > 0
    ? args[0]
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src", "Latch.App", "Assets", "latch-icon-source.jpg"));
var output = args.Length > 1
    ? args[1]
    : Path.Combine(Path.GetDirectoryName(input)!, "Latch.ico");

var sizes = new[] { 16, 24, 32, 48, 64, 128, 256 };
using var src = Image.FromFile(input);
var frames = new List<byte[]>();

foreach (var size in sizes)
{
    using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp))
    {
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(src, 0, 0, size, size);
    }

    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    frames.Add(ms.ToArray());
}

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
using var fs = File.Create(output);
using var bw = new BinaryWriter(fs);
bw.Write((short)0);
bw.Write((short)1);
bw.Write((short)frames.Count);
var offset = 6 + (16 * frames.Count);
for (var i = 0; i < frames.Count; i++)
{
    var size = sizes[i];
    bw.Write((byte)(size >= 256 ? 0 : size));
    bw.Write((byte)(size >= 256 ? 0 : size));
    bw.Write((byte)0);
    bw.Write((byte)0);
    bw.Write((short)1);
    bw.Write((short)32);
    bw.Write(frames[i].Length);
    bw.Write(offset);
    offset += frames[i].Length;
}

foreach (var frame in frames)
{
    bw.Write(frame);
}

Console.WriteLine($"Wrote {output} ({new FileInfo(output).Length} bytes)");
