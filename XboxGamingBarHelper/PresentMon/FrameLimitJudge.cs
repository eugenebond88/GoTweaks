using System;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>What keeps the game from rendering more frames.</summary>
    internal enum FrameLimit
    {
        Unknown,
        Cpu,
        Gpu,
        FpsLimit
    }

    /// <summary>
    /// Decides whether the CPU or the GPU limits the frame rate, and by how much: the percentage
    /// by which the other one is done sooner.
    ///
    /// The GPU's busy time decides, as the game can't make it look busier than it is. A GPU with
    /// pauses waits for frames from the CPU, unless something holds the frame rate back.
    /// </summary>
    internal sealed class FrameLimitJudge
    {
        private const int GpuFull = 92;
        // NVIDIA Reflex, always on with DLSS frame generation, keeps the GPU just below full:
        // 90 to 93 % in Cyberpunk 2077.
        private const int GpuFullWithFrameGeneration = 89;
        private const int GpuNoLongerFull = 86; // lower, so that the display doesn't flicker

        // A frame rate that stays this close to a usual limit this many times is held there.
        private const double SteadyTolerance = 0.004;
        private const int SteadyUpdates = 3;
        private int steadyCount;

        public FrameLimit Limit { get; private set; }

        /// <summary>Percent, or -1 if unknown or meaningless.</summary>
        public int Margin { get; private set; } = -1;

        /// <param name="gpuBusy">Percent of the time the GPU worked for the game.</param>
        /// <param name="busiestThread">Percent of the time the game's busiest thread ran, or -1.</param>
        /// <param name="allThreads">The same for all its threads together, or -1.</param>
        /// <param name="cpuUntilPresent">PresentMon's CPU busy time in percent. The rest is waiting while handing over the frame.</param>
        /// <param name="fpsLimit">The frame rate limit set in GoTweaks, 0 for none.</param>
        public void Update(int gpuBusy, int busiestThread, int allThreads, int cpuUntilPresent, bool isFrameGeneration, double renderedFps, double shownFps, int fpsLimit)
        {
            steadyCount = IsUsualLimit(renderedFps) || IsUsualLimit(shownFps) ? steadyCount + 1 : 0;

            if (gpuBusy <= 0)
            {
                Limit = FrameLimit.Unknown;
                Margin = -1;
            }
            else if (gpuBusy >= (Limit == FrameLimit.Gpu ? GpuNoLongerFull : isFrameGeneration ? GpuFullWithFrameGeneration : GpuFull))
            {
                Limit = FrameLimit.Gpu;
                Margin = busiestThread < 0 ? -1 : (int)Math.Round(Math.Max(0, 100 - busiestThread * 100.0 / gpuBusy));
            }
            else if (steadyCount >= SteadyUpdates || IsAt(fpsLimit, renderedFps) || IsAt(fpsLimit, shownFps)
                // V-Sync waits while handing over the frame, but frame generation hands over
                // frames on its own schedule. With a limit in the game its threads sleep.
                || (!isFrameGeneration && cpuUntilPresent < 80)
                || (busiestThread >= 0 && busiestThread < 40 && allThreads + gpuBusy < 90))
            {
                Limit = FrameLimit.FpsLimit;
                Margin = -1;
            }
            else
            {
                Limit = FrameLimit.Cpu;
                Margin = 100 - gpuBusy;
            }
        }

        private static bool IsAt(int limit, double fps) => limit > 0 && Math.Abs(fps - limit) <= Math.Max(1, limit * 0.02);

        private static bool IsUsualLimit(double fps)
        {
            if (fps < 20) return false;
            foreach (int limit in new[] { 24, 48, 72, 144, (int)Math.Round(fps / 5) * 5 })
            {
                if (Math.Abs(fps - limit) <= limit * SteadyTolerance) return true;
            }
            return false;
        }
    }
}
