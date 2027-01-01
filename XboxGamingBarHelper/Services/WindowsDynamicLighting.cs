using Microsoft.Win32;
using NLog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// Windows 11 "Dynamic Lighting" can drive the Legion controllers' stick lights itself
    /// (they register as a HID LampArray) and paints them in the Windows accent color,
    /// light blue by default, whenever it takes over after sign-in or a reconnect.
    /// Windows keeps one on/off value per device; this switches it off for Legion
    /// controllers only and can put back what it changed.
    /// </summary>
    internal static class WindowsDynamicLighting
    {
        private const string DevicesKeyPath = @"Software\Microsoft\Lighting\Devices";
        private const string EnabledValueName = "AmbientLightingEnabled";
        internal const string ChangedDevicesSetting = "LegionWindowsLightingChangedDevices";

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private static readonly object SyncRoot = new object();

        // Same USB ids as LegionControllerService and LegionGoSController.
        private static readonly Regex LegionControllerKey = new Regex(
            @"^HID#VID_(17EF&PID_(618[2-5]|61E[B-E])|1A86&PID_E31[01])&",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool IsLegionController(string deviceKeyName)
        {
            return deviceKeyName != null && LegionControllerKey.IsMatch(deviceKeyName);
        }

        /// <summary>Switches Windows' control off for every Legion controller it knows.</summary>
        /// <returns>How many entries had to be changed.</returns>
        public static int Block()
        {
            lock (SyncRoot)
            {
                int changed = 0;
                try
                {
                    using (var devices = Registry.CurrentUser.OpenSubKey(DevicesKeyPath))
                    {
                        // Windows without Dynamic Lighting, or it has not seen a controller yet.
                        if (devices == null) return 0;

                        var original = LoadChangedDevices();
                        foreach (string name in devices.GetSubKeyNames().Where(IsLegionController))
                        {
                            using (var device = Registry.CurrentUser.OpenSubKey(DevicesKeyPath + "\\" + name, writable: true))
                            {
                                if (device == null) continue;
                                int? current = device.GetValue(EnabledValueName) as int?;
                                if (current == 0) continue;

                                // Remember it first, so a failure in between can still be undone.
                                if (!original.ContainsKey(name))
                                {
                                    original[name] = current;
                                    SaveChangedDevices(original);
                                }
                                device.SetValue(EnabledValueName, 0, RegistryValueKind.DWord);
                                changed++;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"Could not switch off Windows Dynamic Lighting for the controllers: {ex.Message}");
                }

                if (changed > 0) Logger.Info($"Windows Dynamic Lighting switched off for {changed} Legion controller entries");
                return changed;
            }
        }

        /// <summary>Puts back the entries <see cref="Block"/> changed.</summary>
        public static void Restore()
        {
            lock (SyncRoot)
            {
                var original = LoadChangedDevices();
                if (original.Count == 0) return;

                foreach (var entry in original.ToList())
                {
                    try
                    {
                        using (var device = Registry.CurrentUser.OpenSubKey(DevicesKeyPath + "\\" + entry.Key, writable: true))
                        {
                            // Leave it alone if someone changed it since.
                            if (device != null && device.GetValue(EnabledValueName) as int? == 0)
                            {
                                if (entry.Value.HasValue) device.SetValue(EnabledValueName, entry.Value.Value, RegistryValueKind.DWord);
                                else device.DeleteValue(EnabledValueName, throwOnMissingValue: false);
                            }
                        }
                        original.Remove(entry.Key);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"Could not restore Windows Dynamic Lighting for {entry.Key}: {ex.Message}");
                    }
                }

                SaveChangedDevices(original);
                Logger.Info("Windows Dynamic Lighting setting restored for the controllers");
            }
        }

        // One "<device key>=<original value>" per line; no value means it was not set.
        private static Dictionary<string, int?> LoadChangedDevices()
        {
            var result = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
            if (!LocalSettingsHelper.TryGetValue<string>(ChangedDevicesSetting, out var text) || string.IsNullOrEmpty(text)) return result;

            foreach (string line in text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int split = line.LastIndexOf('=');
                if (split <= 0) continue;
                result[line.Substring(0, split)] = int.TryParse(line.Substring(split + 1), out int value) ? value : (int?)null;
            }
            return result;
        }

        private static void SaveChangedDevices(Dictionary<string, int?> devices)
        {
            LocalSettingsHelper.SetValue(ChangedDevicesSetting, string.Join("\n", devices.Select(d => d.Key + "=" + d.Value)));
            OriginalValuesBackup.Update();
        }
    }
}
