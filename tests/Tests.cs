using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Linq;

namespace InputSplice
{
    static class Tests
    {
        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void MouseTest()
        {
            int[] messages = { 0x201, 0x204, 0x207, 0x20b, 0x20b };
            string[] buttons = { "left", "right", "middle", "x1", "x2" };
            for (int i = 0; i < buttons.Length; i++)
            {
                var down = Input.MouseEvent(messages[i], i == 4 ? 2 : 1, -12, 4);
                var up = Input.MouseEvent(messages[i] + 1, i == 4 ? 2 : 1, -12, 4);
                Assert(down.key == buttons[i] && down.state == "down" && up.key == down.key && up.state == "up", "Mouse button");
                Assert(down.desktop_x == -12 && down.desktop_y == 4, "Mouse coordinates");
            }
            Assert(Input.MouseEvent(0x20a, -120, 0, 0).scroll_delta == -120, "Vertical wheel");
            Assert(Input.MouseEvent(0x20e, 120, 0, 0).type == "scroll_horizontal", "Horizontal wheel");
            Assert(Input.MouseEvent(0x200, 0, 0, 0).type == "move", "Movement");
            Console.WriteLine("PASS mouse buttons, wheels, movement");
        }

        static void LogTest(string root)
        {
            var bounds = new Rectangle(-1920, 120, 1920, 1080);
            long ms = Stopwatch.Frequency / 1000;
            long down = (long)Math.Round(Stopwatch.Frequency * 0.0201234m);
            long up = (long)Math.Round(Stopwatch.Frequency * 0.1207896m);
            using (var log = new EventLog(root, bounds, 20))
            {
                log.Append(new InputEvent { type = "move", desktop_x = -1920, desktop_y = 120 }, 0);
                log.Append(new InputEvent { type = "move", desktop_x = -1900, desktop_y = 160 }, 10 * ms);
                log.Append(new InputEvent { type = "button", key = "x2", state = "down", desktop_x = -1900, desktop_y = 119 }, down);
                log.Append(new InputEvent { type = "button", key = "x2", state = "up", desktop_x = -1900, desktop_y = 119 }, up);
                log.Append(new InputEvent { type = "scroll_horizontal", scroll_delta = -120 }, 130 * ms);
                log.Append(new InputEvent { type = "key", key = "A", state = "down" }, 140 * ms);
                log.Append(new InputEvent { type = "key", key = "A", state = "down" }, 150 * ms);
                log.Append(new InputEvent { type = "key", key = "A", state = "up" }, 200 * ms);
                log.Append(new InputEvent { type = "key", key = "B", state = "up" }, 210 * ms);
            }
            string json = File.ReadAllText(Path.Combine(root, "events.json"));
            var events = new JavaScriptSerializer().Deserialize<InputEvent[]>(json);
            Assert(json.Contains("\"timestamp_ms\":120.790") && json.Contains("\"timestamp_s\":0.120790"), "JSON precision");
            Assert(events.Length == 8 && events[7].id == 8, "Event order or sampling");
            Assert(events[1].x == 20 && events[1].y == -1 && events[0].x == 0, "Monitor coordinates");
            Assert(events[1].timestamp_ms == 20.123m && events[1].delta_ms == 20.123m, "Press timing");
            Assert(events[2].timestamp_ms == 120.790m && events[2].timestamp_s == 0.120790m, "Release timestamp");
            Assert(events[2].hold_ms == 100.666m && events[2].delta_ms == 100.666m, "Raw tick differences");
            Assert(events[3].scroll_delta == -120 && events[6].hold_ms == 60 && events[7].hold_ms == null, "Scroll or key timing");
            var rows = File.ReadAllLines(Path.Combine(root, "events.csv"));
            Assert(rows.Length == 9 && rows.All(s => s.Split(',').Length == 16), "CSV fields");
            for (int i = 0; i < events.Length; i++)
            {
                var e = events[i];
                var fields = rows[i + 1].Split(',');
                Assert(fields[1] == e.timestamp_ms.ToString("F3", CultureInfo.InvariantCulture) &&
                       fields[2] == e.timestamp_s.ToString("F6", CultureInfo.InvariantCulture) &&
                       fields[3] == e.delta_ms.ToString("F3", CultureInfo.InvariantCulture) &&
                       fields[12] == string.Format(CultureInfo.InvariantCulture, "{0:F3}", e.hold_ms), "JSON/CSV timing");
            }
            Console.WriteLine("PASS JSON, CSV, fractional timing, repeat, sampling, negative monitor origin");
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);

        static void SessionTest(string root)
        {
            var ready = new ManualResetEvent(false);
            var done = new ManualResetEvent(false);
            Exception error = null;
            var screen = Screen.PrimaryScreen;
            var recording = new Recording(root, screen.DeviceName, screen.Bounds, 30, 0, () => ready.Set(),
                ex => { error = ex; done.Set(); });
            recording.Start();
            Assert(WaitHandle.WaitAny(new WaitHandle[] { ready, done }, 10000) == 0, "Session start: " + error);
            keybd_event(0x87, 0, 0, IntPtr.Zero);
            Thread.Sleep(80);
            keybd_event(0x87, 0, 2, IntPtr.Zero);
            Thread.Sleep(900);
            recording.Stop();
            Assert(done.WaitOne(15000) && error == null, "Session end: " + error);
            var files = Directory.GetFiles(recording.DirectoryPath);
            Assert(files.Length == 4, "Session outputs");
            foreach (var path in files)
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            var events = new JavaScriptSerializer().Deserialize<InputEvent[]>(File.ReadAllText(Path.Combine(recording.DirectoryPath, "events.json")));
            var keys = events.Where(e => e.vk == 0x87).ToArray();
            Assert(keys.Length == 2 && keys[0].state == "down" && keys[1].state == "up" && keys[1].hold_ms >= 50, "Keyboard hook");
            Assert(!events.Any(e => e.type == "move"), "Disabled movement");
            Console.WriteLine("PASS live session, keyboard hook, files closed: " + recording.DirectoryPath);
        }

        static void Main(string[] args)
        {
            Program.Dpi();
            string root = Path.Combine(args[0], Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            MouseTest();
            var culture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                LogTest(root);
            }
            finally { Thread.CurrentThread.CurrentCulture = culture; }
            SessionTest(root);
            foreach (int fps in new[] { 30, 60, 120 })
            {
                string path = Path.Combine(root, fps + ".mp4");
                using (var video = new Video(path, new Rectangle(0, 0, 640, 360), fps))
                {
                    for (int i = 0; i < fps; i++)
                    {
                        video.Capture();
                        video.WriteFrame((i + 1L) * 10000000 / fps);
                    }
                }
                Assert(new FileInfo(path).Length > 1000, "Empty video");
                Console.WriteLine(path);
            }
        }
    }
}
