using Microsoft.Win32;
using NLog;
using System;
using System.Linq;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// Keeps Windows Game Mode off while an external graphics card is in use, if Game Mode would
    /// put games on the slow processor cores. AMD's driver sets that up for the Ryzen Z2 Extreme:
    /// it leaves more power for the built-in graphics, but only holds an external card back
    /// (Cyberpunk 2077 with an RTX 5070 Ti: 69 FPS with Game Mode, 84 without).
    /// Afterwards the user's own setting comes back.
    /// </summary>
    internal static class WindowsGameMode
    {
        private const string GameBarKeyPath = @"Software\Microsoft\GameBar";
        private const string EnabledValueName = "AutoGameModeEnabled";

        // Power settings\processor\"Heterogeneous thread scheduling policy"\Game Mode profile, with
        // one subkey per power plan.
        private const string GameModeCorePolicyPath =
            @"SYSTEM\CurrentControlSet\Control\Power\PowerSettings\54533251-82be-4824-96c1-47b60b740d00"
            + @"\93b8b6dc-0698-4d1c-9ee4-0644e900c85d\d4140c81-ebba-4e60-8561-6918290359cd";
        private const int EfficientCores = 3;
        private const int PreferEfficientCores = 4;

        // What to do once the card is gone. Stored, so that it survives a restart. Empty while no
        // card is connected or Game Mode does no harm.
        internal const string StateSetting = "GameModeBeforeEgpu";
        private const string WasOn = "on";
        private const string WasNotSet = "unset"; // Windows treats that as on
        private const string LeaveAlone = "keep"; // it was off already, or the user changed it since

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private static readonly object SyncRoot = new object();
        private static string state; // null until loaded
        private static string lastError;

        /// <summary>Call regularly. Acts once when the card starts and once when it is gone.</summary>
        public static void Update(bool externalGpuRunning)
        {
            lock (SyncRoot)
            {
                try
                {
                    if (state == null) state = LocalSettingsHelper.TryGetValue<string>(StateSetting, out var saved) ? saved ?? "" : "";

                    if (!externalGpuRunning) PutBack();
                    else if (state.Length == 0) SwitchOff();
                    else if (state != LeaveAlone && ReadEnabled() != 0)
                    {
                        Logger.Info("Game Mode was turned on by the user, leaving it on");
                        SaveState(LeaveAlone);
                    }
                    lastError = null;
                }
                catch (Exception ex)
                {
                    // This runs every second.
                    if (ex.Message != lastError) Logger.Warn($"Could not switch Windows Game Mode: {ex.Message}");
                    lastError = ex.Message;
                }
            }
        }

        /// <summary>Puts the user's setting back, for the uninstaller.</summary>
        public static void Restore()
        {
            Update(externalGpuRunning: false);
        }

        private static void SwitchOff()
        {
            if (!UsesSlowCores()) return;

            int? enabled = ReadEnabled();
            // Remember it first, so a failure in between can still be undone.
            SaveState(enabled == 0 ? LeaveAlone : enabled.HasValue ? WasOn : WasNotSet);
            if (enabled == 0) return;

            WriteEnabled(0);
            Logger.Info("Game Mode switched off while the external graphics card is connected");
        }

        private static void PutBack()
        {
            if (state.Length == 0) return;
            if (state != LeaveAlone && ReadEnabled() == 0)
            {
                WriteEnabled(state == WasOn ? 1 : (int?)null);
                Logger.Info("Game Mode switched back on, the external graphics card is gone");
            }
            SaveState("");
        }

        /// <summary>True if Windows has a Game Mode profile that prefers the efficient cores.</summary>
        internal static bool UsesSlowCores()
        {
            using (var profile = Registry.LocalMachine.OpenSubKey(GameModeCorePolicyPath))
            {
                if (profile == null) return false;
                foreach (string planName in profile.GetSubKeyNames())
                {
                    using (var plan = profile.OpenSubKey(planName))
                    {
                        // ProvAcSettingIndex and ProvDcSettingIndex when a driver package set them.
                        if (plan != null && plan.GetValueNames()
                            .Where(name => name.EndsWith("SettingIndex", StringComparison.OrdinalIgnoreCase))
                            .Select(name => plan.GetValue(name) as int?)
                            .Any(value => value == EfficientCores || value == PreferEfficientCores))
                        {
                            return true;
                        }
                    }
                }
                return false;
            }
        }

        private static int? ReadEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(GameBarKeyPath))
            {
                return key?.GetValue(EnabledValueName) as int?;
            }
        }

        private static void WriteEnabled(int? value)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(GameBarKeyPath))
            {
                if (value.HasValue) key.SetValue(EnabledValueName, value.Value, RegistryValueKind.DWord);
                else key.DeleteValue(EnabledValueName, throwOnMissingValue: false);
            }
        }

        private static void SaveState(string value)
        {
            state = value;
            LocalSettingsHelper.SetValue(StateSetting, value);
            OriginalValuesBackup.Update();
        }
    }
}
