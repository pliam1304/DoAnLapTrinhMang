using System.Runtime.InteropServices;

namespace QuanLyPhongMay.Agent.Capture;

internal static class WindowsDesktopCapture
{
    public static byte[]? TryCaptureJpeg(int maxWidth, int quality)
    {
        if (!OperatingSystem.IsWindows()) return null;
        int sourceWidth = GetSystemMetrics(0);
        int sourceHeight = GetSystemMetrics(1);
        if (sourceWidth <= 0 || sourceHeight <= 0) return null;
        int width = Math.Min(sourceWidth, maxWidth);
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
            bitmap = CreateCompatibleBitmap(desktop, sourceWidth, sourceHeight);
            if (bitmap == IntPtr.Zero) return null;
            previous = SelectObject(memory, bitmap);
            if (previous == IntPtr.Zero) return null;
            if (!BitBlt(memory, 0, 0, sourceWidth, sourceHeight, desktop, 0, 0, 0x00CC0020)) return null;
            SelectObject(memory, previous);
            previous = IntPtr.Zero;

            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = sourceWidth,
                    Height = -sourceHeight,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0
                }
            };
            byte[] bgra = new byte[checked(sourceWidth * sourceHeight * 4)];
            if (GetDIBits(memory, bitmap, 0, (uint)sourceHeight, bgra, ref info, 0) == 0) return null;
            byte[] rgb = new byte[checked(width * height * 3)];
            for (int y = 0; y < height; y++)
            {
                int sourceY = y * sourceHeight / height;
                for (int x = 0; x < width; x++)
                {
                    int source = (sourceY * sourceWidth + x * sourceWidth / width) * 4;
                    int target = (y * width + x) * 3;
                    rgb[target] = bgra[source + 2];
                    rgb[target + 1] = bgra[source + 1];
                    rgb[target + 2] = bgra[source];
                }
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
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BitmapInfo info, uint usage);
}
