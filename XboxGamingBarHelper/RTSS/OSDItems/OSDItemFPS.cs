using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using XboxGamingBarHelper.PresentMon;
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
            ReadDisplay();
            string display = (resolution != null ? " " + resolution : "") + (refreshRate != null ? " " + refreshRate : "");
            var pm = Program.PresentMonMetrics;
            if (pm != null && pm.IsLive(3000))
            {
                int rendered = pm.RenderedFps;
                string upscaler = GetUpscalerName(pm);
                if (upscaler != null) upscaler = " " + upscaler;
                if (rendered > 0 && pm.IsFrameGeneration)
                {
                    // The shown rate first, then the real one: "80 DLSS 3x (26 fps) 38.5 ms".
                    // <FT> would jump between the short and long gaps of generated
                    // frames, so show the time of a real frame.
                    string ms = (1000.0 / rendered).ToString("F1", CultureInfo.InvariantCulture);
                    return $"<C={tc}>{pm.DisplayedFps} {GetGenerationName(pm)} <C={yellow}>({rendered} fps) {ms} ms<C={tc}>{display}{upscaler}";
                }
                if (rendered > 0)
                {
                    return $"<C={tc}>{rendered} fps <C={yellow}><FT> ms<C={tc}>{display}{upscaler}";
                }
            }
            return $"<C={tc}><FR> FPS <C={yellow}><FT> ms<C={tc}>{display}";
        }

        // Of the display the game is on, null if unknown.
        private string resolution;
        private string refreshRate;
        private long displayReadAt;

        /// <summary>Reads resolution and refresh rate, at most once a second.</summary>
        private void ReadDisplay()
        {
            long now = Stopwatch.GetTimestamp();
            if (displayReadAt != 0 && now - displayReadAt < Stopwatch.Frequency) return;
            displayReadAt = now;

            Windows.User32.TryGetActiveDisplayMode(out int width, out int height, out int rate);
            // The number of lines, like "1440p". On an upright display that is the shorter side.
            int lines = Math.Min(width, height);
            resolution = lines > 0 ? lines.ToString(CultureInfo.InvariantCulture) + "p" : null;
            // Windows answers 0 or 1 for "the display's default".
            refreshRate = rate > 1 ? rate.ToString(CultureInfo.InvariantCulture) + " Hz" : null;
        }

        /// <summary>What generates the frames and how many it makes of one, "FG" if unknown.</summary>
        private static string GetGenerationName(PresentMonMetrics pm)
        {
            var kind = pm.GenerationKind;
            if (kind == FrameGenerationKind.Unknown) return "FG";
            string name = kind == FrameGenerationKind.LosslessScaling ? "LSFG" : kind.ToString();
            return name + " " + pm.GenerationFactor.ToString(CultureInfo.InvariantCulture) + "x";
        }

        /// <summary>What upscales the picture, worded so that it can't be mixed up with frame generation. Null if unknown.</summary>
        private static string GetUpscalerName(PresentMonMetrics pm)
        {
            switch (pm.Upscaler)
            {
                case UpscalerKind.DLSS: return "DLSS Upscaling";
                case UpscalerKind.DLSSRayReconstruction: return "DLSS RR";
                case UpscalerKind.FSR4: return "FSR 4 Upscaling";
                case UpscalerKind.FSR4Lite: return "FSR 4 Lite Upscaling";
                default: return null;
            }
        }

        /// <summary>FPS for the Panel, Bar and Text styles, see GetOSDString for the choices made.</summary>
        public void Fill(OverlayContent content)
        {
            content.Fps = "<FR>";
            content.FrameTime = "<FT> ms";
            ReadDisplay();
            content.Resolution = resolution;
            content.RefreshRate = refreshRate;

            var pm = Program.PresentMonMetrics;
            if (pm == null || !pm.IsLive(3000) || pm.RenderedFps <= 0) return;

            int rendered = pm.RenderedFps;
            int shown = rendered;
            if (pm.IsFrameGeneration)
            {
                shown = pm.DisplayedFps;
                content.FpsUnit = GetGenerationName(pm);
                content.BaseFps = rendered.ToString(CultureInfo.InvariantCulture);
                content.FrameTime = (1000.0 / rendered).ToString("F1", CultureInfo.InvariantCulture) + " ms";
            }
            content.Fps = shown.ToString(CultureInfo.InvariantCulture);
            content.Upscaler = GetUpscalerName(pm);
            content.FpsWidest = shown >= 100 ? "000" : "00";
        }
    }
}
