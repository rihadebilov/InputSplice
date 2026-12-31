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
            var off = new MouseSampler(0);
            Assert(!off.Accept(0x200, 0) && !off.Accept(0x200, Stopwatch.Frequency), "Disabled movement");
            Assert(off.Accept(0x201, 0) && off.Accept(0x20a, 0), "Clicks and wheels when movement disabled");
            var sampler = new MouseSampler(20);
            Assert(sampler.Accept(0x200, 0) && !sampler.Accept(0x200, Stopwatch.Frequency / 100)
                && sampler.Accept(0x201, 0) && sampler.Accept(0x200, (Stopwatch.Frequency + 19) / 20), "Movement rate");
            Console.WriteLine("PASS mouse buttons, wheels, pre-queue sampling");
        }

        static void LogTest(string root)
        {
            var bounds = new Rectangle(-1920, 120, 1920, 1080);
            long ms = Stopwatch.Frequency / 1000;
            long down = (long)Math.Round(Stopwatch.Frequency * 0.0201234m);
            long up = (long)Math.Round(Stopwatch.Frequency * 0.1207896m);
            using (var log = new EventLog(root, bounds, bounds.Size, 30))
            {
                log.Append(new InputEvent { type = "move", desktop_x = -1920, desktop_y = 120 }, 0);
                log.Append(new InputEvent { type = "button", key = "x2", state = "down", desktop_x = -1900, desktop_y = 119 }, down);
                log.Append(new InputEvent { type = "button", key = "x2", state = "up", desktop_x = -1900, desktop_y = 119 }, up);
                log.Append(Input.MouseEvent(0x20e, -120, -1920, 120), 130 * ms);
                log.Append(new InputEvent { type = "key", key = "Return", state = "down", vk = 13, scan_code = 28, extended = false }, 140 * ms);
                log.Append(new InputEvent { type = "key", key = "Return", state = "down", vk = 13, scan_code = 28, extended = false }, 150 * ms);
                log.Append(new InputEvent { type = "key", key = "Return", state = "up", vk = 13, scan_code = 28, extended = false }, 200 * ms);
                log.Append(new InputEvent { type = "key", key = "Return", state = "up", vk = 13, scan_code = 28, extended = true }, 210 * ms);
            }
            string json = File.ReadAllText(Path.Combine(root, "events.json"));
            var events = new JavaScriptSerializer().Deserialize<InputEvent[]>(json);
            Assert(json.Contains("\"timestamp_ms\":120.790") && json.Contains("\"timestamp_s\":0.120790"), "JSON precision");
            Assert(events.Length == 8 && events[7].id == 8, "Event order");
            Assert(events[1].x == 20 && events[1].y == -1 && events[0].x == 0, "Monitor coordinates");
            Assert(events[1].timestamp_ms == 20.123m && events[1].delta_ms == 20.123m, "Press timing");
            Assert(events[2].timestamp_ms == 120.790m && events[2].timestamp_s == 0.120790m, "Release timestamp");
            Assert(events[2].hold_ms == 100.666m && events[2].delta_ms == 100.666m, "Raw tick differences");
            Assert(events[3].scroll_delta == -120 && events[6].hold_ms == 60 && events[7].hold_ms == null, "Scroll or key timing");
            var ai = File.ReadAllLines(Path.Combine(root, "events.ai.txt"));
            int first = Array.IndexOf(ai, "Events") + 1;
            Assert(first > 0 && ai[0].Contains("1920x1080 | 30 FPS | origin -1920 120"), "AI header");
            Assert(ai[first] == "0 x0 y0" && ai[first + 2] == "0.12079 button x2 up x20 y-1 hold100.666ms dt-"
                && ai[first + 3] == "0.13 hscroll x0 y0 -120", "AI mouse and delta");
            Assert(ai[first + 6] == "0.2 key Return up hold60ms" && ai[first + 7] == "0.21 key Return.2 up"
                && ai.Contains("Return Return 13 28 False") && ai.Contains("Return.2 Return 13 28 True"), "AI key map");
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
            Console.WriteLine("PASS JSON, CSV, AI, fractional timing, repeat, negative monitor origin");
        }

        static void SettingsTest(string root)
        {
            string directory = Path.Combine(root, "preferences");
            var defaults = Settings.Load(directory);
            Assert(!defaults.RecordKeyboard && defaults.RecordMovement && defaults.HotkeyIndex == 8
                && defaults.Fps == 30 && defaults.MovementHz == 30 && !defaults.HasLastRecording(), "Defaults");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "hotkey.txt"), "5");
            var saved = Settings.Load(directory);
            Assert(saved.HotkeyIndex == 5, "Legacy shortcut");
            saved.Folder = root;
            saved.Monitor = "missing display";
            saved.Fps = 60;
            saved.VideoHeight = 720;
            saved.RecordKeyboard = true;
            saved.RecordMovement = false;
            saved.MovementHz = 120;
            saved.LastRecording = Path.Combine(root, "last session");
            Directory.CreateDirectory(saved.LastRecording);
            File.WriteAllText(Path.Combine(saved.LastRecording, "recording.mp4"), "");
            Assert(!saved.HasLastRecording(), "Incomplete recording");
            File.WriteAllText(Path.Combine(saved.LastRecording, "metadata.json"), "{}");
            saved.Save(directory);
            saved.HotkeyIndex = 11;
            saved.Save(directory);
            var loaded = Settings.Load(directory);
            Assert(loaded.Folder == root && loaded.Monitor == saved.Monitor && loaded.Fps == 60
                && loaded.MovementHz == 120 && loaded.HotkeyIndex == 11 && loaded.RecordKeyboard
                && !loaded.RecordMovement && loaded.HasLastRecording(), "Settings round trip");
            using (var form = new MainWindow(directory))
            {
                var choices = form.Controls.OfType<ComboBox>().ToArray();
                var keys = form.Controls.OfType<CheckBox>().Single(c => c.Text == "Record keyboard");
                Assert(keys.Checked && choices[0].Text.Contains("Primary") && choices[1].Text == "60"
                    && choices[2].Text == "720p" && choices[3].SelectedIndex == 11 && choices[4].Text == "120 Hz" && !choices[4].Enabled, "Restored form");
                Assert(form.Controls.OfType<LinkLabel>().Single(c => c.Text == "Open last recording").Enabled, "Last link");
                Assert(form.Controls.OfType<TextBox>().Single().Text == root, "Restored folder");
                keys.Checked = false;
                choices[1].SelectedIndex = 2;
                choices[2].SelectedIndex = 3;
                choices[4].SelectedIndex = 1;
                loaded = Settings.Load(directory);
                Assert(!loaded.RecordKeyboard && loaded.Fps == 120 && loaded.VideoHeight == 480 && loaded.MovementHz == 20
                    && loaded.LastRecording == saved.LastRecording && loaded.HasLastRecording(), "Changed preferences retain last session");
            }
            File.Delete(Path.Combine(saved.LastRecording, "recording.mp4"));
            Assert(!loaded.HasLastRecording(), "Moved recording");
            File.WriteAllText(Path.Combine(directory, "settings.json"), "{broken");
            Assert(!Settings.Load(directory).RecordKeyboard, "Damaged settings");
            File.WriteAllText(Path.Combine(directory, "settings.json"), "{\"Fps\":-1,\"MovementHz\":-5,\"HotkeyIndex\":18}");
            using (var form = new MainWindow(directory))
            {
                var choices = form.Controls.OfType<ComboBox>().ToArray();
                Assert(choices[1].Text == "30" && choices[2].Text == "Original" && choices[3].SelectedIndex == 8 && choices[4].Text == "30 Hz", "Fallback choices");
                Assert(!form.Controls.OfType<LinkLabel>().Single(c => c.Text == "Open last recording").Enabled, "No last session");
                foreach (Control child in form.Controls)
                    Assert(form.ClientRectangle.Contains(child.Bounds), "Clipped control: " + child.Text);
            }
            var area = new Rectangle(-1920, -60, 1920, 1080);
            Assert(Indicator.Constrain(area, new Size(184, 34), new Point(100, -90)) == new Point(-184, -60), "Drag limits");
            Console.WriteLine("PASS preferences, migration, keyboard toggle, last recording, UI and indicator bounds");
        }

        [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int width, int height, int op);

        static void ResolutionTest(string root)
        {
            Assert(Display.VideoSize(new Size(1280, 720), 1080) == new Size(1280, 720), "No upscaling");
            Assert(Display.VideoSize(new Size(1600, 1200), 480) == new Size(640, 480), "4:3");
            Assert(Display.VideoSize(new Size(1080, 1920), 720) == new Size(406, 720), "Portrait");
            Assert(Display.CaptureSize(new Rectangle(0, 0, 1365, 769)) == new Size(1364, 768), "Even capture size");
            var bounds = new Rectangle(-2560, 120, 2560, 1440);
            using (var image = new Bitmap(bounds.Width, bounds.Height))
            using (var graphics = Graphics.FromImage(image))
            {
                IntPtr source = graphics.GetHdc();
                try
                {
                    Assert(PatBlt(source, 0, 0, 2560, 1440, 0x42) && PatBlt(source, 610, 330, 61, 61, 0xff0062), "Test pattern");
                    foreach (int height in new[] { 0, 1080, 720, 480 })
                    {
                        string dir = Path.Combine(root, "scale-" + height);
                        Directory.CreateDirectory(dir);
                        var size = Display.VideoSize(bounds.Size, height);
                        if (height == 480) Assert(size == new Size(854, 480), "480p dimensions");
                        using (var video = new Video(Path.Combine(dir, "recording.mp4"), bounds, 30, height))
                        using (var log = new EventLog(dir, bounds, size, 30))
                        {
                            Assert(video.Width == size.Width && video.Height == size.Height, "Video dimensions");
                            video.Capture(source, 0, 0);
                            for (int i = 1; i <= 3; i++) video.WriteFrame(i * 10000000L / 30);
                            var click = Input.MouseEvent(0x201, 0, -1920, 480);
                            log.Append(click, 0);
                            Assert(click.x == size.Width / 4 && click.y == size.Height / 4 && click.desktop_x == -1920
                                && click.desktop_y == 480, "Scaled click");
                            var edge = Input.MouseEvent(0x200, 0, -1, 1559);
                            log.Append(edge, 1);
                            Assert(edge.x == size.Width - 1 && edge.y == size.Height - 1, "Bottom-right pixel");
                            var outside = Input.MouseEvent(0x20a, 120, -2561, 1560);
                            log.Append(outside, 2);
                            Assert(outside.x == -1 && outside.y == size.Height, "Outside video");
                        }
                        if (height == 480)
                        {
                            var lines = File.ReadAllLines(Path.Combine(dir, "events.ai.txt"));
                            Assert(lines.Contains("0 button left down x213 y120 r1") && lines.Any(line => line.EndsWith(" x853 y479 r7")),
                                "Scaled AI pixels preserve source offsets");
                        }
                    }
                }
                finally { graphics.ReleaseHdc(source); }
            }
            Console.WriteLine("PASS original, 1080p, 720p, 480p, aspect ratio and video coordinates");
        }

        static void DisplayTest(string root)
        {
            Assert(Program.PerMonitorDpi(), "Per-monitor DPI unavailable");
            foreach (var screen in Screen.AllScreens)
            {
                var bounds = screen.Bounds;
                Assert(Display.Matches(screen.DeviceName, bounds), "Windows display mode mismatch: " + bounds);
                var moved = bounds;
                moved.Offset(-1, 1);
                Assert(!Display.Matches(screen.DeviceName, moved), "Monitor moved");
                var resized = bounds;
                resized.Width -= 2;
                Assert(!Display.Matches(screen.DeviceName, resized), "Monitor resized");
                using (var done = new ManualResetEvent(false))
                {
                    Exception error = null;
                    var invalid = new Recording(root, screen.DeviceName, moved, 30, 0, false, delegate { },
                        ex => { error = ex; done.Set(); });
                    invalid.Start();
                    Assert(done.WaitOne(5000) && error is InvalidOperationException && !Directory.Exists(invalid.DirectoryPath),
                        "Reject stale bounds before setup");
                }
                var changed = new Recording(root, screen.DeviceName, resized, 30, 0, false, delegate { }, delegate { });
                changed.Clock.Start();
                changed.CheckDisplay();
                Assert(changed.DisplayChanged && !changed.Clock.IsRunning, "Stop on monitor change");
                Console.WriteLine("PASS per-monitor DPI, Windows mode, mismatch and change detection: " + bounds);
            }
        }

        static void StopTest(string root)
        {
            bool rejected = false;
            try { Recording.CheckStartSpace(Recording.StartSpace - 1); }
            catch (IOException) { rejected = true; }
            Assert(rejected, "Low space at start");
            Recording.CheckStartSpace(Recording.StartSpace);
            var bounds = new Rectangle(0, 0, 640, 360);
            using (var done = new ManualResetEvent(false))
            {
                Exception error = null;
                var recording = new Recording(root, "test", bounds, 30, 0, false, () => { throw new Exception("Unexpected start"); },
                    ex => { error = ex; done.Set(); });
                recording.CheckRemainingSpace(Recording.StopSpace);
                Assert(!recording.StoppedForSpace, "Enough space");
                recording.CheckRemainingSpace(Recording.StopSpace - 1);
                Assert(recording.StoppedForSpace, "Low space stop");
                recording.Start();
                Assert(done.WaitOne(5000) && error is OperationCanceledException && !Directory.Exists(recording.DirectoryPath),
                    "Stopped before setup");
                recording.Stop();
            }
            using (var stop = new ManualResetEvent(true))
            using (var video = new Video(Path.Combine(root, "cancelled.mp4"), bounds, 30))
            {
                video.Run(new Stopwatch(), stop, new object(), delegate { throw new Exception("Unexpected poll"); });
                Assert(video.Frames == 0 && video.Repeated == 0, "No capture after stop");
            }
            File.Delete(Path.Combine(root, "cancelled.mp4"));
            Console.WriteLine("PASS free-space bounds, early cancellation and zero frames after stop");
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);

        static void SessionTest(string root, bool keyboard)
        {
            var ready = new ManualResetEvent(false);
            var done = new ManualResetEvent(false);
            Exception error = null;
            var screen = Screen.PrimaryScreen;
            var recording = new Recording(root, screen.DeviceName, screen.Bounds, 30, 0, keyboard, () => ready.Set(),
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
            Assert(files.Length == 5 && File.Exists(Path.Combine(recording.DirectoryPath, "events.ai.txt")), "Session outputs");
            foreach (var path in files)
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            var events = new JavaScriptSerializer().Deserialize<InputEvent[]>(File.ReadAllText(Path.Combine(recording.DirectoryPath, "events.json")));
            var keys = events.Where(e => e.vk == 0x87).ToArray();
            if (keyboard)
                Assert(keys.Length == 2 && keys[0].state == "down" && keys[1].state == "up" && keys[1].hold_ms >= 50, "Keyboard hook");
            else Assert(!events.Any(e => e.type == "key"), "Keyboard disabled");
            var metadata = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, object>>(
                File.ReadAllText(Path.Combine(recording.DirectoryPath, "metadata.json")));
            Assert((bool)metadata["record_keyboard"] == keyboard && (string)metadata["version"] == Program.Version, "Session metadata");
            Assert(!events.Any(e => e.type == "move"), "Disabled movement");
            Console.WriteLine("PASS live session, keyboard hook, files closed: " + recording.DirectoryPath);
        }

        [STAThread]
        static void Main(string[] args)
        {
            Program.Dpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool live = args.Length > 1 && args[1] == "live";
            string root = Path.Combine(args[0], Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            Console.WriteLine("Test output: " + root);
            DisplayTest(root);
            ResolutionTest(root);
            MouseTest();
            SettingsTest(root);
            StopTest(root);
            var culture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                LogTest(root);
            }
            finally { Thread.CurrentThread.CurrentCulture = culture; }
            if (live)
            {
                SessionTest(root, false);
                SessionTest(root, true);
            }
            foreach (int fps in new[] { 30, 60, 120 })
            {
                string path = Path.Combine(root, fps + ".mp4");
                using (var video = new Video(path, new Rectangle(0, 0, 640, 360), fps))
                {
                    for (int i = 0; i < fps; i++)
                    {
                        if (live) video.Capture();
                        video.WriteFrame((i + 1L) * 10000000 / fps);
                    }
                }
                Assert(new FileInfo(path).Length > 1000, "Empty video");
                Console.WriteLine(path);
            }
        }
    }
}
