using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Win32;

namespace TrackpadMouse;

/// <summary>The touchpad picture for the notification area: white or dark to suit the taskbar, faint when not connected.</summary>
internal static class TrayIcon
{
    private static readonly Dictionary<(bool, bool, int), Icon> Made = new();   // kept for the life of the program

    public static bool LightTaskbar
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is 1;
        }
    }

    public static Icon Get(bool connected, bool lightTaskbar, int size)
    {
        if (Made.TryGetValue((connected, lightTaskbar, size), out var icon)) return icon;
        using var bitmap = Draw(connected, lightTaskbar, size);
        return Made[(connected, lightTaskbar, size)] = Icon.FromHandle(bitmap.GetHicon());
    }

    public static Bitmap Draw(bool connected, bool lightTaskbar, int size)
    {
        int file = size <= 24 ? 24 : size <= 48 ? 48 : 96;
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream($"touchpad-{file}.png")!;
        using var picture = new Bitmap(stream);
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        using var look = new ImageAttributes();
        look.SetWrapMode(WrapMode.TileFlipXY);   // clean edges when scaling
        float colour = lightTaskbar ? 0.1f : 1;  // the picture is pure white, so this is the resulting shade
        look.SetColorMatrix(new ColorMatrix { Matrix00 = colour, Matrix11 = colour, Matrix22 = colour, Matrix33 = connected ? 1 : 0.4f });
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(picture, new Rectangle(0, 0, size, size), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, look);
        return bitmap;
    }
}
