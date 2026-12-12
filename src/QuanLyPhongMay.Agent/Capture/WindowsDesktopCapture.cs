using System.Runtime.InteropServices;

namespace QuanLyPhongMay.Agent.Capture;

internal static class WindowsDesktopCapture
{
    public static byte[]? TryCaptureJpeg(int maxWidth, int maxHeight, int quality)
    {
        if (!OperatingSystem.IsWindows()) return null;
        int sourceWidth = GetSystemMetrics(0);
        int sourceHeight = GetSystemMetrics(1);
        if (sourceWidth <= 0 || sourceHeight <= 0) return null;
        int width = Math.Max(1, Math.Min(Math.Min(sourceWidth, maxWidth),
            (int)((long)maxHeight * sourceWidth / sourceHeight)));
        int height = Math.Max(1, (int)((long)sourceHeight * width / sourceWidth));
        IntPtr desktop = GetDC(IntPtr.Zero);
        if (desktop == IntPtr.Zero) return null;
        IntPtr memory = IntPtr.Zero;
        IntPtr bitmap = IntPtr.Zero;
        IntPtr previous = IntPtr.Zero;
        try
        {
            memory = CreateCompatibleDC(desktop);
            if (memory == IntPtr.Zero) return null;
            bitmap = CreateCompatibleBitmap(desktop, width, height);
            if (bitmap == IntPtr.Zero) return null;
            previous = SelectObject(memory, bitmap);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1))
            {
                previous = IntPtr.Zero;
                return null;
            }
            // Resize in GDI before copying pixels to managed memory.
            SetStretchBltMode(memory, 3);
            if (!StretchBlt(memory, 0, 0, width, height, desktop, 0, 0, sourceWidth, sourceHeight, 0x00CC0020))
            {
                return null;
            }
            SelectObject(memory, previous);
            previous = IntPtr.Zero;

            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0
                }
            };
            byte[] bgra = new byte[checked(width * height * 4)];
            if (GetDIBits(memory, bitmap, 0, (uint)height, bgra, ref info, 0) != height) return null;
            byte[] rgb = new byte[checked(width * height * 3)];
            for (int source = 0, target = 0; source < bgra.Length; source += 4, target += 3)
            {
                rgb[target] = bgra[source + 2];
                rgb[target + 1] = bgra[source + 1];
                rgb[target + 2] = bgra[source];
            }
            return SimpleJpegEncoder.EncodeRgbToJpeg(rgb, width, height, quality);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (previous != IntPtr.Zero) SelectObject(memory, previous);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, desktop);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, uint operation);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BitmapInfo info, uint usage);
}
