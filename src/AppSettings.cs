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

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (raw != null && raw.Bindings != null)
            {
                foreach (BindingConfig item in raw.Bindings)
                {
                    if (item == null || result.Bindings.Count >= MaxBindings)
                        continue;
                    KeySpec spec;
                    if (!KeyCatalog.TryGet(item.KeyCode, out spec) ||
                        seen.Contains(spec.Code) ||
                        string.Equals(spec.Code, result.DpsHotkeyKeyCode,
                            StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(spec.Code, DefaultRepeaterHotkeyCode,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                    BindingConfig clean = new BindingConfig();
                    clean.KeyCode = spec.Code;
                    clean.IntervalMs = ClampInterval(item.IntervalMs);
                    seen.Add(spec.Code);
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
