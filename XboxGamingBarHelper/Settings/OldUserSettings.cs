using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using NLog;

namespace XboxGamingBarHelper.Settings
{
    /// <summary>
    /// Takes over the overlay settings of versions up to 0.3.2833. They were .NET user settings,
    /// which are kept in a folder named after the path of the program. So they were lost when the
    /// helper moved to Program Files. Now they are in the settings file with all the others.
    /// </summary>
    internal static class OldUserSettings
    {
        public const string OverlayLevel = "OSDLevel";
        public const string OverlayConfig = "OSDConfig";

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XboxGamingBarHelper");

        /// <summary>Call at the start, before the overlay settings are read.</summary>
        public static void TakeOver()
        {
            if (!Directory.Exists(Folder)) return;
            try
            {
                var missing = new Dictionary<string, object>();
                foreach (var setting in Read(Folder))
                {
                    if (!LocalSettingsHelper.TryGetValue<object>(setting.Key, out _)) missing[setting.Key] = setting.Value;
                }

                if (missing.Count > 0)
                {
                    LocalSettingsHelper.SetValues(missing);
                    Logger.Info($"Taken over from {Folder}: {string.Join(", ", missing.Keys)}");
                    return; // The folder goes at the next start, when they are known to be saved
                }
                Delete();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not take over the settings in {Folder}: {ex.Message}");
            }
        }

        /// <summary>Also for the uninstaller, so that a later installation starts fresh.</summary>
        public static void Delete()
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }

        /// <summary>
        /// There is one file for each path the helper ever ran from. The newest one counts, but a
        /// file only has the settings that were changed, so an older one can fill the gaps.
        /// </summary>
        internal static Dictionary<string, object> Read(string folder)
        {
            var settings = new Dictionary<string, object>();
            var files = new DirectoryInfo(folder).GetFiles("user.config", SearchOption.AllDirectories);
            foreach (var file in files.OrderByDescending(f => f.LastWriteTimeUtc))
            {
                try
                {
                    foreach (var setting in XDocument.Load(file.FullName).Descendants("setting"))
                    {
                        string name = (string)setting.Attribute("name");
                        string value = (string)setting.Element("value");
                        if (name == null || settings.ContainsKey(name)) continue;

                        if (name == OverlayLevel && int.TryParse(value, out int level)) settings[name] = level;
                        else if (name == OverlayConfig && !string.IsNullOrEmpty(value)) settings[name] = value;
                    }
                }
                catch (XmlException ex)
                {
                    Logger.Warn($"{file.FullName} is damaged: {ex.Message}");
                }
            }
            return settings;
        }
    }
}
