using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Elio.Desktop;

/// <summary>The app's icon, drawn rather than shipped: a house with a prompt in it on a rounded square.</summary>
internal static class AppIcon
{
    private const int Size = 64;
    private const int Corner = 14;
    private const uint Background = 0xFF0F6B5C;
    private const uint House = 0xFFFFF4DC;
    private const uint Prompt = 0xFFFFC247;

    public static WindowIcon Create()
    {
        uint[] pixels = new uint[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                if (!InsideRoundedSquare(x, y)) continue;
                pixels[(y * Size) + x] = OnHouse(x, y) ? House : OnPrompt(x, y) ? Prompt : Background;
            }
        }

        // The icon keeps the bitmap, so it is not disposed here.
        var bitmap = new WriteableBitmap(new PixelSize(Size, Size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (ILockedFramebuffer buffer = bitmap.Lock())
        {
            for (int y = 0; y < Size; y++)
                System.Runtime.InteropServices.Marshal.Copy((int[])(object)pixels, y * Size, buffer.Address + (y * buffer.RowBytes), Size);
        }

        return new WindowIcon(bitmap);
    }

    private static bool InsideRoundedSquare(int x, int y)
    {
        int cx = Math.Clamp(x, Corner, Size - 1 - Corner);
        int cy = Math.Clamp(y, Corner, Size - 1 - Corner);
        int dx = x - cx;
        int dy = y - cy;
        return (dx * dx) + (dy * dy) <= Corner * Corner;
    }

    // The same shapes as build/make-icons.py: the roof and the walls, then the ">" and the "_".
    private static bool OnHouse(int x, int y) =>
        Near(x, y, 12, 31, 32, 13, 2.75) || Near(x, y, 32, 13, 52, 31, 2.75)
        || Near(x, y, 17, 32, 17, 50, 2.75) || Near(x, y, 17, 50, 47, 50, 2.75) || Near(x, y, 47, 50, 47, 32, 2.75);

    private static bool OnPrompt(int x, int y) =>
        Near(x, y, 26, 31, 32, 36.5, 2.25) || Near(x, y, 32, 36.5, 26, 42, 2.25) || Near(x, y, 35, 42, 39, 42, 2.25);

    private static bool Near(double x, double y, double ax, double ay, double bx, double by, double reach)
    {
        double dx = bx - ax, dy = by - ay;
        double along = Math.Clamp((((x - ax) * dx) + ((y - ay) * dy)) / ((dx * dx) + (dy * dy)), 0, 1);
        double px = x - ax - (along * dx), py = y - ay - (along * dy);
        return (px * px) + (py * py) <= reach * reach;
    }
}
