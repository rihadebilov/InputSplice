using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace InputSplice
{
    sealed class Recording
    {
        internal const long StartSpace = 256L * 1024 * 1024, StopSpace = 128L * 1024 * 1024;
        public readonly Stopwatch Clock = new Stopwatch();
        public readonly string DirectoryPath;
        public bool StoppedForSpace { get; private set; }
        public bool DisplayChanged { get; private set; }
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly object gate = new object();
        readonly Rectangle bounds;
        readonly string display;
        readonly int fps, movementHz, maxHeight;
        readonly bool recordKeyboard;
        readonly Action started;
        readonly Action<Exception> finished;
        Exception failure;
        bool completed;
        DateTime startUtc;

        public Recording(string root, string display, Rectangle bounds, int fps, int movementHz, bool recordKeyboard,
            Action started, Action<Exception> finished, int maxHeight = 0)
        {
            this.display = display;
            this.bounds = bounds;
            this.fps = fps;
            this.movementHz = movementHz;
            this.maxHeight = maxHeight;
            this.recordKeyboard = recordKeyboard;
            this.started = started;
            this.finished = finished;
            DirectoryPath = Path.Combine(root, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        }

        public void Start()
        {
            new Thread(Run) { IsBackground = true, Name = "Video" }.Start();
        }

        public void Stop()
        {
            lock (gate)
            {
                if (completed) return;
                Clock.Stop();
                stop.Set();
            }
        }

        public void CheckDisplay()
        {
            if (Display.Matches(display, bounds)) return;
            lock (gate)
            {
                if (completed || stop.WaitOne(0)) return;
                DisplayChanged = true;
                Stop();
            }
        }

        void Fail(Exception ex)
        {
            lock (gate)
            {
                if (failure == null) failure = ex;
                Stop();
            }
        }

        void Run()
        {
            Video video = null;
            try
            {
                if (stop.WaitOne(0)) throw new OperationCanceledException();
                if (!Program.PerMonitorDpi())
                    throw new InvalidOperationException("Cannot verify per-monitor DPI. Check Windows compatibility settings and restart InputSplice.");
                if (!Display.Matches(display, bounds))
                    throw new InvalidOperationException("The monitor size or position could not be verified. Reselect the monitor and try again.");
                string root = Path.GetPathRoot(Path.GetFullPath(DirectoryPath));
                if (root.StartsWith(@"\\")) throw new IOException("Choose a local output folder.");
                var drive = new DriveInfo(root);
                if (drive.DriveType == DriveType.Network) throw new IOException("Choose a local output folder.");
                CheckStartSpace(drive.AvailableFreeSpace);
                if (Directory.Exists(DirectoryPath)) throw new IOException("Recording folder already exists.");
                Directory.CreateDirectory(DirectoryPath);
                video = new Video(Path.Combine(DirectoryPath, "recording.mp4"), bounds, fps, maxHeight);
                Input input;
                using (video)
                {
                    CheckDisplay();
                    if (stop.WaitOne(0)) throw new OperationCanceledException();
                    var log = new EventLog(DirectoryPath, bounds, new Size(video.Width, video.Height), fps);
                    input = new Input(log, Clock, Fail, stop, gate, movementHz, recordKeyboard);
                    using (input)
                    {
                        startUtc = DateTime.UtcNow;
                        input.Start();
                        if (stop.WaitOne(0)) Clock.Stop();
                        else started();
                        video.Run(Clock, stop, gate, delegate {
                            CheckDisplay();
                            if (!DisplayChanged) CheckRemainingSpace(drive.AvailableFreeSpace);
                        });
                    }
                }
                if (video.Frames == 0 && failure == null) throw new OperationCanceledException();
                if (failure == null) Metadata(video, input.Count);
            }
            catch (OperationCanceledException ex)
            {
                if (video != null && video.Frames == 0)
                {
                    try
                    {
                        foreach (string file in new[] { "recording.mp4", "events.json", "events.csv", "events.ai.txt" })
                            File.Delete(Path.Combine(DirectoryPath, file));
                        Directory.Delete(DirectoryPath);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                Fail(ex);
            }
            catch (Exception ex) { Fail(ex); }
            lock (gate)
            {
                completed = true;
                stop.Dispose();
            }
            finished(failure);
        }

        internal static void CheckStartSpace(long available)
        {
            if (available < StartSpace) throw new IOException("Recording requires at least 256 MiB of free disk space.");
        }

        internal void CheckRemainingSpace(long available)
        {
            if (available >= StopSpace) return;
            StoppedForSpace = true;
            Stop();
        }

        double Milliseconds(long ticks) { return Math.Round(ticks * 1000.0 / Stopwatch.Frequency, 3); }

        void Metadata(Video video, long count)
        {
            var source = Display.CaptureSize(bounds);
            var metadata = new {
                application = "InputSplice", version = Program.Version, start_utc = startUtc.ToString("o"),
                monitor = new { device = display, left = bounds.X, top = bounds.Y, width = bounds.Width, height = bounds.Height },
                video = new { width = video.Width, height = video.Height, source_width = source.Width, source_height = source.Height,
                    fps, frames = video.Frames, repeated_frames = video.Repeated,
                    first_capture_ms = Milliseconds(video.FirstCapture), last_capture_ms = Milliseconds(video.LastCapture),
                    max_capture_duration_ms = Milliseconds(video.MaxCaptureTicks) },
                duration_ms = Milliseconds(Clock.ElapsedTicks), event_count = count, movement_hz = movementHz,
                record_keyboard = recordKeyboard, stopped_for_low_space = StoppedForSpace, stopped_for_display_change = DisplayChanged,
                coordinates = "x,y are video pixels. desktop_x,desktop_y are original physical pixels. For each axis use floor((desktop - monitor origin) * video size / source size). Outside points are retained.",
                timing = new {
                    clock = "Windows performance counter via Stopwatch", frequency_hz = Stopwatch.Frequency,
                    origin = "Recording start. Video PTS 0 and event time 0 share this origin.",
                    event_time = "Hook callback arrival. Timestamps, deltas and holds are rounded from ticks to 0.001 ms. timestamp_s = timestamp_ms / 1000. Precision does not guarantee accuracy.",
                    frame_time = "Frame index / fps in seconds. Late frames reuse the previous image. Capture completion can lag PTS.",
                    units = "ms except timestamp_s and frequency_hz"
                }
            };
            File.WriteAllText(Path.Combine(DirectoryPath, "metadata.json"), new JavaScriptSerializer().Serialize(metadata));
        }
    }
}
