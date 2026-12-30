using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace XboxGamingBarHelper.RTSS.Styles
{
    /// <summary>How the overlay looks. The widget sends the name in the OSD config ("Style:Panel").</summary>
    internal enum OverlayStyle
    {
        Classic,
        Panel,
        Bar,
        Text
    }

    /// <summary>Colors of the Panel, Bar and Text styles, RRGGBB or AARRGGBB.</summary>
    internal static class OverlayColors
    {
        public const string Value = "FFFFFF";
        public const string Muted = "A8B3C2";
        public const string Cpu = "4CC2FF";
        public const string Gpu = "7EE787";
        public const string Memory = "C9B6FF";
        public const string Battery = "FFC857";
        public const string Good = "7EE787";
        public const string Warning = "FFA657";
        public const string Danger = "FF7B72";
        public const string Background = "C8101418";
        public const string Track = "38FFFFFF";
        public const string Divider = "48FFFFFF";
        public const string Chip = "48A78BFA";
        public const string ChipText = "D9CCFF";

        /// <summary>A temperature stays quiet until it is high.</summary>
        public static string ForTemperature(float celsius) =>
            celsius >= 90 ? Danger : celsius >= 80 ? Warning : Muted;
    }

    /// <summary>One piece of text of a reading.</summary>
    internal sealed class OverlayCell
    {
        public readonly string Text;
        public readonly string Color;

        /// <summary>
        /// Text as wide as this cell gets in normal use. Room is kept for it, so that the
        /// overlay doesn't move when a number gets one more digit.
        /// </summary>
        public readonly string Widest;

        public OverlayCell(string text, string color = OverlayColors.Muted, string widest = null)
        {
            Text = text;
            Color = color;
            Widest = widest ?? text;
        }
    }

    /// <summary>One item of the overlay, without any formatting. The styles decide where it goes.</summary>
    internal sealed class OverlayReading
    {
        private static readonly string Degree = DegreeSign();

        public readonly string Label;
        public readonly string Color;

        /// <summary>True for a load that gets a usage bar in the Panel style.</summary>
        public bool IsMeter;

        /// <summary>0 to 100 for a meter, -1 if unknown.</summary>
        public float Percent = -1;

        /// <summary>The main number, or null.</summary>
        public OverlayCell Main;

        public readonly List<OverlayCell> Details = new List<OverlayCell>();

        /// <summary>Clock speed, or null if not asked for.</summary>
        public OverlayCell Clock;

        /// <summary>A short remark in small letters, or null.</summary>
        public OverlayCell Tag;

        /// <summary>Short enough to share a line with another short one in the Panel style.</summary>
        public bool IsShort;

        /// <summary>The value explains itself, so the Bar style leaves the label out.</summary>
        public bool HideLabelInBar;

        public OverlayReading(string label, string color)
        {
            Label = label;
            Color = color;
        }

        public IEnumerable<OverlayCell> AllCells()
        {
            if (Main != null) yield return Main;
            foreach (var cell in Details) yield return cell;
            if (Clock != null) yield return Clock;
            if (Tag != null) yield return Tag;
        }

        public OverlayReading AsMeter(float percent)
        {
            IsMeter = true;
            Percent = percent;
            Main = new OverlayCell(Number(percent, "%"), OverlayColors.Value, "100%");
            return this;
        }

        public OverlayReading Add(string text, string color = OverlayColors.Muted, string widest = null)
        {
            Details.Add(new OverlayCell(text, color, widest));
            return this;
        }

        public OverlayReading AddTemperature(float celsius) =>
            Add(Number(celsius, Degree), OverlayColors.ForTemperature(celsius), "00" + Degree);

        /// <summary>Memory in use of the total, both in GB.</summary>
        public OverlayReading AddMemory(float used, float total)
        {
            if (used < 0 || total <= 0) return Add("-");
            string all = total.ToString("F1", CultureInfo.InvariantCulture) + " GB";
            return Add(used.ToString("F1", CultureInfo.InvariantCulture) + " / " + all, OverlayColors.Muted, all.Replace(" GB", "") + " / " + all);
        }

        public OverlayReading WithClock(float megahertz)
        {
            Clock = new OverlayCell(Number(megahertz, " MHz"), OverlayColors.Muted, "0000 MHz");
            return this;
        }

        /// <summary>A whole number with its unit, or "-" if the sensor gives nothing.</summary>
        public static string Number(float value, string unit) =>
            value < 0 || float.IsNaN(value) ? "-" : Math.Floor(value).ToString(CultureInfo.InvariantCulture) + unit;

        public static string Duration(double seconds)
        {
            int minutes = (int)(seconds / 60);
            return minutes >= 60 ? $"{minutes / 60} h {minutes % 60} m" : $"{minutes} m";
        }

        /// <summary>
        /// RTSS reads one byte per character. Where the Windows language has no such byte for the
        /// degree sign (Japanese, Chinese, Korean), write C.
        /// </summary>
        private static string DegreeSign()
        {
            byte[] bytes = Encoding.Default.GetBytes("\u00B0");
            return bytes.Length == 1 && bytes[0] == 0xB0 ? "\u00B0" : "C";
        }
    }

    /// <summary>Everything one overlay picture shows.</summary>
    internal sealed class OverlayContent
    {
        /// <summary>Frames shown per second, or null to leave FPS out. May be an RTSS tag.</summary>
        public string Fps;

        /// <summary>Text as wide as Fps, see OverlayCell.Widest.</summary>
        public string FpsWidest = "000";

        /// <summary>Frames the game itself renders per second, or null without frame generation.</summary>
        public string BaseFps;

        /// <summary>1% low of Fps, or null to leave it out.</summary>
        public string LowFps;

        /// <summary>What Fps counts: plain frames, or what generates them, like "DLSS 2x".</summary>
        public string FpsUnit = "FPS";

        /// <summary>What enlarges the game's picture, or null if unknown.</summary>
        public string Upscaler;

        /// <summary>Time per frame with its unit. May hold an RTSS tag.</summary>
        public string FrameTime;

        /// <summary>Lines of the display, like "1440p", or null if unknown.</summary>
        public string Resolution;

        /// <summary>Refresh rate of the display with its unit, or null if unknown.</summary>
        public string RefreshRate;

        public readonly List<OverlayReading> Readings = new List<OverlayReading>();

        public bool ShowGraph;
        public bool GraphAtBottom;

        /// <summary>Frame time at the top edge of the graph.</summary>
        public float GraphMaxMs = 50;

        /// <summary>The user's own RTSS tags, or null.</summary>
        public string CustomTags;
    }
}
