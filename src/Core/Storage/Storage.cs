using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using KeyboardMapper.Core.Json;
using KeyboardMapper.Core.Model;

namespace KeyboardMapper.Core.Storage
{
    /// <summary>Where data lives. A file called "portable.txt" next to the exe switches to a "data" folder beside it.</summary>
    public static class AppPaths
    {
        private static string _dataDir;

        public static string ExeDirectory => AppDomain.CurrentDomain.BaseDirectory;

        public static bool IsPortable => File.Exists(Path.Combine(ExeDirectory, "portable.txt"));

        public static string DataDirectory
        {
            get
            {
                if (_dataDir != null) return _dataDir;
                var dir = IsPortable
                    ? Path.Combine(ExeDirectory, "data")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "keyboard-mapper");
                Directory.CreateDirectory(dir);
                _dataDir = dir;
                return dir;
            }
            set { _dataDir = value; Directory.CreateDirectory(value); }
        }

        public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
        public static string ProfilesFile => Path.Combine(DataDirectory, "profiles.json");
        public static string LogFile => Path.Combine(DataDirectory, "keyboard-mapper.log");
    }

    public static class SafeFile
    {
        /// <summary>Writes atomically (temp file + replace) and keeps a .bak of the previous version.</summary>
        public static void WriteAllText(string path, string content)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, path + ".bak", true); return; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            else File.Move(tmp, path);
        }

        public static string TryRead(string path)
        {
            try
            {
                if (File.Exists(path)) return File.ReadAllText(path, Encoding.UTF8);
                if (File.Exists(path + ".bak")) return File.ReadAllText(path + ".bak", Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }
    }

    public static class Log
    {
        private static readonly object Gate = new object();

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    var path = AppPaths.LogFile;
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 1024 * 1024) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine);
                }
            }
            catch { /* logging must never break the app */ }
        }

        public static void Error(string context, Exception ex) => Write("ERROR " + context + ": " + ex);
    }

    public sealed class AppSettings
    {
        /// <summary>"system" (follow Windows), "light" or "dark".</summary>
        public string Theme { get; set; } = "system";
        public bool StartWithWindows { get; set; }
        public bool StartMinimized { get; set; }
        public bool CloseToTray { get; set; } = true;
        /// <summary>Master switch for all key mappings.</summary>
        public bool RemappingEnabled { get; set; } = true;
        /// <summary>Asked once before the first mapping is saved.</summary>
        public bool RemapConsentAsked { get; set; }
        /// <summary>Device keys the user does not want to see (mice that also report a keyboard, virtual devices…).</summary>
        public List<string> HiddenDevices { get; set; } = new List<string>();
        /// <summary>Also list devices that look like a mouse which merely reports a keyboard for its extra buttons.</summary>
        public bool ShowMouseLikeDevices { get; set; }
        /// <summary>Device keys the user confirmed as keyboards although they look like mice.</summary>
        public List<string> ConfirmedKeyboards { get; set; } = new List<string>();
        /// <summary>Master switch for all lighting control. Off means the app never writes to any keyboard.</summary>
        public bool LightingEnabled { get; set; } = true;
        /// <summary>Ask keyboards that keep their macro keys silent (Razer) to report them while the app runs.</summary>
        public bool VendorMacroKeys { get; set; }
        /// <summary>Asked once before the first keyboard is lit by this app.</summary>
        public bool LightingConsentAsked { get; set; }
        /// <summary>User names for devices, keyed by device key.</summary>
        public Dictionary<string, string> DeviceAliases { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static AppSettings Load()
        {
            var text = SafeFile.TryRead(AppPaths.SettingsFile);
            if (string.IsNullOrWhiteSpace(text)) return new AppSettings();
            try { return FromJson(Json.Json.ParseObject(text)); }
            catch (Exception ex)
            {
                Log.Error("Reading settings", ex);
                return new AppSettings();
            }
        }

        public void Save()
        {
            try { SafeFile.WriteAllText(AppPaths.SettingsFile, Json.Json.Serialize(ToJson())); }
            catch (Exception ex) { Log.Error("Saving settings", ex); }
        }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["theme"] = Theme;
            o["startWithWindows"] = StartWithWindows;
            o["startMinimized"] = StartMinimized;
            o["closeToTray"] = CloseToTray;
            o["remappingEnabled"] = RemappingEnabled;
            o["remapConsentAsked"] = RemapConsentAsked;
            o["lightingEnabled"] = LightingEnabled;
            o["vendorMacroKeys"] = VendorMacroKeys;
            o["lightingConsentAsked"] = LightingConsentAsked;
            o["hiddenDevices"] = HiddenDevices.Cast<object>().ToList();
            o["showMouseLikeDevices"] = ShowMouseLikeDevices;
            o["confirmedKeyboards"] = ConfirmedKeyboards.Cast<object>().ToList();
            var aliases = new JsonObject();
            foreach (var pair in DeviceAliases) aliases[pair.Key] = pair.Value;
            o["deviceAliases"] = aliases;
            return o;
        }

        public static AppSettings FromJson(JsonObject o)
        {
            var s = new AppSettings();
            if (o == null) return s;
            s.Theme = o.GetString("theme", s.Theme);
            s.StartWithWindows = o.GetBool("startWithWindows", s.StartWithWindows);
            s.StartMinimized = o.GetBool("startMinimized", s.StartMinimized);
            s.CloseToTray = o.GetBool("closeToTray", s.CloseToTray);
            s.RemappingEnabled = o.GetBool("remappingEnabled", s.RemappingEnabled);
            s.RemapConsentAsked = o.GetBool("remapConsentAsked", s.RemapConsentAsked);
            s.LightingEnabled = o.GetBool("lightingEnabled", s.LightingEnabled);
            s.VendorMacroKeys = o.GetBool("vendorMacroKeys", s.VendorMacroKeys);
            s.LightingConsentAsked = o.GetBool("lightingConsentAsked", s.LightingConsentAsked);
            s.ShowMouseLikeDevices = o.GetBool("showMouseLikeDevices", s.ShowMouseLikeDevices);
            foreach (var item in o.GetArray("confirmedKeyboards") ?? new List<object>())
                if (item is string confirmed && !s.ConfirmedKeyboards.Contains(confirmed, StringComparer.OrdinalIgnoreCase)) s.ConfirmedKeyboards.Add(confirmed);
            foreach (var item in o.GetArray("hiddenDevices") ?? new List<object>())
                if (item is string key && !s.HiddenDevices.Contains(key, StringComparer.OrdinalIgnoreCase)) s.HiddenDevices.Add(key);
            var aliases = o.GetObject("deviceAliases");
            if (aliases != null)
                foreach (var pair in aliases)
                    if (pair.Value is string name && !string.IsNullOrWhiteSpace(name)) s.DeviceAliases[pair.Key] = name;
            return s;
        }
    }

    /// <summary>All keyboard profiles, in one JSON file.</summary>
    public sealed class ProfileStore
    {
        private readonly Dictionary<string, KeyboardProfile> _profiles = new Dictionary<string, KeyboardProfile>(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<KeyboardProfile> All => _profiles.Values;

        public KeyboardProfile Find(string deviceKey)
        {
            KeyboardProfile p;
            return deviceKey != null && _profiles.TryGetValue(deviceKey, out p) ? p : null;
        }

        public KeyboardProfile GetOrCreate(string deviceKey, string deviceName)
        {
            var p = Find(deviceKey);
            if (p == null)
            {
                p = new KeyboardProfile { DeviceKey = deviceKey };
                _profiles[deviceKey] = p;
            }
            if (!string.IsNullOrEmpty(deviceName)) p.DeviceName = deviceName;
            return p;
        }

        public bool Remove(string deviceKey) => deviceKey != null && _profiles.Remove(deviceKey);

        public static ProfileStore Load()
        {
            var text = SafeFile.TryRead(AppPaths.ProfilesFile);
            if (string.IsNullOrWhiteSpace(text)) return new ProfileStore();
            try { return FromJson(Json.Json.ParseObject(text)); }
            catch (Exception ex)
            {
                Log.Error("Reading profiles", ex);
                return new ProfileStore();
            }
        }

        public void Save()
        {
            try { SafeFile.WriteAllText(AppPaths.ProfilesFile, Json.Json.Serialize(ToJson())); }
            catch (Exception ex) { Log.Error("Saving profiles", ex); }
        }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["version"] = 1.0;
            o["profiles"] = _profiles.Values.OrderBy(p => p.DeviceKey, StringComparer.OrdinalIgnoreCase).Select(p => (object)p.ToJson()).ToList();
            return o;
        }

        public static ProfileStore FromJson(JsonObject o)
        {
            var store = new ProfileStore();
            foreach (var item in o?.GetArray("profiles") ?? new List<object>())
            {
                var p = KeyboardProfile.FromJson(item as JsonObject);
                if (p != null) store._profiles[p.DeviceKey] = p;
            }
            return store;
        }

        /// <summary>The table the input engine works from: device key → signal id → action, non-default actions only.</summary>
        public Dictionary<string, Dictionary<string, KeyAction>> BuildMappingTable()
        {
            var table = new Dictionary<string, Dictionary<string, KeyAction>>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in _profiles.Values)
            {
                var map = new Dictionary<string, KeyAction>(StringComparer.Ordinal);
                foreach (var b in p.Keys)
                    if (!b.Action.IsDefault && b.Action.IsValid) map[b.Signal.Id] = b.Action.Clone();
                if (map.Count > 0) table[p.DeviceKey] = map;
            }
            return table;
        }
    }
}
