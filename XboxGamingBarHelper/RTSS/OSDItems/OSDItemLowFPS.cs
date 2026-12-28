using System;
using System.Drawing;
using System.Globalization;
using XboxGamingBarHelper.RTSS.Styles;

namespace XboxGamingBarHelper.RTSS.OSDItems
{
    /// <summary>
    /// 1% low of the shown frames, see <see cref="PresentMon.OnePercentLow"/>. Hidden until
    /// there are enough frames, a few seconds after the game starts.
    /// </summary>
    internal class OSDItemLowFPS : OSDItem
    {
        private readonly Func<int> getRtssLow;

        /// <param name="getRtssLow">1% low from RTSS, for games PresentMon can't see. 0 if unknown.</param>
        public OSDItemLowFPS(Func<int> getRtssLow) : base("1% LOW", "LowFPS", Color.Orange)
        {
            this.getRtssLow = getRtssLow;
        }

        /// <summary>True when PresentMon gives the frame rate, the same choice as in OSDItemFPS.</summary>
        public static bool HasPresentMon
        {
            get
            {
                var pm = Program.PresentMonMetrics;
                return pm != null && pm.IsLive(3000) && pm.RenderedFps > 0;
            }
        }

        /// <summary>The number, or null if it isn't known.</summary>
        public string Text
        {
            get
            {
                int low = HasPresentMon ? Program.PresentMonMetrics.LowFps : getRtssLow();
                return low > 0 ? low.ToString(CultureInfo.InvariantCulture) : null;
            }
        }

        public override string GetOSDString(int osdLevel)
        {
            string low = Text;
            return low != null ? $"{GetNameString()} {low} fps" : string.Empty;
        }

        /// <summary>Its own line, only used when the FPS are turned off.</summary>
        public override OverlayReading GetReading()
        {
            string low = Text;
            return low != null ? new OverlayReading("1% low", OverlayColors.Muted) { IsShort = true }.Add(low + " FPS", OverlayColors.Value, "000 FPS") : null;
        }
    }
}
