using System.Drawing;
using System.Globalization;
using XboxGamingBarHelper.RTSS.Styles;

namespace XboxGamingBarHelper.RTSS.OSDItems
{
    /// <summary>
    /// Time from input reaching the PC until it can be seen, see <see cref="PresentMon.InputDelay"/>.
    /// Hidden in games that don't make it measurable, and with frame generation other than DLSS.
    /// </summary>
    internal class OSDItemInputDelay : OSDItem
    {
        public OSDItemInputDelay() : base("INPUT DELAY", "InputDelay", Color.Orange)
        {
        }

        /// <summary>The number with its unit, or null if it isn't known.</summary>
        private static string Text
        {
            get
            {
                var pm = Program.PresentMonMetrics;
                int delay = pm != null && pm.IsLive(3000) ? pm.InputDelayMs : 0;
                return delay > 0 ? delay.ToString(CultureInfo.InvariantCulture) + " ms" : null;
            }
        }

        public override string GetOSDString(int osdLevel)
        {
            string delay = Text;
            return delay != null ? $"{GetNameString()} {delay}" : string.Empty;
        }

        /// <summary>A whole line: with this name it is too wide for half of the narrow panel.</summary>
        public override OverlayReading GetReading()
        {
            string delay = Text;
            return delay != null ? new OverlayReading("Input delay", OverlayColors.Muted).Add(delay, OverlayColors.Value, "000 ms") : null;
        }
    }
}
