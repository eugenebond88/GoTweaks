using System;
using Shared.Enums;
using XboxGamingBarHelper.Core;

namespace XboxGamingBarHelper.RTSS
{
    /// <summary>
    /// Name of another RTSS overlay that asks for a different font than ours, empty if there is
    /// none. RTSS then makes both fonts anew for every frame, which takes several milliseconds.
    /// Read-only for the widget, which shows a warning.
    /// </summary>
    internal class OverlayFontConflictProperty : HelperProperty<string, RTSSManager>
    {
        // Another overlay may come and go; only a lasting conflict is worth a warning.
        private const int NeededTimes = 5;
        private int timesSeen;

        public OverlayFontConflictProperty(RTSSManager inManager) : base("", null, Function.OverlayFontConflict, inManager)
        {
        }

        /// <param name="otherOverlay">Null if there is no conflict right now.</param>
        public void Report(string otherOverlay)
        {
            timesSeen = otherOverlay == null ? 0 : Math.Min(NeededTimes, timesSeen + 1);
            if (otherOverlay != null && timesSeen < NeededTimes) return;

            string value = otherOverlay ?? "";
            if (value == Value) return;
            if (value.Length > 0) Logger.Warn($"The overlay '{value}' uses another font than ours, which slows games down.");
            else Logger.Info("No other overlay uses another font any more.");
            SetValue(value); // also sends it to the widget
        }
    }
}
