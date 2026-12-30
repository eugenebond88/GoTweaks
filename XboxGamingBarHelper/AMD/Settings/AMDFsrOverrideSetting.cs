namespace XboxGamingBarHelper.AMD.Settings
{
    /// <summary>
    /// The driver's switch that gives games with a replaceable FSR the driver's own FSR 4.
    /// A game notices a change only when it starts the next time.
    /// </summary>
    internal class AMDFsrOverrideSetting : AMDSetting<IADLX3DFidelityFXSuperResolution>
    {
        public AMDFsrOverrideSetting(IADLX3DFidelityFXSuperResolution setting) : base(setting)
        {
        }
    }
}
