using System.Drawing;
using System.IO;
using System.Windows.Media.Imaging;

namespace Latch.App.Services;

public static class AppIcon
{
    public static string IcoPath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Latch.ico");

    public static Icon? TryLoadNotifyIcon()
    {
        try
        {
            if (!File.Exists(IcoPath))
            {
                return null;
            }

            // Clone so the file isn't locked for rebuilds.
            using var source = new Icon(IcoPath);
            return (Icon)source.Clone();
        }
        catch
        {
            return null;
        }
    }

    public static BitmapFrame? TryLoadWindowIcon()
    {
        try
        {
            if (!File.Exists(IcoPath))
            {
                return null;
            }

            return BitmapFrame.Create(
                new Uri(IcoPath, UriKind.Absolute),
                BitmapCreateOptions.None,
                BitmapCacheOption.OnLoad);
        }
        catch
        {
            return null;
        }
    }
}
