using System;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>
    /// The 1% low: the average frame rate of the slowest 1% of the frames. Shows stutter
    /// that the normal frame rate hides.
    /// </summary>
    internal static class OnePercentLow
    {
        /// <summary>With fewer frames, 1% is less than one frame.</summary>
        public const int MinFrames = 100;

        /// <summary>A longer gap is a loading screen or a game in the background, no frame.</summary>
        public const double MaxFrameMs = 1000;

        /// <param name="frameMs">Frame times in milliseconds, in any order. Gets sorted.</param>
        /// <param name="count">How many of them to use, from the start.</param>
        /// <returns>Frames per second, 0 with too few frames.</returns>
        public static int FromFrameTimes(double[] frameMs, int count)
        {
            if (count < MinFrames) return 0;

            Array.Sort(frameMs, 0, count);
            int slowest = count / 100;
            double sum = 0;
            for (int i = count - slowest; i < count; i++) sum += frameMs[i];
            return sum > 0 ? (int)Math.Round(1000 * slowest / sum) : 0;
        }

        /// <summary>
        /// The same from the times at which frames were shown.
        ///
        /// Generated frames are handed over in clumps and spread evenly later, so the gaps
        /// between them say nothing. A whole group, the game's own frame and those generated
        /// from it, takes as long as it is on screen: each frame counts as its share of that.
        /// </summary>
        /// <param name="times">In ticks, nearly in order. Gets sorted.</param>
        /// <param name="groupSize">Frames shown per frame of the game, 1 without frame generation.</param>
        public static int FromTimes(long[] times, int groupSize, long ticksPerSecond)
        {
            Array.Sort(times);
            var frameMs = new double[times.Length];
            int count = 0;
            for (int i = groupSize; i < times.Length; i++)
            {
                double groupMs = (times[i] - times[i - groupSize]) * 1000.0 / ticksPerSecond;
                if (groupMs > 0 && groupMs <= MaxFrameMs) frameMs[count++] = groupMs / groupSize;
            }
            return FromFrameTimes(frameMs, count);
        }
    }
}
