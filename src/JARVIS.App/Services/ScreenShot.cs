using System.IO;

namespace Jarvis.App.Services;

/// <summary>Снимок монитора, на котором сейчас курсор. Только в памяти, на диск не сохраняется.</summary>
public static class ScreenShot
{
    private const int MaxWidth = 1280;

    public static byte[] CaptureJpeg()
    {
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
        using var full = new System.Drawing.Bitmap(screen.Width, screen.Height);
        using (var g = System.Drawing.Graphics.FromImage(full))
            g.CopyFromScreen(screen.Location, System.Drawing.Point.Empty, screen.Size);
        var width = Math.Min(screen.Width, MaxWidth);
        var height = screen.Height * width / screen.Width;
        using var small = new System.Drawing.Bitmap(full, new System.Drawing.Size(width, height));
        using var stream = new MemoryStream();
        small.Save(stream, System.Drawing.Imaging.ImageFormat.Jpeg);
        return stream.ToArray();
    }
}
