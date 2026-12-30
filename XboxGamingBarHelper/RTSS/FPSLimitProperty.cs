using Shared.Data;
using Shared.Enums;
using Shared.Utilities;
using XboxGamingBarHelper.Core;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.RTSS
{
    internal class FPSLimitProperty : HelperProperty<int, RTSSManager>, IHardwareApplyResult
    {
        private const string SavedLimit = "RTSSFPSLimit";

        private int saved;

        public bool LastApplySucceeded { get; private set; } = true;
        public string LastApplyFailureReason { get; private set; }

        public FPSLimitProperty(RTSSManager inManager) : base(LoadSaved(), null, Function.FPSLimit, inManager)
        {
            saved = Value;
            RTSSFPSLimiter.RestoreFPSLimit(Value);
        }

        private static int LoadSaved()
        {
            return LocalSettingsHelper.TryGetValue(SavedLimit, out int limit) && limit > 0 ? limit : 0;
        }

        /// <summary>
        /// Saves the limit, so that it works after a restart before the widget opens. Only call
        /// this while no game is running: a game can have a limit of its own.
        /// </summary>
        public void Save()
        {
            if (saved == Value) return;
            saved = Value;
            LocalSettingsHelper.SetValue(SavedLimit, saved);
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);

            // Without RTSS there is nothing to take away, and for a limit it is started.
            LastApplySucceeded = RTSSFPSLimiter.SetFPSLimit(Value)
                || (!RTSSHelper.IsRunning() && (Value == 0 || Manager.CanStartRTSS));
            LastApplyFailureReason = LastApplySucceeded ? null : "FPS limit could not be applied (is RTSS installed and running?).";
        }
    }
}
