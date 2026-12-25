using System;
using System.Reflection;
using Microsoft.Win32;
using KeyboardMapper.Core.Storage;

namespace KeyboardMapper.App
{
    /// <summary>"Start with Windows" through the per-user Run key (no administrator rights, no scheduled task).</summary>
    public static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "keyboard-mapper";

        public static void Sync(bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key == null) return;
                    if (enabled)
                        key.SetValue(ValueName, "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray");
                    else if (key.GetValue(ValueName) != null)
                        key.DeleteValue(ValueName, false);
                }
            }
            catch (Exception ex) { Log.Error("Start with Windows", ex); }
        }
    }
}
