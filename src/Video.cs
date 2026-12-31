using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace InputSplice
{
    sealed class Video : IDisposable
    {
        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")] static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(int length, out IntPtr buffer);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
        static extern int MFCreateSinkWriterFromURL(string path, IntPtr stream, IntPtr attributes, out IntPtr writer);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr previous);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dest, int x, int y, int width, int height,
            IntPtr source, int sx, int sy, int sourceWidth, int sourceHeight, int op);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, int[] info, int usage, out IntPtr pixels, IntPtr section, int offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dc, int x, int y, int width, int height, IntPtr source, int sx, int sy, int op);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr cursor, out IconInfo info);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] static extern void Copy(IntPtr dest, IntPtr src, IntPtr length);

        [StructLayout(LayoutKind.Sequential)]
        struct CursorInfo { public int size, flags; public IntPtr cursor; public int x, y; }
        [StructLayout(LayoutKind.Sequential)]
        struct IconInfo { public int icon, x, y; public IntPtr mask, color; }

        delegate int Call(IntPtr obj);
        delegate int SetGuid(IntPtr obj, ref Guid key, ref Guid value);
        delegate int SetNumber(IntPtr obj, ref Guid key, long value);
        delegate int AddStream(IntPtr obj, IntPtr type, out int stream);
        delegate int InputType(IntPtr obj, int stream, IntPtr type, IntPtr attributes);
        delegate int Write(IntPtr obj, int stream, IntPtr sample);
        delegate int SetValue(IntPtr obj, long value);
        delegate int AddBuffer(IntPtr obj, IntPtr buffer);
        delegate int Lock(IntPtr obj, out IntPtr pixels, IntPtr max, IntPtr current);

        static T Method<T>(IntPtr obj, int index) where T : class
        {
            IntPtr slot = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), index * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(slot, typeof(T));
        }

        static void Check(int result) { Marshal.ThrowExceptionForHR(result); }
        static void Release(IntPtr obj) { if (obj != IntPtr.Zero) Marshal.Release(obj); }
        static void GuidValue(IntPtr type, string name, string value)
        {
            Guid key = new Guid(name), data = new Guid(value);
            Check(Method<SetGuid>(type, 24)(type, ref key, ref data));
        }

        static void Number(IntPtr type, string name, long value, bool wide)
        {
            Guid key = new Guid(name);
            Check(Method<SetNumber>(type, wide ? 22 : 21)(type, ref key, value));
        }

        readonly Rectangle bounds;
        readonly Size sourceSize;
        readonly int fps, bytes;
        public readonly int Width, Height;
        IntPtr writer, screen, dc, bitmap, previous, pixels;
        IntPtr captureDC, captureBitmap, capturePrevious;
        int stream;
        bool started, writing;
        public long Frames, Repeated, FirstCapture, LastCapture, MaxCaptureTicks;

        IntPtr MediaType(bool output)
        {
            IntPtr type;
            Check(MFCreateMediaType(out type));
            try
            {
                GuidValue(type, "48eba18e-f8c9-4687-bf11-0a74c9f96a8f", "73646976-0000-0010-8000-00aa00389b71");
                GuidValue(type, "f7e34c9a-42e8-4714-b74b-cb29d72c35e5", output ?
                    "34363248-0000-0010-8000-00aa00389b71" : "00000016-0000-0010-8000-00aa00389b71");
                Number(type, "1652c33d-d6b2-4012-b834-72030849a37d", ((long)Width << 32) | (uint)Height, true);
                Number(type, "c459a2e8-3d2c-4e44-b132-fee5156c7bb0", ((long)fps << 32) | 1, true);
                Number(type, "c6376a1e-8d0a-4027-be45-6d9a0ad39bb6", (1L << 32) | 1, true);
                Number(type, "e2724bb8-e676-4806-b4b2-a8d6efb44ccd", 2, false);
                if (output)
                    Number(type, "20332624-fb0d-4d9e-bd0d-cbf6786c102e", Math.Min(80000000L, Math.Max(2000000L, (long)Width * Height * fps / 8)), false);
                else
                    Number(type, "644b4e48-1e02-4516-b0eb-c01ca9d49ac6", Width * 4, false);
                return type;
            }
            catch { Release(type); throw; }
        }

        public Video(string path, Rectangle bounds, int fps, int maxHeight = 0)
        {
            this.bounds = bounds;
            this.fps = fps;
            sourceSize = Display.CaptureSize(bounds);
            Size output = Display.VideoSize(sourceSize, maxHeight);
            Width = output.Width;
            Height = output.Height;
            bytes = checked(Width * Height * 4);
            try
            {
                Check(MFStartup(0x20070, 0));
                started = true;
                Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out writer));
                IntPtr type = MediaType(true);
                try { Check(Method<AddStream>(writer, 3)(writer, type, out stream)); }
                finally { Release(type); }
                type = MediaType(false);
                try { Check(Method<InputType>(writer, 4)(writer, stream, type, IntPtr.Zero)); }
                finally { Release(type); }
                Check(Method<Call>(writer, 5)(writer));
                writing = true;
                screen = GetDC(IntPtr.Zero);
                dc = CreateCompatibleDC(screen);
                int[] header = { 40, Width, -Height, 0x200001, 0, bytes, 0, 0, 0, 0 };
                bitmap = CreateDIBSection(dc, header, 0, out pixels, IntPtr.Zero, 0);
                if (screen == IntPtr.Zero || dc == IntPtr.Zero || bitmap == IntPtr.Zero)
                    throw new InvalidOperationException("Cannot allocate screen capture buffer.");
                previous = SelectObject(dc, bitmap);
                if (previous == IntPtr.Zero) throw new InvalidOperationException("Cannot select capture buffer.");
                captureDC = dc;
                if (output != sourceSize)
                {
                    captureDC = CreateCompatibleDC(screen);
                    captureBitmap = CreateCompatibleBitmap(screen, sourceSize.Width, sourceSize.Height);
                    if (captureDC == IntPtr.Zero || captureBitmap == IntPtr.Zero)
                        throw new InvalidOperationException("Cannot allocate the full-size frame.");
                    capturePrevious = SelectObject(captureDC, captureBitmap);
                    if (capturePrevious == IntPtr.Zero || SetStretchBltMode(dc, 4) == 0 || !SetBrushOrgEx(dc, 0, 0, IntPtr.Zero))
                        throw new InvalidOperationException("Cannot initialize video scaling.");
                }
            }
            catch { Dispose(); throw; }
        }

        public void Capture()
        {
            Capture(screen, bounds.X, bounds.Y);
        }

        internal void Capture(IntPtr source, int x, int y)
        {
            if (!BitBlt(captureDC, 0, 0, sourceSize.Width, sourceSize.Height, source, x, y, 0x40cc0020))
                throw new InvalidOperationException("Screen capture failed.");
            CursorInfo cursor = new CursorInfo { size = Marshal.SizeOf(typeof(CursorInfo)) };
            IconInfo icon;
            if (source == screen && GetCursorInfo(ref cursor) && cursor.flags == 1 && GetIconInfo(cursor.cursor, out icon))
            {
                DrawIconEx(captureDC, cursor.x - x - icon.x, cursor.y - y - icon.y, cursor.cursor, 0, 0, 0, IntPtr.Zero, 3);
                DeleteObject(icon.mask);
                if (icon.color != IntPtr.Zero) DeleteObject(icon.color);
            }
            if (captureDC != dc && !StretchBlt(dc, 0, 0, Width, Height, captureDC, 0, 0, sourceSize.Width, sourceSize.Height, 0xcc0020))
                throw new InvalidOperationException("Video scaling failed.");
            GdiFlush();
        }

        public void WriteFrame(long end)
        {
            IntPtr sample, buffer;
            Check(MFCreateSample(out sample));
            try
            {
                Check(MFCreateMemoryBuffer(bytes, out buffer));
                try
                {
                    IntPtr data;
                    Check(Method<Lock>(buffer, 3)(buffer, out data, IntPtr.Zero, IntPtr.Zero));
                    Copy(data, pixels, new IntPtr(bytes));
                    Check(Method<Call>(buffer, 4)(buffer));
                    Check(Method<SetValue>(buffer, 6)(buffer, bytes));
                    Check(Method<AddBuffer>(sample, 42)(sample, buffer));
                }
                finally { Release(buffer); }
                long start = Frames * 10000000 / fps;
                Check(Method<SetValue>(sample, 36)(sample, start));
                Check(Method<SetValue>(sample, 38)(sample, end - start));
                Check(Method<Write>(writer, 6)(writer, stream, sample));
                Frames++;
            }
            finally { Release(sample); }
        }

        public void Run(Stopwatch clock, ManualResetEvent stop, object gate, Action checkSession)
        {
            long nextCheck = 2 * Stopwatch.Frequency;
            while (true)
            {
                long target = Frames * Stopwatch.Frequency / fps;
                long now = clock.ElapsedTicks;
                if (stop.WaitOne(0))
                {
                    long end = clock.ElapsedTicks;
                    if (Frames == 0 || target >= end) break;
                    Repeated++;
                    WriteFrame(Math.Max(1, Math.Min((Frames + 1) * 10000000 / fps, end * 10000000 / Stopwatch.Frequency)));
                    continue;
                }
                if (now >= nextCheck)
                {
                    checkSession();
                    nextCheck = clock.ElapsedTicks + 2 * Stopwatch.Frequency;
                    continue;
                }
                if (now < target)
                {
                    int delay = (int)((target - now) * 1000 / Stopwatch.Frequency);
                    if (delay > 0) stop.WaitOne(delay);
                    else Thread.Yield();
                    continue;
                }
                if (Frames > 0 && now >= (Frames + 1) * Stopwatch.Frequency / fps) Repeated++;
                else
                {
                    lock (gate)
                    {
                        if (stop.WaitOne(0)) continue;
                        try { Capture(); }
                        catch (InvalidOperationException)
                        {
                            checkSession();
                            if (stop.WaitOne(0)) continue;
                            throw;
                        }
                        LastCapture = clock.ElapsedTicks;
                    }
                    if (Frames == 0) FirstCapture = LastCapture;
                    MaxCaptureTicks = Math.Max(MaxCaptureTicks, LastCapture - now);
                }
                WriteFrame((Frames + 1) * 10000000 / fps);
            }
        }

        public void Dispose()
        {
            if (capturePrevious != IntPtr.Zero) SelectObject(captureDC, capturePrevious);
            if (captureBitmap != IntPtr.Zero) DeleteObject(captureBitmap);
            if (captureDC != IntPtr.Zero && captureDC != dc) DeleteDC(captureDC);
            if (previous != IntPtr.Zero) SelectObject(dc, previous);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
            int result = writing && Frames > 0 ? Method<Call>(writer, 11)(writer) : 0;
            Release(writer);
            if (started) MFShutdown();
            Check(result);
        }
    }
}
