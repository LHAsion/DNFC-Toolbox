using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Dnfclf
{
    public sealed class AppSettings
    {
        public const int MinIntervalMs = 1;
        public const int MaxIntervalMs = 1000;
        public const int DefaultIntervalMs = 10;
        public const int MaxBindings = 32;
        public const string DefaultDpsHotkeyCode = "F12";
        public const string DefaultRepeaterHotkeyCode = "F11";
        public const int HotkeyModCtrl = 1;
        public const int HotkeyModAlt = 2;
        public const int HotkeyModShift = 4;
        public const bool DefaultRepeaterEnabled = true;

        private readonly string filePath;
        private readonly JavaScriptSerializer serializer;

        public AppConfig Current { get; private set; }
        public string DataDirectory { get; private set; }

        public AppSettings()
        {
            DataDirectory = DataPaths.ResolveDataDirectory();
            filePath = Path.Combine(DataDirectory, "settings.json");
            serializer = new JavaScriptSerializer();
            Current = Load();
        }

        private AppConfig Load()
        {
            AppConfig config = null;
            try
            {
                if (File.Exists(filePath))
                {
                    string json = File.ReadAllText(filePath, Encoding.UTF8);
                    config = serializer.Deserialize<AppConfig>(json);
                }
            }
            catch
            {
                config = null;
            }
            config = Normalize(config);
            config.Enabled = DefaultRepeaterEnabled;
            return config;
        }

        public static AppConfig Normalize(AppConfig raw)
        {
            AppConfig result = new AppConfig();
            result.OverlayEnabled = raw != null && raw.OverlayEnabled;
            result.Enabled = raw == null ? DefaultRepeaterEnabled : raw.Enabled;
            KeySpec hotkey = null;
            if (raw == null ||
                !KeyCatalog.TryGet(raw.DpsHotkeyKeyCode, out hotkey) ||
                hotkey == null)
            {
                hotkey = KeyCatalog.GetOrDefault(DefaultDpsHotkeyCode);
            }
            result.DpsHotkeyKeyCode = hotkey.Code;
            int dpsMods = raw == null ? 0 : (raw.DpsHotkeyModifiers & 7);
            result.DpsHotkeyModifiers = dpsMods;

            KeySpec repeaterKey = null;
            if (raw == null ||
                !KeyCatalog.TryGet(raw.RepeaterHotkeyKeyCode, out repeaterKey) ||
                repeaterKey == null)
            {
                repeaterKey = KeyCatalog.GetOrDefault(DefaultRepeaterHotkeyCode);
            }
            int repeaterMods = raw == null ? 0 : (raw.RepeaterHotkeyModifiers & 7);
            if (repeaterMods == dpsMods &&
                string.Equals(repeaterKey.Code, result.DpsHotkeyKeyCode,
                    StringComparison.OrdinalIgnoreCase))
            {
                repeaterKey = KeyCatalog.GetOrDefault(DefaultRepeaterHotkeyCode);
                repeaterMods = 0;
            }
            result.RepeaterHotkeyKeyCode = repeaterKey.Code;
            result.RepeaterHotkeyModifiers = repeaterMods;

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (raw != null && raw.Bindings != null)
            {
                foreach (BindingConfig item in raw.Bindings)
                {
                    if (item == null || result.Bindings.Count >= MaxBindings)
                        continue;
                    KeySpec spec;
                    if (!KeyCatalog.TryGet(item.KeyCode, out spec) ||
                        (dpsMods == 0 &&
                         string.Equals(spec.Code, result.DpsHotkeyKeyCode,
                             StringComparison.OrdinalIgnoreCase)) ||
                        (repeaterMods == 0 &&
                         string.Equals(spec.Code, result.RepeaterHotkeyKeyCode,
                             StringComparison.OrdinalIgnoreCase)))
                        continue;
                    List<int> normalizedJobs = JobCatalog.NormalizeJobs(item.Jobs);
                    string signature = spec.Code + "|" + string.Join(",", normalizedJobs);
                    if (seen.Contains(signature))
                        continue;
                    BindingConfig clean = new BindingConfig();
                    clean.KeyCode = spec.Code;
                    clean.IntervalMs = ClampInterval(item.IntervalMs);
                    clean.Jobs = normalizedJobs;
                    seen.Add(signature);
                    result.Bindings.Add(clean);
                }
            }

            if (result.Bindings.Count == 0)
            {
                BindingConfig fallback = new BindingConfig();
                fallback.KeyCode = "KeyX";
                fallback.IntervalMs = DefaultIntervalMs;
                result.Bindings.Add(fallback);
            }
            if (result.Bindings.Count == 0)
                result.Enabled = false;
            return result;
        }

        public static string FormatHotkey(int modifiers, string keyCode)
        {
            KeySpec spec = KeyCatalog.GetOrDefault(keyCode);
            List<string> parts = new List<string>(4);
            if ((modifiers & HotkeyModCtrl) != 0)
                parts.Add("CTRL");
            if ((modifiers & HotkeyModAlt) != 0)
                parts.Add("ALT");
            if ((modifiers & HotkeyModShift) != 0)
                parts.Add("SHIFT");
            parts.Add(spec.Label);
            return string.Join("+", parts);
        }

        public static int ClampInterval(int value)
        {
            if (value < MinIntervalMs)
                return MinIntervalMs;
            if (value > MaxIntervalMs)
                return MaxIntervalMs;
            return value;
        }

        public void NormalizeCurrent()
        {
            Current = Normalize(Current);
        }

        public void Save()
        {
            Current = Normalize(Current);
            Directory.CreateDirectory(DataDirectory);
            string json = serializer.Serialize(Current);
            string temp = filePath + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            if (File.Exists(filePath))
                File.Replace(temp, filePath, null);
            else
                File.Move(temp, filePath);
        }

        public void DisableOnExit()
        {
            Current.Enabled = false;
            try
            {
                Save();
            }
            catch
            {
            }
        }
    }
}
