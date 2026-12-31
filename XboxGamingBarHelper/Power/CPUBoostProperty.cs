using Shared.Data;
using Shared.Enums;
using XboxGamingBarHelper.Core;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.Power
{
    internal class CPUBoostProperty : HelperProperty<bool, PowerManager>, IHardwareApplyResult
    {
        // Kept while Auto has boost on, so that it doesn't stay on if the helper is stopped hard.
        private const string OnForAutoKey = "CPUBoostOnForAuto";

        // The user's choice and Auto's come from different threads.
        private readonly object applyLock = new object();
        private bool isOnForAuto;

        public bool LastApplySucceeded { get; private set; } = true;
        public string LastApplyFailureReason { get; private set; }

        // Track whether the user has explicitly changed this value
        // On fresh install, we read from system but don't write back unless user changes it
        private bool _hasUserModified = false;
        private bool _initialValue;

        /// <param name="inValue">Whether Windows lets the CPU boost now.</param>
        public CPUBoostProperty(bool inValue, PowerManager inManager) : base(inValue && !IsLeftOn(), null, Function.CPUBoost, inManager)
        {
            _initialValue = Value;
            if (!IsLeftOn()) return;

            Logger.Info("CPU Boost: switching off what Auto power mode had left on");
            if (inValue) Write();
            LocalSettingsHelper.SetValue(OnForAutoKey, false);
        }

        private static bool IsLeftOn() => LocalSettingsHelper.TryGetValue<bool>(OnForAutoKey, out var isOn) && isOn;

        /// <summary>
        /// Lets the CPU boost for <see cref="AutoPowerMode"/> although the user has it off.
        /// The user's setting stays as it is and counts again afterwards.
        /// </summary>
        public void UseInAuto(bool isOn)
        {
            lock (applyLock)
            {
                if (isOn == isOnForAuto) return;
                isOnForAuto = isOn;
                if (isOn) LocalSettingsHelper.SetValue(OnForAutoKey, true);
                if (!Value) Write();
                if (!isOn) LocalSettingsHelper.SetValue(OnForAutoKey, false);
            }
        }

        private bool Write()
        {
            bool isOn = Value || isOnForAuto;
            bool dcOk = PowerManager.SetCpuBoostMode(false, isOn);
            bool acOk = PowerManager.SetCpuBoostMode(true, isOn);
            return dcOk && acOk;
        }

        /// <summary>Writes the value to Windows in any case, also one that it had at startup.</summary>
        public void Apply(bool newValue)
        {
            _hasUserModified = true;
            ForceSetValue(newValue);
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);

            // Only apply to system if user has explicitly changed the value
            // This prevents overwriting system settings on first startup/sync
            if (!_hasUserModified)
            {
                // Apply when the value diverged from the initial system read, OR when it arrives at
                // runtime with the widget connected (a genuine user/profile change). The incoming value
                // can legitimately EQUAL our stale initial when the real hardware state drifted in the
                // meantime (another control/profile/power-plan changed it), in which case the old
                // equality-only skip left boost in the wrong state. Only skip the pre-connect
                // fresh-startup echo of an unchanged value.
                if (Value != _initialValue || Program.IsPipeConnected)
                {
                    _hasUserModified = true;
                }
                else
                {
                    // Value is same as initial and no widget yet - fresh-startup sync, don't write to system.
                    // Nothing was attempted, so there is nothing to report as failed.
                    Logger.Debug($"CPU Boost: Skipping system write - value unchanged from initial ({Value})");
                    LastApplySucceeded = true;
                    LastApplyFailureReason = null;
                    return;
                }
            }

            lock (applyLock)
            {
                LastApplySucceeded = Write();
            }
            LastApplyFailureReason = LastApplySucceeded ? null : "CPU Boost could not be applied.";
        }
    }
}
