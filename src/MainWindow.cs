using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace InputSplice
{
    sealed class MainWindow : Form
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

        readonly ComboBox monitor = Choice(), fps = Choice(), resolution = Choice(), hotkey = Choice(), rate = Choice();
        readonly TextBox folder = new TextBox { ReadOnly = true };
        readonly CheckBox keyboard = new CheckBox { Text = "Record keyboard", AutoSize = true };
        readonly CheckBox movement = new CheckBox { Text = "Record mouse movement", AutoSize = true, Checked = true };
        readonly LinkLabel openLast;
        readonly Button browse = new Button { Text = "Browse" }, start = new Button { Text = "Start Recording" },
            stop = new Button { Text = "Stop Recording" };
        readonly Label status = new Label(), time = new Label();
        readonly Timer timer = new Timer { Interval = 150 };
        static readonly int[] rates = { 10, 20, 30, 60, 120, 240 };
        static readonly int[] heights = { 0, 1080, 720, 480 };
        readonly string settingsDirectory;
        readonly Settings settings;
        Screen[] screens;
        Recording recording;
        Indicator indicator;
        int currentKey = -1;
        bool closing, stopping, settingsWarning;

        static ComboBox Choice() { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; }

        void Place(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(x, y, width, height);
            Controls.Add(control);
        }

        void Caption(string text, int x, int y, int width)
        {
            Place(new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft }, x, y, width, 28);
        }

        LinkLabel FolderLink(string text, int x, int width, LinkLabelLinkClickedEventHandler click)
        {
            var link = new LinkLabel { Text = text, TextAlign = ContentAlignment.MiddleRight,
                LinkColor = Color.FromArgb(21, 83, 160), LinkBehavior = LinkBehavior.HoverUnderline };
            link.LinkClicked += click;
            Place(link, x, 218, width, 28);
            return link;
        }

        public MainWindow() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputSplice")) { }

        internal MainWindow(string directory)
        {
            settingsDirectory = directory;
            settings = Settings.Load(directory);
            Text = "InputSplice";
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(500, 366);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            ForeColor = Color.FromArgb(32, 42, 54);
            status.Font = new Font(Font, FontStyle.Bold);
            status.TextAlign = ContentAlignment.MiddleLeft;
            time.Font = new Font("Segoe UI", 16, FontStyle.Bold);
            time.TextAlign = ContentAlignment.MiddleRight;
            Place(status, 20, 12, 280, 36);
            Place(time, 304, 9, 176, 40);
            Caption("Monitor", 20, 60, 100);
            Place(monitor, 122, 60, 224, 28);
            RefreshMonitors(settings.Monitor);
            monitor.DropDown += delegate { RefreshMonitors(screens[monitor.SelectedIndex].DeviceName); };
            Caption("FPS", 362, 60, 40);
            Place(fps, 404, 60, 76, 28);
            fps.Items.AddRange(new object[] { 30, 60, 120 });
            fps.SelectedIndex = Math.Max(0, fps.Items.IndexOf(settings.Fps));
            Caption("Resolution", 20, 102, 100);
            Place(resolution, 122, 102, 106, 28);
            foreach (int height in heights) resolution.Items.Add(height == 0 ? "Original" : height + "p");
            resolution.SelectedIndex = Math.Max(0, Array.IndexOf(heights, settings.VideoHeight));
            Caption("Hotkey", 240, 102, 65);
            Place(hotkey, 306, 102, 174, 28);
            for (int i = 1; i <= 12; i++) hotkey.Items.Add("Ctrl + Shift + F" + i);
            hotkey.SelectedIndex = settings.HotkeyIndex;
            Place(keyboard, 20, 144, 180, 28);
            var scope = new Label { Text = "Keys from all apps and monitors", TextAlign = ContentAlignment.MiddleRight };
            Place(scope, 200, 140, 280, 28);
            keyboard.Checked = settings.RecordKeyboard;
            scope.ForeColor = keyboard.Checked ? Color.Firebrick : Color.DimGray;
            keyboard.CheckedChanged += delegate { scope.ForeColor = keyboard.Checked ? Color.Firebrick : Color.DimGray; };
            Place(movement, 20, 180, 254, 28);
            Place(rate, 306, 178, 174, 28);
            foreach (int hz in rates) rate.Items.Add(hz + " Hz");
            int selectedRate = Array.IndexOf(rates, settings.MovementHz);
            rate.SelectedIndex = selectedRate < 0 ? 2 : selectedRate;
            movement.Checked = settings.RecordMovement;
            movement.CheckedChanged += delegate { rate.Enabled = movement.Checked; };
            Caption("Output folder", 20, 218, 140);
            FolderLink("Open folder", 168, 126, delegate { OpenFolder(folder.Text, true); });
            openLast = FolderLink("Open last recording", 306, 174, delegate {
                if (settings.HasLastRecording()) OpenFolder(settings.LastRecording, false);
                else
                {
                    openLast.Enabled = false;
                    Warn("The last recording was moved or deleted.");
                }
            });
            openLast.Enabled = settings.HasLastRecording();
            Place(folder, 20, 254, 355, 28);
            Place(browse, 384, 250, 96, 34);
            folder.Text = settings.Folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "InputSplice");
            browse.Click += delegate {
                using (var picker = new FolderBrowserDialog { SelectedPath = folder.Text })
                    if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath;
            };
            Place(start, 20, 304, 225, 42);
            Place(stop, 255, 304, 225, 42);
            start.FlatStyle = FlatStyle.Flat;
            start.FlatAppearance.BorderSize = 0;
            start.BackColor = Color.FromArgb(23, 91, 175);
            start.ForeColor = Color.White;
            start.Click += delegate { Toggle(); };
            stop.Click += delegate { Stop(); };
            timer.Tick += delegate { ShowTime(); };
            SetStatus("Ready", false);
            time.Text = "00:00:00";
            monitor.SelectionChangeCommitted += SaveSettings;
            fps.SelectedIndexChanged += SaveSettings;
            resolution.SelectedIndexChanged += SaveSettings;
            rate.SelectedIndexChanged += SaveSettings;
            keyboard.CheckedChanged += SaveSettings;
            movement.CheckedChanged += SaveSettings;
            folder.TextChanged += SaveSettings;
            Shown += delegate {
                hotkey.SelectedIndexChanged += ChangeHotkey;
                ChangeHotkey(null, EventArgs.Empty);
            };
        }

        void RefreshMonitors(string selected)
        {
            Screen[] current = Screen.AllScreens;
            if (current == screens) return;
            screens = current;
            monitor.Items.Clear();
            int index = Array.FindIndex(screens, s => s.DeviceName == selected);
            foreach (Screen screen in screens)
                monitor.Items.Add(string.Format("{0}   {1} x {2}{3}", screen.DeviceName.Replace(@"\\.\DISPLAY", ""), screen.Bounds.Width,
                    screen.Bounds.Height, screen.Primary ? "   Primary" : ""));
            monitor.SelectedIndex = index >= 0 ? index : Array.FindIndex(screens, s => s.Primary);
        }

        void OpenFolder(string path, bool create)
        {
            try
            {
                if (create) Directory.CreateDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex) { Warn(ex.Message); }
        }

        void Warn(string message) { MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }

        void ChangeHotkey(object sender, EventArgs args)
        {
            int next = hotkey.SelectedIndex;
            if (next < 0 || next == currentKey) return;
            if (!RegisterHotKey(Handle, next + 1, 0x4006, (int)Keys.F1 + next))
            {
                hotkey.SelectedIndex = currentKey;
                Warn("Shortcut unavailable. Choose another hotkey.");
                return;
            }
            if (currentKey >= 0) UnregisterHotKey(Handle, currentKey + 1);
            currentKey = next;
            if (settings.HotkeyIndex != next) SaveSettings(sender, args);
        }

        void SaveSettings(object sender, EventArgs args)
        {
            settings.Monitor = screens[monitor.SelectedIndex].DeviceName;
            settings.Fps = (int)fps.SelectedItem;
            settings.VideoHeight = heights[resolution.SelectedIndex];
            settings.RecordKeyboard = keyboard.Checked;
            settings.RecordMovement = movement.Checked;
            settings.MovementHz = rates[rate.SelectedIndex];
            settings.Folder = folder.Text;
            if (currentKey >= 0) settings.HotkeyIndex = currentKey;
            try { settings.Save(settingsDirectory); }
            catch (Exception ex)
            {
                if (settingsWarning) return;
                settingsWarning = true;
                Warn("Could not save preferences. " + ex.Message);
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x7e && recording != null && !stopping) recording.CheckDisplay();
            if (message.Msg == 0x312 && currentKey >= 0 && message.WParam.ToInt32() == currentKey + 1) Toggle();
            base.WndProc(ref message);
        }

        void SetStatus(string text, bool busy)
        {
            status.Text = text;
            status.ForeColor = busy ? Color.Firebrick : Color.FromArgb(32, 42, 54);
            start.Enabled = monitor.Enabled = fps.Enabled = resolution.Enabled = hotkey.Enabled = keyboard.Enabled = movement.Enabled = browse.Enabled = !busy;
            rate.Enabled = !busy && movement.Checked;
            stop.Enabled = busy && !stopping;
        }

        void Toggle()
        {
            if (recording != null) { Stop(); return; }
            string selected = screens[monitor.SelectedIndex].DeviceName;
            RefreshMonitors(selected);
            Screen screen = screens[monitor.SelectedIndex];
            if (screen.DeviceName != selected)
            {
                Warn("The selected monitor is unavailable. Check the monitor and start again.");
                return;
            }
            int hz = movement.Checked ? rates[rate.SelectedIndex] : 0;
            recording = new Recording(folder.Text, screen.DeviceName, screen.Bounds, (int)fps.SelectedItem, hz, keyboard.Checked,
                delegate { BeginInvoke((Action)Started); },
                ex => BeginInvoke((Action)(() => Finished(ex))), heights[resolution.SelectedIndex]);
            SetStatus("Starting...", true);
            time.Text = "00:00:00";
            indicator = new Indicator(screen.WorkingArea, Stop);
            indicator.Show();
            recording.Start();
        }

        void Started()
        {
            if (stopping) return;
            SetStatus("Recording", true);
            timer.Start();
            ShowTime();
        }

        void ShowTime()
        {
            var elapsed = recording.Clock.Elapsed;
            time.Text = string.Format("{0:00}:{1:00}:{2:00}", (int)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds);
            indicator.Text = (keyboard.Checked ? "REC + KEYS   " : "REC   ") + time.Text;
        }

        void Stop()
        {
            if (recording == null || stopping) return;
            stopping = true;
            recording.Stop();
            timer.Stop();
            ShowTime();
            indicator.Text = "Saving...";
            SetStatus("Saving...", true);
        }

        void Finished(Exception error)
        {
            timer.Stop();
            ShowTime();
            indicator.Close();
            bool lowSpace = recording.StoppedForSpace;
            bool displayChanged = recording.DisplayChanged;
            if (error == null)
            {
                settings.LastRecording = recording.DirectoryPath;
                openLast.Enabled = true;
            }
            recording = null;
            stopping = false;
            bool cancelled = error is OperationCanceledException;
            if (error == null)
            {
                SetStatus(displayChanged ? "Saved (display changed)" : lowSpace ? "Saved (low disk space)" : "Saved", false);
                SaveSettings(null, EventArgs.Empty);
                if (displayChanged) Warn("The monitor changed. Recording stopped and saved. Check the monitor before starting again.");
                if (lowSpace) Warn("Recording stopped and saved because the drive is low on space.");
            }
            else
            {
                SetStatus(cancelled ? "Cancelled" : "Recording failed", false);
                if (!cancelled) Warn(error.Message);
            }
            if (closing) Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (recording != null)
            {
                e.Cancel = true;
                closing = true;
                Stop();
            }
            else if (currentKey >= 0) UnregisterHotKey(Handle, currentKey + 1);
            base.OnFormClosing(e);
        }
    }

    sealed class Indicator : Form
    {
        internal static Point Constrain(Rectangle area, Size size, Point point)
        {
            return new Point(Math.Max(area.Left, Math.Min(area.Right - size.Width, point.X)),
                Math.Max(area.Top, Math.Min(area.Bottom - size.Height, point.Y)));
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; }
        }

        public Indicator(Rectangle area, Action stop)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 10, FontStyle.Bold);
            Size textSize = TextRenderer.MeasureText("REC + KEYS   00:00:00", Font);
            Size = new Size(Math.Max(184, textSize.Width + 22), Math.Max(34, textSize.Height + 12));
            Location = Constrain(area, Size, new Point(area.Right - Width - 12, area.Top + 12));
            BackColor = Color.FromArgb(160, 32, 40);
            ForeColor = Color.White;
            var label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
            Controls.Add(label);
            TextChanged += delegate { label.Text = Text; };
            Text = "Starting...";
            Point origin = Point.Empty, offset = Point.Empty;
            bool pressed = false, dragging = false;
            label.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (e.Button != MouseButtons.Left) return;
                pressed = true;
                dragging = false;
                origin = Cursor.Position;
                offset = e.Location;
            };
            label.MouseMove += delegate {
                if (!pressed || (Control.MouseButtons & MouseButtons.Left) == 0) return;
                Point cursor = Cursor.Position;
                if (!dragging && Math.Abs(cursor.X - origin.X) < SystemInformation.DragSize.Width / 2
                    && Math.Abs(cursor.Y - origin.Y) < SystemInformation.DragSize.Height / 2) return;
                dragging = true;
                Location = Constrain(area, Size, new Point(cursor.X - offset.X, cursor.Y - offset.Y));
            };
            label.MouseUp += delegate(object sender, MouseEventArgs e) {
                if (e.Button != MouseButtons.Left || !pressed) return;
                pressed = false;
                if (!dragging && label.ClientRectangle.Contains(e.Location)) stop();
            };
        }
    }
}
