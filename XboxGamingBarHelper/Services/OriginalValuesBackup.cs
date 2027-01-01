using NLog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// What Windows had set before GoTweaks changed it is saved with the settings of the app.
    /// Windows deletes those together with the app, before the uninstaller gets to run. This keeps
    /// a second copy in the folder of the setup, which only the uninstaller deletes.
    /// </summary>
    internal static class OriginalValuesBackup
    {
        private sealed class Content
        {
            public string SystemRestoreData { get; set; } // the whole file
            public Dictionary<string, string> Settings { get; set; } = new Dictionary<string, string>();
        }

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private static readonly object SyncRoot = new object();
        private static readonly string BackupPath = Path.Combine(AppFolders.Install, "original-values.json");

        private static readonly string[] SettingNames =
        {
            WindowsGameMode.StateSetting,
            WindowsDynamicLighting.ChangedDevicesSetting,
            GameBarFirstPlace.StateSetting,
        };

        /// <summary>Call after one of the original values was saved.</summary>
        public static void Update()
        {
            lock (SyncRoot)
            {
                try
                {
                    if (!Directory.Exists(AppFolders.Install)) return; // not installed with the setup

                    // What is missing now stays in the copy: the app may just have been removed.
                    var content = Load() ?? new Content();
                    string before = JsonSerializer.Serialize(content);
                    if (File.Exists(SystemRestoreService.RestoreFilePath))
                        content.SystemRestoreData = File.ReadAllText(SystemRestoreService.RestoreFilePath);
                    foreach (string name in SettingNames)
                        if (LocalSettingsHelper.TryGetValue<string>(name, out var value)) content.Settings[name] = value ?? "";

                    string json = JsonSerializer.Serialize(content);
                    if (json == before && File.Exists(BackupPath)) return;
                    string newPath = BackupPath + ".new";
                    File.WriteAllText(newPath, json);
                    if (File.Exists(BackupPath)) File.Replace(newPath, BackupPath, null);
                    else File.Move(newPath, BackupPath);
                }
                catch (Exception ex)
                {
                    Logger.Warn($"Could not copy the original values: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Takes back from the copy what the settings of the app have lost, because the app was
        /// removed or reset. Call before anything reads the original values.
        /// </summary>
        public static void RestoreIfLost()
        {
            lock (SyncRoot)
            {
                try
                {
                    var content = Load();
                    if (content == null) return;

                    if (!string.IsNullOrEmpty(content.SystemRestoreData) && !File.Exists(SystemRestoreService.RestoreFilePath))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(SystemRestoreService.RestoreFilePath));
                        File.WriteAllText(SystemRestoreService.RestoreFilePath, content.SystemRestoreData);
                        Logger.Info("Original values taken from the copy");
                    }
                    foreach (string name in SettingNames)
                    {
                        if (!content.Settings.TryGetValue(name, out var value) || LocalSettingsHelper.TryGetValue<string>(name, out _)) continue;
                        LocalSettingsHelper.SetValue(name, value);
                        Logger.Info($"{name} taken from the copy");
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"Could not read the copy of the original values: {ex.Message}");
                }
            }
        }

        private static Content Load()
        {
            if (!File.Exists(BackupPath)) return null;
            try
            {
                var content = JsonSerializer.Deserialize<Content>(File.ReadAllText(BackupPath));
                if (content != null && content.Settings == null) content.Settings = new Dictionary<string, string>();
                return content;
            }
            catch (JsonException ex)
            {
                Logger.Warn($"The copy of the original values is damaged: {ex.Message}");
                return null;
            }
        }
    }
}
