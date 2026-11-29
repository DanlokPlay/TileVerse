using System;
using System.Runtime.InteropServices;
using UnityEngine;

internal static class WindowsCursorImage
{
    public static Sprite LoadArrow()
    {
        var cursor = LoadCursor(IntPtr.Zero, new IntPtr(32512));
        if (cursor == IntPtr.Zero || !GetIconInfo(cursor, out var info)) return null;
        try
        {
            var monochrome = info.color == IntPtr.Zero;
            var source = monochrome ? info.mask : info.color;
            var size = Marshal.SizeOf<Bitmap>();
            if (GetObject(source, size, out var bitmap) != size) return null;
            var width = bitmap.width;
            var height = monochrome ? bitmap.height / 2 : bitmap.height;
            if (width <= 0 || height <= 0 || width > 512 || height > 512) return null;
            var pixels = Draw(cursor, width, height);
            if (pixels == null) return null;

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.name = "Windows Arrow";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var pivot = new Vector2((float)info.x / width, 1f - (float)info.y / height);
            var sprite = Sprite.Create(texture, new Rect(0, 0, width, height), pivot, 100, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            return sprite;
        }
        finally
        {
            if (info.mask != IntPtr.Zero) DeleteObject(info.mask);
            if (info.color != IntPtr.Zero) DeleteObject(info.color);
        }
    }

    private static Color32[] Draw(IntPtr cursor, int width, int height)
    {
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return null;
        var bitmap = IntPtr.Zero;
        var previous = IntPtr.Zero;
        try
        {
            var header = new BitmapHeader
            {
                size = Marshal.SizeOf<BitmapHeader>(), width = width, height = height, planes = 1, bits = 32
            };
            bitmap = CreateDIBSection(dc, ref header, 0, out var buffer, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero) return null;
            previous = SelectObject(dc, bitmap);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return null;

            var black = DrawOn(dc, cursor, buffer, width, height, 0);
            var white = DrawOn(dc, cursor, buffer, width, height, 255);
            if (black == null || white == null) return null;
            var pixels = new Color32[width * height];
            for (var i = 0; i < pixels.Length; i++)
            {
                var index = i * 4;
                // The two backgrounds recover alpha even for legacy AND/XOR cursor masks.
                var alpha = Mathf.Clamp(255 - (white[index + 1] - black[index + 1]), 0, 255);
                if (alpha == 0) continue;
                pixels[i] = new Color32(
                    Unmultiply(black[index + 2], alpha), Unmultiply(black[index + 1], alpha),
                    Unmultiply(black[index], alpha), (byte)alpha);
            }
            return pixels;
        }
        finally
        {
            if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(dc, previous);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    private static byte[] DrawOn(IntPtr dc, IntPtr cursor, IntPtr buffer, int width, int height, byte color)
    {
        var bytes = new byte[width * height * 4];
        if (color != 0) Array.Fill(bytes, color);
        Marshal.Copy(bytes, 0, buffer, bytes.Length);
        if (!DrawIconEx(dc, 0, 0, cursor, width, height, 0, IntPtr.Zero, 3)) return null;
        GdiFlush();
        Marshal.Copy(buffer, bytes, 0, bytes.Length);
        return bytes;
    }

    private static byte Unmultiply(byte value, int alpha) => (byte)Mathf.Min(255, (value * 255 + alpha / 2) / alpha);

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int isIcon;
        public int x, y;
        public IntPtr mask, color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int type, width, height, widthBytes;
        public ushort planes, bits;
        public IntPtr data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int size, width, height;
        public ushort planes, bits;
        public int compression, imageSize, xResolution, yResolution, colors, importantColors;
    }

    [DllImport("user32.dll", EntryPoint = "LoadCursorW", ExactSpelling = true)]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursorName);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr cursor, out IconInfo info);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr cursor, int width, int height,
        uint frame, IntPtr brush, uint flags);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW", ExactSpelling = true)]
    private static extern int GetObject(IntPtr handle, int size, out Bitmap bitmap);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header, uint usage,
        out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();
}
