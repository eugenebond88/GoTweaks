using System;
using Shared.Enums;
using XboxGamingBarHelper.Core;

namespace XboxGamingBarHelper.RTSS
{
    internal class OSDConfigProperty : HelperProperty<string, RTSSManager>
    {
        public OSDConfigProperty(RTSSManager inManager) : base("", null, Function.OSDConfig, inManager)
        {
        }

        public override bool SetValue(object newValue, long updatedTime = 0)
        {
            var result = base.SetValue(newValue, updatedTime);
            if (result && manager != null && newValue is string configString)
            {
                manager.ParseOSDConfig(configString);
                Save(configString);
            }
            return result;
        }

        /// <summary>
        /// The widget sends its settings only once it opens. Until then, after a reboot, the
        /// overlay uses the ones it had last.
        /// </summary>
        public static string LoadSaved()
        {
            try
            {
                return Properties.Settings.Default.OSDConfig;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to load the OSD config from settings: {ex.Message}");
                return "";
            }
        }

        private static void Save(string configString)
        {
            try
            {
                Properties.Settings.Default.OSDConfig = configString;
                Properties.Settings.Default.Save();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to save the OSD config to settings: {ex.Message}");
            }
        }
    }
}
