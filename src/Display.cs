using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace InputSplice
{
    static class Display
    {
        [StructLayout(LayoutKind.Explicit, Size = 220)]
        struct DevModeW
        {
            [FieldOffset(68)] public ushort Size;
            [FieldOffset(76)] public int X;
            [FieldOffset(80)] public int Y;
            [FieldOffset(172)] public int Width;
            [FieldOffset(176)] public int Height;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string device, int mode, ref DevModeW settings);

        public static bool Matches(string device, Rectangle bounds)
        {
            var mode = new DevModeW { Size = (ushort)Marshal.SizeOf(typeof(DevModeW)) };
            return EnumDisplaySettings(device, -1, ref mode) && mode.Width > 0 && mode.Height > 0
                && bounds == new Rectangle(mode.X, mode.Y, mode.Width, mode.Height);
        }

        public static Size CaptureSize(Rectangle bounds)
        {
            return new Size(bounds.Width & ~1, bounds.Height & ~1);
        }

        public static Size VideoSize(Size source, int height)
        {
            if (height == 0 || height >= source.Height) return source;
            int width = 2 * (int)Math.Round(source.Width * (double)height / (2 * source.Height), MidpointRounding.AwayFromZero);
            return new Size(Math.Max(2, width), height);
        }

        public static int VideoPixel(int coordinate, int source, int target)
        {
            return (int)Math.Floor((double)coordinate * target / source);
        }
    }
}
