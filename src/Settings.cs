using System;
using System.IO;
using System.Web.Script.Serialization;

namespace InputSplice
{
    sealed class Settings
    {
        public string Monitor, Folder, LastRecording;
        public int Fps = 30, MovementHz = 30, HotkeyIndex = 8;
        public bool RecordMovement = true, RecordKeyboard = false;

        public static Settings Load(string directory)
        {
            var settings = new Settings();
            try
            {
                string path = Path.Combine(directory, "settings.json");
                if (File.Exists(path))
                    settings = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path)) ?? settings;
                else
                {
                    string legacy = Path.Combine(directory, "hotkey.txt");
                    int index;
                    if (File.Exists(legacy) && int.TryParse(File.ReadAllText(legacy), out index))
                        settings.HotkeyIndex = index;
                }
            }
            catch (Exception) { return new Settings(); } // Missing or damaged preferences must not block startup.
            if (settings.HotkeyIndex < 0 || settings.HotkeyIndex > 11) settings.HotkeyIndex = 8;
            if (!LocalPath(settings.Folder) || !Directory.Exists(settings.Folder)) settings.Folder = null;
            if (!LocalPath(settings.LastRecording)) settings.LastRecording = null;
            return settings;
        }

        static bool LocalPath(string path)
        {
            return !string.IsNullOrEmpty(path) && path.Length >= 3 && path[1] == ':' && path[2] == '\\'
                && path.IndexOfAny(Path.GetInvalidPathChars()) < 0;
        }

        public bool HasLastRecording()
        {
            return LocalPath(LastRecording) && File.Exists(Path.Combine(LastRecording, "metadata.json"))
                && File.Exists(Path.Combine(LastRecording, "recording.mp4"));
        }

        public void Save(string directory)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "settings.json");
            string temp = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
