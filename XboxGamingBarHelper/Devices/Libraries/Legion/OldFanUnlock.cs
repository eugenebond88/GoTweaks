using NLog;
using System;
using System.Runtime.InteropServices;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.Devices.Libraries.Legion
{
    /// <summary>
    /// Versions up to 0.3.2874 could drive the fan of the Legion Go 2 past Lenovo's firmware
    /// ("Unlock Fan Curve Override"). An update ends the old version hard, and then the fan keeps
    /// its last speed until Windows restarts. So whoever had it on is told to restart once.
    /// </summary>
    internal static class OldFanUnlock
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private const string FoundKey = "OldFanUnlockFoundAt";
        private static readonly string[] OldKeys =
        {
            "LegionUnlockFanCurve_1", "LegionUnlockFanCurve_2", "LegionUnlockFanCurve_3", "LegionUnlockFanCurve_255",
            "LegionUnlockFanCurve",
        };

        public static bool NeedsRestart { get; private set; }

        /// <summary>Call once when the helper starts.</summary>
        public static void Check()
        {
            try
            {
                bool wasOn = false;
                foreach (string key in OldKeys)
                {
                    if (!LocalSettingsHelper.TryGetValue(key, out bool isOn)) continue;
                    wasOn |= isOn;
                    LocalSettingsHelper.Remove(key);
                }
                if (wasOn) LocalSettingsHelper.SetValue(FoundKey, DateTime.UtcNow.Ticks);

                if (!LocalSettingsHelper.TryGetValue(FoundKey, out long foundAt)) return;
                DateTime windowsStarted = DateTime.UtcNow - TimeSpan.FromMilliseconds(GetTickCount64());
                NeedsRestart = windowsStarted.Ticks < foundAt;
                Logger.Info($"The old fan unlock was on, {(NeedsRestart ? "a restart is needed" : "Windows has been restarted since")}");
                if (!NeedsRestart) LocalSettingsHelper.Remove(FoundKey);
            }
            catch (Exception ex)
            {
                Logger.Warn($"Checking the old fan unlock failed: {ex.Message}");
            }
        }

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();
    }
}
