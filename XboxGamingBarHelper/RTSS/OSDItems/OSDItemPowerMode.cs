using System.Drawing;
using XboxGamingBarHelper.Power;
using XboxGamingBarHelper.RTSS.Styles;

namespace XboxGamingBarHelper.RTSS.OSDItems
{
    /// <summary>
    /// The Windows power mode that <see cref="AutoPowerMode"/> uses right now, with "trial" while
    /// it finds out whether the mode is better. Hidden if the user has chosen a mode.
    /// </summary>
    internal class OSDItemPowerMode : OSDItem
    {
        private const string Trial = "trial";

        public OSDItemPowerMode() : base("POWER MODE", "PowerMode", Color.Orange)
        {
        }

        public override string GetOSDString(int osdLevel)
        {
            var auto = Program.ActiveAutoPowerMode;
            if (auto == null) return string.Empty;

            string trial = auto.IsTrial ? $" <C={ApplyOpacity("FFFF00")}>{Trial}<C={GetTextColorWithOpacity()}>" : "";
            return $"{GetNameString()} Auto: {auto.ModeName}{trial}";
        }

        /// <summary>In the color of the part that gets the power, like the limit above it.</summary>
        public override OverlayReading GetReading()
        {
            var auto = Program.ActiveAutoPowerMode;
            if (auto == null) return null;

            string color = auto.Mode == AutoPowerMode.Performance ? OverlayColors.Cpu
                : auto.Mode == AutoPowerMode.Efficiency ? OverlayColors.Gpu
                : OverlayColors.Value;
            var reading = new OverlayReading("Power mode", OverlayColors.Muted);
            if (auto.IsTrial) reading.Add(Trial, OverlayColors.Warning);
            return reading.Add("Auto: " + auto.ModeName, color, "Auto: Performance");
        }
    }
}
