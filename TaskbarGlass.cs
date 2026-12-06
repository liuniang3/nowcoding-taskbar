using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NowCodingQuotaTray
{
    // Let the existing taskbar backdrop show through a single rounded surface.
    // A second Desktop Acrylic window draws a rectangular plate outside our shape.
    internal static class TaskbarGlass
    {
        private const int SystemBackdrop = 38, RedirectionBitmapAlpha = 39, NoBackdrop = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapHeader
        {
            internal uint Size;
            internal int Width, Height;
            internal ushort Planes, BitsPerPixel;
            internal uint Compression, ImageSize;
            internal int HorizontalDpi, VerticalDpi;
            internal uint ColorsUsed, ColorsImportant;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("gdi32.dll")]
        private static extern int SetDIBitsToDevice(IntPtr context, int x, int y, uint width, uint height,
            int sourceX, int sourceY, uint firstScan, uint scanLines, IntPtr bits, ref BitmapHeader info, uint usage);

        private static int Attribute(IntPtr window, int attribute, int value)
        {
            return DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
        }

        internal static bool TryEnable(IntPtr window)
        {
            if (Attribute(window, RedirectionBitmapAlpha, 1) < 0) return false; // Windows 11 24H2 or later.
            Attribute(window, SystemBackdrop, NoBackdrop);
            return true;
        }

        internal static bool CopyPixels(Graphics target, Bitmap source)
        {
            int width = source.Width, height = source.Height;
            var pixels = source.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                if (pixels.Stride != width * 4) return false;
                var header = new BitmapHeader { Size = (uint)Marshal.SizeOf(typeof(BitmapHeader)), Width = width,
                    Height = -height, Planes = 1, BitsPerPixel = 32 };
                var context = target.GetHdc();
                try { return SetDIBitsToDevice(context, 0, 0, (uint)width, (uint)height, 0, 0, 0, (uint)height, pixels.Scan0, ref header, 0) != 0; }
                finally { target.ReleaseHdc(context); }
            }
            finally { source.UnlockBits(pixels); }
        }
    }
}
