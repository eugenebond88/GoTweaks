using System;
using System.Collections.Generic;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>
    /// How evenly a game's own frames reach the display. Two scenes with the same frame rate
    /// can look smooth or like a mess, depending on how much the frame time jumps.
    /// </summary>
    internal sealed class FramePacing
    {
        // One long hitch, for example from loading, mustn't decide alone.
        private const int LongestInMedians = 5;

        public int Frames { get; private set; }

        /// <summary>Average time of a frame.</summary>
        public double AverageMs { get; private set; }

        /// <summary>Average difference between a frame's time and that of the next one, 0 if perfectly even.</summary>
        public double JumpMs { get; private set; }

        /// <summary>Average of the slowest 1% of the frames, at least one.</summary>
        public double SlowestMs { get; private set; }

        /// <summary>Lower is better: slow frames and uneven ones both add to it.</summary>
        public double FeltMs => AverageMs + JumpMs;

        public double Fps => AverageMs > 0 ? 1000 / AverageMs : 0;

        /// <param name="frameMs">Frame times in milliseconds, in the order they were shown.</param>
        /// <returns>Null without enough frames.</returns>
        public static FramePacing From(IReadOnlyList<double> frameMs)
        {
            int count = frameMs.Count;
            if (count < 10) return null;

            var sorted = new double[count];
            for (int i = 0; i < count; i++) sorted[i] = frameMs[i];
            Array.Sort(sorted);
            double longest = sorted[count / 2] * LongestInMedians;

            double sum = 0, jumps = 0, last = 0;
            for (int i = 0; i < count; i++)
            {
                double time = Math.Min(frameMs[i], longest);
                sum += time;
                if (i > 0) jumps += Math.Abs(time - last);
                last = time;
            }

            int slowest = Math.Max(1, count / 100);
            double slowestSum = 0;
            for (int i = count - slowest; i < count; i++) slowestSum += sorted[i];

            return new FramePacing
            {
                Frames = count,
                AverageMs = sum / count,
                JumpMs = jumps / (count - 1),
                SlowestMs = slowestSum / slowest,
            };
        }
    }
}
