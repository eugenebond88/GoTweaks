using System.Drawing;
using System.Globalization;
using XboxGamingBarHelper.RTSS.Styles;

namespace XboxGamingBarHelper.RTSS.OSDItems
{
    internal class OSDItemFPS : OSDItem
    {
        public OSDItemFPS() : base("FPS", "FPS", Color.Red)
        {
        }

        public override string GetOSDString(int osdLevel)
        {
            // FPS and frametime - uses text color, yellow for frametime then back to text color
            // Apply opacity to all colors for OLED protection
            var tc = GetTextColorWithOpacity();
            var yellow = ApplyOpacity("FFFF00");

            // PresentMon tells the frames the game renders itself from the ones frame
            // generation adds (see PresentMonMetrics). Without it, or when nothing is
            // generated, RTSS fills in its own <FR> and <FT>.
            // The 3 s match PresentMonMetrics' hold window: frames arrive in bursts, a
            // shorter gate would flap to the RTSS fallback in between.
            var pm = Program.PresentMonMetrics;
            if (pm != null && pm.IsLive(3000))
            {
                int rendered = pm.RenderedFps;
                if (rendered > 0 && pm.IsFrameGeneration)
                {
                    // The shown rate first, then the real one: "80 FG (26 fps) 38.5 ms".
                    // <FT> would jump between the short and long gaps of generated
                    // frames, so show the time of a real frame.
                    string ms = (1000.0 / rendered).ToString("F1", CultureInfo.InvariantCulture);
                    return $"<C={tc}>{pm.DisplayedFps} FG <C={yellow}>({rendered} fps) {ms} ms<C={tc}>";
                }
                if (rendered > 0)
                {
                    return $"<C={tc}>{rendered} fps <C={yellow}><FT> ms<C={tc}>";
                }
            }
            return $"<C={tc}><FR> FPS <C={yellow}><FT> ms<C={tc}>";
        }

        /// <summary>FPS for the Panel, Bar and Text styles, see GetOSDString for the choices made.</summary>
        public void Fill(OverlayContent content)
        {
            content.Fps = "<FR>";
            content.FrameTime = "<FT> ms";

            var pm = Program.PresentMonMetrics;
            if (pm == null || !pm.IsLive(3000) || pm.RenderedFps <= 0) return;

            int rendered = pm.RenderedFps;
            int shown = rendered;
            if (pm.IsFrameGeneration)
            {
                shown = pm.DisplayedFps;
                content.BaseFps = rendered.ToString(CultureInfo.InvariantCulture);
                content.FrameTime = (1000.0 / rendered).ToString("F1", CultureInfo.InvariantCulture) + " ms";
            }
            content.Fps = shown.ToString(CultureInfo.InvariantCulture);
            content.FpsWidest = shown >= 100 ? "000" : "00";
        }
    }
}
