using Microsoft.Win32;
using NLog;
using System;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// Game Bar puts one widget before all others, meant for the one of the device's maker. It is
    /// entered in the registry; on a Legion the setup of Legion Space does that. GoTweaks can take
    /// this place, and puts the old entry back afterwards. Game Bar only accepts a widget with
    /// IsDeviceWidget in the package's manifest, unless it is the only one of its package.
    /// </summary>
    internal static class GameBarFirstPlace
    {
        private const string KeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\GamingConfiguration";
        private const string WidgetValueName = "OEMGameBarWidget"; // the package family name

        // The entry before ours. Stored, so that it survives a restart. Empty while the place
        // isn't taken.
        internal const string StateSetting = "GameBarWidgetBefore";
        private const string NoWidget = "none";

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private static readonly object SyncRoot = new object();

        /// <summary>
        /// Takes the place or gives it back. Also call it at each start, because an update of
        /// Legion Space may enter its own widget again.
        /// </summary>
        /// <returns>True if the entry changed. Game Bar reads it only when it starts.</returns>
        public static bool Apply(bool take)
        {
            lock (SyncRoot)
            {
                try
                {
                    return take ? Take() : GiveBack();
                }
                catch (Exception ex)
                {
                    Logger.Warn($"Could not change the first place in Game Bar: {ex.Message}");
                    return false;
                }
            }
        }

        private static bool Take()
        {
            string current = Read();
            if (IsOurs(current)) return false;

            // Remember it first, so a failure in between can still be undone.
            SaveState(string.IsNullOrEmpty(current) ? NoWidget : current);
            Write(AppFolders.PackageFamilyName);
            Logger.Info($"GoTweaks is first in Game Bar now, before: {current ?? NoWidget}");
            return true;
        }

        private static bool GiveBack()
        {
            string before = LocalSettingsHelper.TryGetValue<string>(StateSetting, out var saved) ? saved ?? "" : "";
            bool isOurs = IsOurs(Read()); // otherwise someone else took the place, and keeps it
            if (isOurs)
            {
                Write(before.Length == 0 || before == NoWidget ? null : before);
                Logger.Info($"First place in Game Bar given back to: {(before.Length == 0 ? NoWidget : before)}");
            }
            if (before.Length > 0) SaveState("");
            return isOurs;
        }

        private static bool IsOurs(string widget)
        {
            return string.Equals(widget, AppFolders.PackageFamilyName, StringComparison.OrdinalIgnoreCase);
        }

        private static string Read()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(KeyPath))
            {
                return key?.GetValue(WidgetValueName) as string;
            }
        }

        private static void Write(string widget)
        {
            using (var key = Registry.LocalMachine.CreateSubKey(KeyPath))
            {
                if (widget != null) key.SetValue(WidgetValueName, widget, RegistryValueKind.String);
                else key.DeleteValue(WidgetValueName, throwOnMissingValue: false);
            }
        }

        private static void SaveState(string value)
        {
            LocalSettingsHelper.SetValue(StateSetting, value);
            OriginalValuesBackup.Update();
        }
    }
}
