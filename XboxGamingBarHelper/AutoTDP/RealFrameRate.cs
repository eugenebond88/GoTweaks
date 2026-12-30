using XboxGamingBarHelper.PresentMon;

namespace XboxGamingBarHelper.AutoTDP
{
    /// <summary>
    /// The frames per second the game renders itself, without the ones frame generation adds.
    ///
    /// RTSS counts them all. PresentMon tells them apart, but its data can be seconds old, too
    /// old to steer by. So the rate comes from RTSS and only the share of the game's own
    /// frames from PresentMon.
    ///
    /// Frames added behind RTSS, by the driver (AFMF) or by another program (Lossless Scaling),
    /// are not in its count. PresentMon's values show which of the two it is.
    /// </summary>
    internal sealed class RealFrameRate
    {
        // PresentMon's values are the older ones: right after a jump they can mislead.
        private const int UpdatesToSwitch = 3;

        private bool isGenerating;
        private bool isCounted;
        private int contradictions;
        private int lastUpdate;

        /// <summary>Frames RTSS counts for each of the game's own, 1 without frame generation.</summary>
        public int CountedPerFrame { get; private set; } = 1;

        /// <param name="countedFps">RTSS's frame rate of the game.</param>
        /// <param name="metrics">PresentMon's values for the same game, null if it isn't available.</param>
        public double FromCounted(double countedFps, PresentMonMetrics metrics)
        {
            double rendered = 0, displayed = 0;
            if (countedFps > 0 && metrics != null && metrics.IsFrameGeneration)
            {
                metrics.GetRates(out rendered, out displayed);
            }
            if (rendered <= 0 || displayed <= rendered)
            {
                isGenerating = false;
                CountedPerFrame = 1;
                return countedFps;
            }

            if (!isGenerating)
            {
                isGenerating = true;
                isCounted = metrics.GenerationKind != FrameGenerationKind.AFMF
                    && metrics.GenerationKind != FrameGenerationKind.LosslessScaling;
                contradictions = 0;
                lastUpdate = metrics.UpdateCount;
            }
            else if (metrics.UpdateCount != lastUpdate)
            {
                lastUpdate = metrics.UpdateCount;
                // Is RTSS closer to the shown rate than to the game's own?
                bool looksCounted = countedFps * countedFps > rendered * displayed;
                contradictions = looksCounted == isCounted ? 0 : contradictions + 1;
                if (contradictions >= UpdatesToSwitch)
                {
                    isCounted = looksCounted;
                    contradictions = 0;
                }
            }

            CountedPerFrame = isCounted ? metrics.GenerationFactor : 1;
            return isCounted ? countedFps * rendered / displayed : countedFps;
        }
    }
}
