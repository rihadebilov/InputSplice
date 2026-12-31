using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace InputSplice
{
    sealed class AiLog : IDisposable
    {
        readonly StreamWriter file;
        readonly Dictionary<string, string> keys = new Dictionary<string, string>();
        readonly Rectangle source;
        readonly Size output;
        readonly int stride;
        decimal previous;

        public AiLog(string directory, Rectangle bounds, Size video, int fps)
        {
            source = bounds;
            output = video;
            stride = (bounds.Width + video.Width - 1) / video.Width;
            file = new StreamWriter(Path.Combine(directory, "events.ai.txt"));
            file.NewLine = "\n";
            file.WriteLine(string.Format(CultureInfo.InvariantCulture, "InputSplice | video {0}x{1} | {2} FPS | origin {3} {4}", video.Width, video.Height, fps, bounds.X, bounds.Y));
            file.WriteLine("One event per row. ID starts at 1 in file order. Absent fields are null.");
            file.WriteLine("First column is time in seconds from video start.");
            file.WriteLine("x and y are video pixels, right and down. Off-screen positions are valid.");
            if (bounds.Size == video) file.WriteLine("Add origin for desktop coordinates.");
            else file.WriteLine("For desktop pixels only, add origin to (ceil(x*{0}/{1}) + r%{4}, ceil(y*{2}/{3}) + floor(r/{4})). Missing r means 0.",
                bounds.Width, video.Width, bounds.Height, video.Height, stride);
            file.WriteLine("xN yN alone means move. Other events use button NAME down/up xN yN | scroll/hscroll xN yN signed_delta | key NAME down/up. holdNms is press duration.");
            file.WriteLine("Delta is time since the previous event, starting at zero. dt+ adds 1 microsecond and dt- subtracts 1 from delta only.");
            file.WriteLine("Events");
        }

        string KeyName(InputEvent e)
        {
            string name = Uri.EscapeDataString(e.key);
            string signature = string.Join(" ", name, e.vk, e.scan_code, e.extended);
            string alias;
            if (keys.TryGetValue(signature, out alias)) return alias;
            alias = name;
            for (int i = 2; keys.ContainsValue(alias); i++) alias = name + "." + i;
            keys.Add(signature, alias);
            return alias;
        }

        public void Append(InputEvent e)
        {
            file.Write(e.timestamp_s.ToString("0.######", CultureInfo.InvariantCulture));
            switch (e.type)
            {
                case "key": file.Write(" key " + KeyName(e) + " " + e.state); break;
                case "button": file.Write(" button " + e.key + " " + e.state); break;
                case "scroll": file.Write(" scroll"); break;
                case "scroll_horizontal": file.Write(" hscroll"); break;
            }
            if (e.x.HasValue)
            {
                file.Write(string.Format(CultureInfo.InvariantCulture, " x{0} y{1}", e.x, e.y));
                if (source.Size != output)
                {
                    int dx = e.desktop_x.Value - source.X - (int)Math.Ceiling((double)e.x.Value * source.Width / output.Width);
                    int dy = e.desktop_y.Value - source.Y - (int)Math.Ceiling((double)e.y.Value * source.Height / output.Height);
                    int residual = dx + dy * stride;
                    if (residual != 0) file.Write(" r" + residual);
                }
            }
            if (e.scroll_delta.HasValue) file.Write(" " + e.scroll_delta.Value.ToString(CultureInfo.InvariantCulture));
            if (e.hold_ms.HasValue) file.Write(" hold" + e.hold_ms.Value.ToString("0.###", CultureInfo.InvariantCulture) + "ms");
            decimal correction = e.delta_ms - (e.timestamp_ms - previous);
            previous = e.timestamp_ms;
            file.WriteLine(correction == 0 ? "" : correction > 0 ? " dt+" : " dt-");
        }

        public void Dispose()
        {
            using (file)
            {
                if (keys.Count == 0) return;
                file.WriteLine("Key map | name, Windows key (URL encoded), vk, scan code, extended");
                foreach (var key in keys) file.WriteLine(key.Value + " " + key.Key);
            }
        }
    }
}
