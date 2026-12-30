using Shared.Data;
using Shared.Enums;
using XboxGamingBarHelper.Core;

namespace XboxGamingBarHelper.AMD.Properties
{
    internal class AMDFsrOverrideSupportedProperty : HelperProperty<bool, AMDManager>
    {
        public AMDFsrOverrideSupportedProperty(bool inValue, AMDManager inManager) : base(inValue, null, Function.AMDFsrOverrideSupported, inManager)
        {
        }
    }

    internal class AMDFsrOverrideEnabledProperty : HelperProperty<bool, AMDManager>, IHardwareApplyResult
    {
        public bool LastApplySucceeded { get; private set; } = true;
        public string LastApplyFailureReason { get; private set; }

        public AMDFsrOverrideEnabledProperty(bool inValue, AMDManager inManager) : base(inValue, null, Function.AMDFsrOverrideEnabled, inManager)
        {
        }

        public override bool SetValue(object newValue, long updatedTime = 0)
        {
            bool prev = Value;
            bool result = base.SetValue(newValue, updatedTime);
            // Also when the value is the known one: the driver may have been changed elsewhere,
            // see AMDRadeonAntiLagEnabledProperty.
            if (result && prev == Value) ApplyToDriver();
            return result;
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);
            ApplyToDriver();
        }

        private void ApplyToDriver()
        {
            if (Manager.AMDFsrOverrideSetting == null) return;
            // Before writing, so that the driver's own notice doesn't bring the old value back.
            Manager.AMD3DSettingsChangedListener?.NotifyFsrOverrideChanged();
            LastApplySucceeded = Manager.AMDFsrOverrideSetting.SetEnabled(Value);
            LastApplyFailureReason = LastApplySucceeded ? null : "The FSR override could not be changed.";
            Logger.Info($"FSR override {(Value ? "on" : "off")}: {(LastApplySucceeded ? "applied" : "failed")}");
        }
    }
}
