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

        readonly ComboBox monitor = Choice(), fps = Choice(), hotkey = Choice(), rate = Choice();
        readonly TextBox folder = new TextBox { ReadOnly = true };
        readonly CheckBox movement = new CheckBox { Text = "Record mouse movement", AutoSize = true, Checked = true };
        readonly Button browse = new Button { Text = "Browse" }, start = new Button { Text = "Start Recording" },
            stop = new Button { Text = "Stop Recording" };
        readonly Label status = new Label(), time = new Label();
        readonly Timer timer = new Timer { Interval = 150 };
        readonly Screen[] screens = Screen.AllScreens;
        readonly string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputSplice", "hotkey.txt");
        Recording recording;
        Indicator indicator;
        int currentKey = -1;
        bool closing, stopping;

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

        public MainWindow()
        {
            Text = "InputSplice";
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(500, 330);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            ForeColor = Color.FromArgb(32, 42, 54);
            status.Font = new Font(Font, FontStyle.Bold);
            time.Font = new Font("Segoe UI", 16, FontStyle.Bold);
            time.TextAlign = ContentAlignment.MiddleRight;
            Place(status, 20, 12, 280, 36);
            Place(time, 304, 9, 176, 40);
            Caption("Monitor", 20, 60, 100);
            Place(monitor, 122, 60, 358, 28);
            for (int i = 0; i < screens.Length; i++)
            {
                var screen = screens[i];
                monitor.Items.Add(string.Format("{0}   {1} x {2}{3}", screen.DeviceName, screen.Bounds.Width,
                    screen.Bounds.Height, screen.Primary ? "   Primary" : ""));
                if (screen.Primary) monitor.SelectedIndex = i;
            }
            Caption("FPS", 20, 102, 100);
            Place(fps, 122, 102, 84, 28);
            fps.Items.AddRange(new object[] { 30, 60, 120 });
            fps.SelectedIndex = 0;
            Caption("Hotkey", 228, 102, 80);
            Place(hotkey, 306, 102, 174, 28);
            for (int i = 1; i <= 12; i++) hotkey.Items.Add("Ctrl + Shift + F" + i);
            Place(movement, 20, 144, 254, 28);
            Place(rate, 306, 144, 174, 28);
            foreach (int hz in new[] { 10, 20, 30, 60, 120, 240 }) rate.Items.Add(hz + " Hz");
            rate.SelectedIndex = 2;
            movement.CheckedChanged += delegate { rate.Enabled = movement.Checked; };
            Caption("Output folder", 20, 184, 140);
            var open = new Button { Text = "Open recordings folder", FlatStyle = FlatStyle.Flat };
            open.FlatAppearance.BorderSize = 0;
            open.ForeColor = Color.FromArgb(21, 83, 160);
            Place(open, 268, 181, 212, 33);
            Place(folder, 20, 218, 355, 28);
            Place(browse, 384, 214, 96, 34);
            folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "InputSplice");
            browse.Click += delegate {
                using (var picker = new FolderBrowserDialog { SelectedPath = folder.Text })
                    if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath;
            };
            open.Click += delegate {
                try { Directory.CreateDirectory(folder.Text); Process.Start("explorer.exe", "\"" + folder.Text + "\""); }
                catch (Exception ex) { Warn(ex.Message); }
            };
            Place(start, 20, 268, 225, 42);
            Place(stop, 255, 268, 225, 42);
            start.FlatStyle = FlatStyle.Flat;
            start.FlatAppearance.BorderSize = 0;
            start.BackColor = Color.FromArgb(23, 91, 175);
            start.ForeColor = Color.White;
            start.Click += delegate { Toggle(); };
            stop.Click += delegate { Stop(); };
            timer.Tick += delegate { ShowTime(); };
            SetStatus("Ready", false);
            time.Text = "00:00:00";
            Shown += delegate {
                int saved = 8;
                try { if (File.Exists(settings)) saved = int.Parse(File.ReadAllText(settings)); }
                catch (Exception) { saved = 8; }
                hotkey.SelectedIndex = saved >= 0 && saved < 12 ? saved : 8;
                hotkey.SelectedIndexChanged += ChangeHotkey;
                ChangeHotkey(null, EventArgs.Empty);
            };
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
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settings));
                File.WriteAllText(settings, next.ToString());
            }
            catch (IOException ex) { Warn(ex.Message); }
            catch (UnauthorizedAccessException ex) { Warn(ex.Message); }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x312 && currentKey >= 0 && message.WParam.ToInt32() == currentKey + 1) Toggle();
            base.WndProc(ref message);
        }

        void SetStatus(string text, bool busy)
        {
            status.Text = text;
            status.ForeColor = busy ? Color.Firebrick : Color.FromArgb(32, 42, 54);
            start.Enabled = monitor.Enabled = fps.Enabled = hotkey.Enabled = movement.Enabled = browse.Enabled = !busy;
            rate.Enabled = !busy && movement.Checked;
            stop.Enabled = busy && !stopping;
        }

        void Toggle()
        {
            if (recording != null) { Stop(); return; }
            Screen screen = screens[monitor.SelectedIndex];
            int hz = movement.Checked ? int.Parse(rate.Text.Split(' ')[0]) : 0;
            recording = new Recording(folder.Text, screen.DeviceName, screen.Bounds, (int)fps.SelectedItem, hz,
                delegate { BeginInvoke((Action)Started); },
                ex => BeginInvoke((Action)(() => Finished(ex))));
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
            indicator.Text = "REC   " + time.Text;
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
            recording = null;
            stopping = false;
            SetStatus(error == null ? "Saved" : "Recording failed", false);
            if (error != null) Warn(error.Message);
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
            Size = new Size(160, 34);
            Location = new Point(area.Right - Width - 12, area.Top + 12);
            BackColor = Color.FromArgb(160, 32, 40);
            ForeColor = Color.White;
            var label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
            Controls.Add(label);
            TextChanged += delegate { label.Text = Text; };
            Text = "Starting...";
            label.Click += delegate { stop(); };
        }
    }
}
