using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace InputSplice
{
    sealed class InputEvent
    {
        public long id;
        public decimal timestamp_ms, timestamp_s, delta_ms;
        public string type, key, state;
        public int? x, y, desktop_x, desktop_y, scroll_delta, vk, scan_code;
        public decimal? hold_ms;
        public bool? extended;
    }

    sealed class MouseSampler
    {
        readonly int hz;
        long lastMove = -1;

        public MouseSampler(int hz) { this.hz = hz; }

        public bool Accept(int message, long ticks)
        {
            if (message != 0x200) return true;
            if (hz == 0 || (lastMove >= 0 && (ticks - lastMove) * hz < Stopwatch.Frequency)) return false;
            lastMove = ticks;
            return true;
        }
    }

    sealed class EventLog : IDisposable
    {
        const string Header = "id,timestamp_ms,timestamp_s,delta_ms,type,key,state,x,y,desktop_x,desktop_y,scroll_delta,hold_ms,vk,scan_code,extended";
        readonly StreamWriter json, csv;
        readonly AiLog ai;
        readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        readonly Dictionary<string, long> pressed = new Dictionary<string, long>();
        readonly Rectangle bounds;
        readonly Size videoSize;
        long previousTicks;
        public long Count { get; private set; }

        public EventLog(string directory, Rectangle bounds, Size video, int fps)
        {
            this.bounds = new Rectangle(bounds.Location, Display.CaptureSize(bounds));
            videoSize = video;
            json = new StreamWriter(Path.Combine(directory, "events.json"));
            try
            {
                csv = new StreamWriter(Path.Combine(directory, "events.csv"));
                csv.WriteLine(Header);
                json.WriteLine("[");
                ai = new AiLog(directory, this.bounds, video, fps);
            }
            catch { json.Dispose(); if (csv != null) csv.Dispose(); throw; }
        }

        static decimal Milliseconds(long ticks)
        {
            return Math.Round(ticks * 1000000m / Stopwatch.Frequency) * 0.001m;
        }

        public void Append(InputEvent e, long ticks)
        {
            e.timestamp_ms = Milliseconds(ticks);
            e.timestamp_s = e.timestamp_ms * 0.001m;
            e.delta_ms = Milliseconds(ticks - previousTicks);
            previousTicks = ticks;
            if (e.desktop_x.HasValue)
            {
                e.x = Display.VideoPixel(e.desktop_x.Value - bounds.X, bounds.Width, videoSize.Width);
                e.y = Display.VideoPixel(e.desktop_y.Value - bounds.Y, bounds.Height, videoSize.Height);
            }
            if (e.state != null)
            {
                string identity = e.type + e.key + "/" + e.scan_code + "/" + e.extended;
                long start;
                if (e.state == "down")
                {
                    if (!pressed.ContainsKey(identity)) pressed.Add(identity, ticks);
                }
                else if (pressed.TryGetValue(identity, out start))
                {
                    e.hold_ms = Milliseconds(ticks - start);
                    pressed.Remove(identity);
                }
            }
            if (Count > 0) json.WriteLine(",");
            e.id = ++Count;
            json.Write("  " + serializer.Serialize(e));
            string key = e.key != null && e.key.Contains(",") ? "\"" + e.key + "\"" : e.key;
            csv.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0},{1:0.000},{2:0.000000},{3:0.000},{4},{5},{6},{7},{8},{9},{10},{11},{12:0.000},{13},{14},{15}",
                e.id, e.timestamp_ms, e.timestamp_s, e.delta_ms, e.type, key, e.state,
                e.x, e.y, e.desktop_x, e.desktop_y, e.scroll_delta, e.hold_ms, e.vk, e.scan_code, e.extended));
            ai.Append(e);
        }

        public void Dispose()
        {
            using (ai)
            using (csv)
            using (json) json.WriteLine("\n]");
        }
    }

    sealed class Input : IDisposable
    {
        delegate IntPtr Hook(int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int type, Hook callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, int message, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern int GetMessage(out NativeMessage msg, IntPtr window, int min, int max);
        [DllImport("user32.dll")] static extern bool PeekMessage(out NativeMessage msg, IntPtr window, int min, int max, int remove);

        [StructLayout(LayoutKind.Sequential)]
        struct NativeMessage
        {
            public IntPtr window;
            public int message;
            public IntPtr wParam, lParam;
            public int time, x, y, reserved;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

        readonly Hook keyboard, mouse;
        readonly MouseSampler sampler;
        readonly Stopwatch clock;
        readonly Thread listener, consumer;
        readonly EventLog log;
        readonly Action<Exception> failed;
        readonly ManualResetEvent stop;
        readonly object gate;
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        readonly BlockingCollection<KeyValuePair<long, InputEvent>> queue = new BlockingCollection<KeyValuePair<long, InputEvent>>(65536);
        uint threadId;
        Exception error;
        public long Count { get { return log.Count; } }

        public Input(EventLog log, Stopwatch clock, Action<Exception> failed, ManualResetEvent stop, object gate,
            int movementHz, bool recordKeyboard)
        {
            this.log = log;
            this.clock = clock;
            this.failed = failed;
            this.stop = stop;
            this.gate = gate;
            sampler = new MouseSampler(movementHz);
            if (recordKeyboard) keyboard = Keyboard;
            mouse = Mouse;
            listener = new Thread(Listen) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            consumer = new Thread(Consume) { IsBackground = true };
        }

        public void Start()
        {
            consumer.Start();
            listener.Start();
            ready.WaitOne();
            if (error != null) throw error;
        }

        void Listen()
        {
            IntPtr key = IntPtr.Zero, pointer = IntPtr.Zero;
            try
            {
                NativeMessage msg;
                PeekMessage(out msg, IntPtr.Zero, 0, 0, 0);
                threadId = GetCurrentThreadId();
                IntPtr module = GetModuleHandle(null);
                if (keyboard != null)
                {
                    key = SetWindowsHookEx(13, keyboard, module, 0);
                    if (key == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                }
                pointer = SetWindowsHookEx(14, mouse, module, 0);
                if (pointer == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                lock (gate)
                {
                    if (stop.WaitOne(0)) return;
                    clock.Start();
                }
                ready.Set();
                int result;
                do { result = GetMessage(out msg, IntPtr.Zero, 0, 0); } while (result > 0);
                if (result < 0) throw new InvalidOperationException("Input message loop failed.");
            }
            catch (Exception ex) { error = ex; failed(ex); }
            finally
            {
                if (key != IntPtr.Zero) UnhookWindowsHookEx(key);
                if (pointer != IntPtr.Zero) UnhookWindowsHookEx(pointer);
                ready.Set();
                queue.CompleteAdding();
            }
        }

        void Consume()
        {
            try
            {
                using (log)
                    foreach (var item in queue.GetConsumingEnumerable()) log.Append(item.Value, item.Key);
            }
            catch (Exception ex) { failed(ex); }
        }

        void Send(InputEvent e, long ticks)
        {
            if (!queue.TryAdd(new KeyValuePair<long, InputEvent>(ticks, e)))
                failed(new IOException("Input queue full. Recording stopped."));
        }

        IntPtr Keyboard(int code, IntPtr message, IntPtr data)
        {
            if (code == 0 && clock.IsRunning)
            {
                long ticks = clock.ElapsedTicks;
                int vk = Marshal.ReadInt32(data);
                int flags = Marshal.ReadInt32(data, 8);
                Send(new InputEvent {
                    type = "key", key = ((Keys)vk).ToString(), vk = vk,
                    scan_code = Marshal.ReadInt32(data, 4), extended = (flags & 1) != 0,
                    state = (flags & 128) == 0 ? "down" : "up"
                }, ticks);
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        IntPtr Mouse(int code, IntPtr message, IntPtr data)
        {
            if (code == 0 && clock.IsRunning)
            {
                long ticks = clock.ElapsedTicks;
                int kind = message.ToInt32();
                if (sampler.Accept(kind, ticks))
                {
                    var e = MouseEvent(kind, Marshal.ReadInt16(data, 10),
                        Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
                    if (e.type != null) Send(e, ticks);
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        internal static InputEvent MouseEvent(int kind, int value, int x, int y)
        {
            var e = new InputEvent { desktop_x = x, desktop_y = y };
            switch (kind)
            {
                case 0x200: e.type = "move"; break;
                case 0x20a: case 0x20e:
                    e.type = kind == 0x20a ? "scroll" : "scroll_horizontal";
                    e.scroll_delta = value;
                    break;
                case 0x201: case 0x202: e.key = "left"; break;
                case 0x204: case 0x205: e.key = "right"; break;
                case 0x207: case 0x208: e.key = "middle"; break;
                case 0x20b: case 0x20c: e.key = value == 1 ? "x1" : "x2"; break;
            }
            if (e.key != null)
            {
                e.type = "button";
                e.state = kind == 0x201 || kind == 0x204 || kind == 0x207 || kind == 0x20b ? "down" : "up";
            }
            return e;
        }

        public void Dispose()
        {
            clock.Stop();
            if (listener.IsAlive)
            {
                PostThreadMessage(threadId, 0x12, IntPtr.Zero, IntPtr.Zero);
                listener.Join();
            }
            consumer.Join();
            queue.Dispose();
            ready.Dispose();
        }
    }
}
