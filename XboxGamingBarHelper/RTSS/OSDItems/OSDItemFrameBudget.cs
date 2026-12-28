using System;
using System.Drawing;
using XboxGamingBarHelper.PresentMon;
using XboxGamingBarHelper.RTSS.Styles;

namespace XboxGamingBarHelper.RTSS.OSDItems
{
    /// <summary>
    /// What limits the frame rate, and by how much (#66):
    ///
    ///   GPU bound by 35%   the CPU is done 35% sooner than the GPU
    ///   CPU bound by 20%   the GPU has nothing to do 20% of the time
    ///   FPS cap            neither is busy: a frame rate limit or V-Sync
    ///
    /// Hidden while PresentMon gives no data: no game running, or one it can't see.
    /// </summary>
    internal class OSDItemFrameBudget : OSDItem
    {
        private readonly Func<int> getFpsLimit;
        private readonly FrameLimitJudge judge = new FrameLimitJudge();
        private int judgedUpdate;

        public OSDItemFrameBudget(Func<int> getFpsLimit) : base("LIMIT", "FrameBudget", Color.Orange)
        {
            this.getFpsLimit = getFpsLimit;
        }

        public override string GetOSDString(int osdLevel)
        {
            if (!Update()) return string.Empty;

            string margin = judge.Margin >= 0 ? " " + MarginText : "";
            return $"{GetNameString()} <C={ApplyOpacity("FFFF00")}>{LimitText}<C={GetTextColorWithOpacity()}>{margin}";
        }

        public override OverlayReading GetReading()
        {
            if (!Update()) return null;

            string color = judge.Limit == FrameLimit.Gpu ? OverlayColors.Gpu
                : judge.Limit == FrameLimit.Cpu ? OverlayColors.Cpu
                : OverlayColors.Value;
            var reading = new OverlayReading("Limit", OverlayColors.Muted).Add(LimitText, color, "GPU bound");
            return judge.Margin >= 0 ? reading.Add(MarginText, OverlayColors.Value, "by 00%") : reading;
        }

        private string LimitText => judge.Limit == FrameLimit.Gpu ? "GPU bound"
            : judge.Limit == FrameLimit.Cpu ? "CPU bound"
            : "FPS cap";

        private string MarginText => $"by {judge.Margin}%";

        private bool Update()
        {
            var pm = Program.PresentMonMetrics;
            if (pm == null || !pm.IsLive(3000)) return false;

            int update = pm.UpdateCount;
            if (update != judgedUpdate)
            {
                judgedUpdate = update;
                pm.GetRates(out double rendered, out double displayed);
                judge.Update(pm.GpuBusyPct, pm.BusiestThreadPct, pm.AllThreadsPct, pm.CpuBusyPct, pm.IsFrameGeneration, rendered, displayed, getFpsLimit());
            }
            return judge.Limit != FrameLimit.Unknown;
        }
    }
}
