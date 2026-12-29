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
        public readonly Stopwatch Clock = new Stopwatch();
        public readonly string DirectoryPath;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly object gate = new object();
        readonly Rectangle bounds;
        readonly string display;
        readonly int fps, movementHz;
        readonly Action started;
        readonly Action<Exception> finished;
        Exception failure;
        DateTime startUtc;

        public Recording(string root, string display, Rectangle bounds, int fps, int movementHz,
            Action started, Action<Exception> finished)
        {
            this.display = display;
            this.bounds = bounds;
            this.fps = fps;
            this.movementHz = movementHz;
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
                Clock.Stop();
                stop.Set();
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
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(DirectoryPath));
                if (root.StartsWith(@"\\") || new DriveInfo(root).DriveType == DriveType.Network)
                    throw new IOException("Choose a local output folder.");
                Directory.CreateDirectory(DirectoryPath);
                var video = new Video(Path.Combine(DirectoryPath, "recording.mp4"), bounds, fps);
                Input input;
                using (video)
                {
                    if (stop.WaitOne(0)) throw new OperationCanceledException("Recording cancelled during setup.");
                    input = new Input(new EventLog(DirectoryPath, bounds, movementHz), Clock, Fail, stop, gate);
                    using (input)
                    {
                        startUtc = DateTime.UtcNow;
                        input.Start();
                        if (stop.WaitOne(0)) Clock.Stop();
                        else started();
                        video.Run(Clock, stop);
                    }
                }
                if (failure == null) Metadata(video, input.Count);
            }
            catch (Exception ex) { Fail(ex); }
            finished(failure);
        }

        double Milliseconds(long ticks) { return Math.Round(ticks * 1000.0 / Stopwatch.Frequency, 3); }

        void Metadata(Video video, long count)
        {
            var metadata = new {
                application = "InputSplice", version = "1.0.1", start_utc = startUtc.ToString("o"),
                monitor = new { device = display, left = bounds.X, top = bounds.Y, width = bounds.Width, height = bounds.Height },
                video = new { width = video.Width, height = video.Height, fps, frames = video.Frames, repeated_frames = video.Repeated,
                    first_capture_ms = Milliseconds(video.FirstCapture), last_capture_ms = Milliseconds(video.LastCapture),
                    max_capture_duration_ms = Milliseconds(video.MaxCaptureTicks) },
                duration_ms = Milliseconds(Clock.ElapsedTicks), event_count = count, movement_hz = movementHz,
                coordinates = "Physical pixels. Desktop origin is the primary monitor top left. x,y are relative to the selected monitor top left. Positive axes point right and down. Outside points are retained.",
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
