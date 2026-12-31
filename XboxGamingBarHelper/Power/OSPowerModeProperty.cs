using Shared.Data;
using Shared.Enums;
using XboxGamingBarHelper.Core;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.Power
{
    /// <summary>
    /// Property for Windows 11 OS Power Mode (power slider).
    /// 0 = Best Power Efficiency, 1 = Balanced, 2 = Best Performance, 3 = Auto: one of those,
    /// chosen by <see cref="AutoPowerMode"/>.
    /// </summary>
    internal class OSPowerModeProperty : HelperProperty<int, PowerManager>, IHardwareApplyResult
    {
        // Windows doesn't know Auto, so it couldn't be read back from there after a restart.
        private const string AutoSettingsKey = "OSPowerModeAuto";

        // The user's choice and Auto's come from different threads.
        private readonly object applyLock = new object();
        private bool isAutoSaved;

        public bool LastApplySucceeded { get; private set; } = true;
        public string LastApplyFailureReason { get; private set; }

        /// <param name="modeInUse">The mode Windows has now.</param>
        public OSPowerModeProperty(int modeInUse, PowerManager inManager)
            : base(IsAutoStored() ? PowerManager.AutoPowerModeValue : modeInUse, null, Function.OSPowerMode, inManager)
        {
            isAutoSaved = Value == PowerManager.AutoPowerModeValue;
        }

        private static bool IsAutoStored() => LocalSettingsHelper.TryGetValue<bool>(AutoSettingsKey, out var isAuto) && isAuto;

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);

            bool isAuto = Value == PowerManager.AutoPowerModeValue;
            if (isAuto != isAutoSaved)
            {
                isAutoSaved = isAuto;
                LocalSettingsHelper.SetValue(AutoSettingsKey, isAuto);
            }

            lock (applyLock)
            {
                // Auto sets the mode itself, within a second.
                LastApplySucceeded = isAuto || PowerManager.SetOSPowerMode(Value);
            }
            LastApplyFailureReason = LastApplySucceeded ? null : $"OS Power Mode {Value} could not be applied.";
        }

        /// <summary>Applies the mode Auto has chosen, unless the user has just switched Auto off.</summary>
        public void UseInAuto(int mode)
        {
            lock (applyLock)
            {
                if (Value == PowerManager.AutoPowerModeValue) PowerManager.SetOSPowerMode(mode);
            }
        }
    }

    /// <summary>The mode Auto has chosen, for the widget to show. Meaningless without Auto.</summary>
    internal class OSPowerModeInUseProperty : HelperProperty<int, PowerManager>
    {
        public OSPowerModeInUseProperty(PowerManager inManager) : base(AutoPowerMode.Balanced, null, Function.OSPowerModeInUse, inManager)
        {
        }

        public void Show(int mode)
        {
            if (mode != Value) SetValue(mode); // also sends it to the widget
        }
    }
}
