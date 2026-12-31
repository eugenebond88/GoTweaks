using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using XboxGamingBarHelper.PresentMon;

namespace XboxGamingBarHelper.Power
{
    /// <summary>What <see cref="AutoPowerMode"/> needs to know, about once a second.</summary>
    internal sealed class GameLoad
    {
        /// <summary>The running game, null without one.</summary>
        public string Game;
        public bool IsInFront;
        /// <summary>The external graphics card draws its own power, the CPU doesn't share with it.</summary>
        public bool HasExternalGpu;
        /// <summary>AutoTDP follows the frame rate too, both at once would work against each other.</summary>
        public bool IsAutoTdpOn;
        /// <summary>The user's own CPU boost setting is off, so Auto may switch it on.</summary>
        public bool CanBoost;
        /// <summary>The time the display needs for one refresh, 0 if unknown.</summary>
        public double RefreshMs;

        /// <summary>The values below are new.</summary>
        public bool IsNew;
        public FrameLimit Limit;
        /// <summary>Percent by which the part that isn't the limit is done sooner, -1 if unknown.</summary>
        public int Spare;
        /// <summary>Percent of the time the game's busiest thread ran, -1 if unknown.</summary>
        public int BusiestThread = -1;
        /// <summary>Times of the game's own frames since the last values, in milliseconds.</summary>
        public double[] FrameTimes;

        // For the log only
        public float CpuWatts;
        public float GpuWatts;
    }

    /// <summary>
    /// Chooses the Windows power mode while a game runs on the built-in GPU, where CPU and GPU
    /// share one power limit:
    ///
    ///   CPU bound   Best Performance: the CPU gets the power
    ///   GPU bound   one step down at a time, so that the CPU leaves more of it to the GPU,
    ///               Efficiency only if the CPU has time to spare
    ///   otherwise   Balanced
    ///
    /// Without CPU boost the CPU stays near its base clock in every mode. So if the user has it
    /// off, a CPU bound game gets that too, until most of the CPU's time is left over.
    ///
    /// The mode changes what it is chosen by, as the CPU gets slower in the lower modes. So each
    /// step down is a trial: if the CPU becomes the limit, or the frames get slower or less even,
    /// it is undone and not tried again for a while. Boost is one too, as it takes power from the GPU.
    /// </summary>
    internal sealed class AutoPowerMode
    {
        public const int Efficiency = 0;
        public const int Balanced = 1;
        public const int Performance = 2;

        // Steps besides the modes
        private const int BoostOff = 3;
        private const int BoostOn = 4;
        private const int Steps = 5;

        // In seconds
        private const double SettleTime = 3;          // until a new mode shows in all measurements
        private const double ShortStay = 60;          // left sooner than this, a mode was the wrong choice
        private const double LongStay = 180;          // and after this the right one
        private const double FirstBlock = 60;
        private const double LongestBlock = 600;
        private const double NoGameTime = 10;
        private const double BackgroundTime = 300;    // Game Bar over the game is also background

        // In measurements, about one per second
        private const int CpuBoundUpdates = 3;
        private const int CloseUpdates = 5;
        private const int GpuBoundUpdates = 8;
        private const int FpsLimitUpdates = 20;
        private const int TrialUpdates = 12;
        private const int UnevenUpdates = 10;
        private const int IdleUpdates = 20;

        // Percent of time the CPU has to spare
        private const int SpareForEfficiency = 15;
        private const int SpareInEfficiency = 8;      // less, as the CPU is slower there

        // Percent of time the busiest thread may run to do without boost. That takes away about
        // 40 % of the clock, or more where Efficiency doesn't cap it.
        private const int BusyInEfficiency = 50;
        private const int BusyOtherwise = 35;

        private const double WorseBy = 1.05;
        private const double BetterBy = 0.95;
        private const double MissedBy = 1.15;         // boost, when the frames get this much slower without it
        private const double UnevenShare = 0.25;      // of the frame time, from one frame to the next

        private static readonly string[] Names = { "Efficiency", "Balanced", "Performance" };

        /// <summary>What was learned about a game while the helper runs.</summary>
        private sealed class Memory
        {
            public int Mode = Balanced;
            public bool Boost;
            public readonly int[] Failures = new int[Steps];
            public readonly double[] BlockedUntil = new double[Steps];
            public int UnevenFailures;
            public double UnevenBlockedUntil;
        }

        private sealed class Trial
        {
            public int Step;
            public int From;
            public bool FromBoost;
            public bool IsUp;        // has to bring something, a step down only mustn't cost anything
            public FramePacing Before;

            /// <summary>A step up because of uneven frames.</summary>
            public bool IsForPacing => IsUp && Step != BoostOn;
        }

        private readonly Action<string> log;
        private readonly Dictionary<string, Memory> memories = new Dictionary<string, Memory>();
        private Memory memory = new Memory();
        private string game;
        private double lastSeen;     // of any game
        private double lastInFront;
        private double lastFrames;

        private double modeSince;
        private int cameDownBy = -1; // the step
        private bool canBoost;
        private Trial trial;
        private FramePacing beforeCpuBound; // to log what the step up brought
        private FramePacing withBoost;      // just before it was undone
        private readonly List<GameLoad> updates = new List<GameLoad>(); // in this mode
        private int cpuBound;
        private int cpuTooSlow;
        private int gpuBound;
        private int gpuBoundWithRoom;
        private int cpuClose;
        private int fpsLimited;
        private int cpuIdle;

        public AutoPowerMode(Action<string> log)
        {
            this.log = log;
        }

        /// <summary>The Windows power mode to use: 0 = Efficiency, 1 = Balanced, 2 = Performance.</summary>
        public int Mode { get; private set; } = Balanced;

        public string ModeName => Names[Mode];

        /// <summary>CPU boost is needed although the user has it off.</summary>
        public bool Boost { get; private set; }

        /// <summary>The mode is being tried and may be undone.</summary>
        public bool IsTrial => trial != null;

        /// <summary>Call when the user switches to Auto. Goes on from the mode in use.</summary>
        public void Start(double now, int mode)
        {
            memories.Clear();
            memory = new Memory { Mode = mode };
            game = null;
            lastSeen = lastInFront = lastFrames = now;
            Mode = mode;
            Boost = false;
            Enter(now);
            log($"on, starting from {Names[mode]}");
        }

        /// <summary>Call about once a second. Times are in seconds.</summary>
        /// <returns>The mode to use from now on.</returns>
        public int Update(double now, GameLoad load)
        {
            canBoost = load.CanBoost;
            if (Boost && !canBoost)
            {
                // The user has switched it on, so it stays on.
                Boost = memory.Boost = false;
                if (trial != null && (trial.Step == BoostOn || trial.Step == BoostOff)) trial = null;
            }

            if (load.HasExternalGpu) return Rest(now, Performance, "the external graphics card has its own power");
            if (load.IsAutoTdpOn) return Rest(now, Balanced, "AutoTDP is on");

            if (load.Game == null)
            {
                if (game != null && now - lastSeen >= NoGameTime) game = null;
                return game == null && now - lastSeen >= NoGameTime ? Rest(now, Balanced, "no game is running") : Mode;
            }
            lastSeen = now;

            if (!load.IsInFront)
            {
                // It may be slowed down there, so its frames say nothing.
                return now - lastInFront >= BackgroundTime ? Rest(now, Balanced, "the game is in the background") : Mode;
            }
            lastInFront = now;
            if (load.Game != game) Switch(now, load.Game);

            if (!load.IsNew || load.Limit == FrameLimit.Unknown)
            {
                // Loading without a picture
                if (now - lastFrames >= NoGameTime && Mode == Efficiency) Change(now, Balanced, Boost, "no frames from the game");
                return Mode;
            }
            lastFrames = now;
            if (now - modeSince < SettleTime) return Mode;

            Add(load);
            if (now - modeSince >= LongStay) memory.Failures[Mode] = memory.Failures[Boost ? BoostOn : BoostOff] = 0;
            Decide(now, load.RefreshMs);
            return Mode;
        }

        private void Decide(double now, double refreshMs)
        {
            if (beforeCpuBound != null && updates.Count >= TrialUpdates)
            {
                log($"{Name(Mode, Boost)} brought {Describe(TrialUpdates)}; before: {Describe(beforeCpuBound)}");
                beforeCpuBound = null;
            }

            if (trial != null && trial.IsForPacing && Mode != Performance && cpuBound >= CpuBoundUpdates) trial = null;

            if (trial != null)
            {
                if (!trial.IsUp && cpuBound >= CpuBoundUpdates) Undo(now, "the CPU became the limit");
                else if (!trial.IsUp && Mode == Efficiency && cpuClose >= CloseUpdates) Undo(now, "the CPU has nothing to spare");
                else if (updates.Count >= TrialUpdates) Judge(now);
                return;
            }

            if (withBoost != null)
            {
                // The scene may have changed during the trial, for example from a menu into the
                // game. Then only the frames after it show what boost brought.
                if (cpuTooSlow >= CpuBoundUpdates && Pacing(cpuTooSlow)?.FeltMs > withBoost.FeltMs * MissedBy) memory.BlockedUntil[BoostOn] = now;
                if (updates.Count >= TrialUpdates) withBoost = null;
            }

            if (cpuTooSlow >= CpuBoundUpdates && canBoost && !Boost && now >= memory.BlockedUntil[BoostOn])
            {
                BlockIfShort(now);
                Try(now, BoostOn, "CPU bound");
            }
            else if (Mode != Performance && cpuBound >= CpuBoundUpdates)
            {
                var before = Pacing(TrialUpdates);
                BlockIfShort(now);
                Change(now, Performance, Boost, "CPU bound");
                beforeCpuBound = before;
            }
            else if (Mode == Efficiency && cpuClose >= CloseUpdates)
            {
                BlockIfShort(now);
                Change(now, Balanced, Boost, "the CPU has nothing to spare");
            }
            else if (Mode != Performance && now >= memory.UnevenBlockedUntil && IsUneven(refreshMs))
            {
                Try(now, Mode + 1, "uneven frames", true);
            }
            else if (Mode == Performance && now >= memory.BlockedUntil[Balanced] && (gpuBound >= GpuBoundUpdates || fpsLimited >= FpsLimitUpdates))
            {
                Try(now, Balanced, gpuBound > 0 ? "GPU bound" : "the frame rate limit is reached");
            }
            else if (Mode == Balanced && now >= memory.BlockedUntil[Efficiency] && gpuBoundWithRoom >= GpuBoundUpdates)
            {
                Try(now, Efficiency, "GPU bound, the CPU has time to spare");
            }
            else if (Boost && Mode != Performance && now >= memory.BlockedUntil[BoostOff] && cpuIdle >= IdleUpdates)
            {
                Try(now, BoostOff, "most of the CPU's time is left over");
            }
        }

        private void Try(double now, int step, string reason, bool isUp = false)
        {
            bool isBoost = step == BoostOn;
            var next = new Trial
            {
                Step = step,
                From = isBoost ? Performance : Mode, // without boost the game is CPU bound again
                FromBoost = Boost,
                IsUp = isUp || isBoost,
                // The scene may just have become heavier, so only compare with the CPU bound part of it.
                Before = Pacing(isBoost ? Math.Min(cpuTooSlow, TrialUpdates) : TrialUpdates),
            };
            Change(now, step < BoostOff ? step : next.From, isBoost || (Boost && step != BoostOff), reason);
            trial = next;
        }

        /// <summary>Compares the frames of the trial with those before it.</summary>
        private void Judge(double now)
        {
            var before = trial.Before;
            var after = Pacing(TrialUpdates);
            if (before != null && after != null)
            {
                bool failed = after.FeltMs > before.FeltMs * (trial.IsUp ? BetterBy : WorseBy);
                if (failed)
                {
                    Undo(now, trial.IsUp ? "it didn't help" : "the frames got slower or less even");
                    return;
                }
            }
            log($"staying in {Name(Mode, Boost)}: {Describe(TrialUpdates)}; before: {Describe(before)}");
            // The step up was right, so don't go straight back down.
            if (trial.IsForPacing) Block(now, trial.From);
            trial = null;
        }

        private void Undo(double now, string reason)
        {
            var undone = trial;
            var last = undone.Step == BoostOn ? Pacing(CloseUpdates) : null;
            log($"{Name(Mode, Boost)} is undone, {reason}: {Describe(TrialUpdates)}; before: {Describe(undone.Before)}");
            if (undone.IsForPacing)
            {
                memory.UnevenBlockedUntil = now + BlockTime(++memory.UnevenFailures);
            }
            else Block(now, undone.Step);
            Change(now, undone.From, undone.FromBoost, "back");
            withBoost = last;
        }

        private void BlockIfShort(double now)
        {
            if (cameDownBy >= 0 && now - modeSince < ShortStay) Block(now, cameDownBy);
        }

        private void Block(double now, int step)
        {
            memory.BlockedUntil[step] = now + BlockTime(++memory.Failures[step]);
        }

        private static double BlockTime(int failures) =>
            Math.Min(LongestBlock, FirstBlock * Math.Pow(2, Math.Min(failures, 10) - 1));

        private void Switch(double now, string newGame)
        {
            game = newGame;
            lastFrames = now;
            if (!memories.TryGetValue(newGame, out memory))
            {
                memory = new Memory { Mode = memories.Count == 0 ? Mode : Balanced };
                memories[newGame] = memory;
            }
            bool boost = memory.Boost && canBoost;
            if (memory.Mode != Mode || boost != Boost) Change(now, memory.Mode, boost, $"as last time in {newGame}");
            else Enter(now);
        }

        private int Rest(double now, int mode, string reason)
        {
            if (Mode != mode || Boost)
            {
                Mode = mode; // not by Change, the game keeps the mode it had
                Boost = false;
                Enter(now);
                log($"{Names[mode]}, {reason}");
            }
            // So that a game continues with its own mode
            game = null;
            return Mode;
        }

        private static string Name(int mode, bool boost) => Names[mode] + (boost ? " with CPU boost" : "");

        private void Change(double now, int mode, bool boost, string reason)
        {
            log($"{Name(Mode, Boost)} -> {Name(mode, boost)}, {reason}" + (updates.Count > 0 ? $": {Describe(TrialUpdates)}" : ""));
            int step = Boost && !boost ? BoostOff : mode < Mode ? mode : -1;
            Mode = memory.Mode = mode;
            Boost = memory.Boost = boost;
            Enter(now);
            cameDownBy = step;
        }

        private void Enter(double now)
        {
            modeSince = now;
            cameDownBy = -1;
            trial = null;
            beforeCpuBound = withBoost = null;
            updates.Clear();
            cpuBound = cpuTooSlow = gpuBound = gpuBoundWithRoom = cpuClose = fpsLimited = cpuIdle = 0;
        }

        private void Add(GameLoad load)
        {
            if (updates.Count >= TrialUpdates * 2) updates.RemoveAt(0);
            updates.Add(load);

            bool isGpu = load.Limit == FrameLimit.Gpu;
            Count(ref cpuBound, load.Limit == FrameLimit.Cpu);
            Count(ref cpuTooSlow, load.Limit == FrameLimit.Cpu && !IsFasterThanDisplay(load));
            Count(ref gpuBound, isGpu);
            Count(ref gpuBoundWithRoom, isGpu && (load.Spare < 0 || load.Spare >= SpareForEfficiency));
            Count(ref cpuClose, isGpu && load.Spare >= 0 && load.Spare < SpareInEfficiency);
            Count(ref fpsLimited, load.Limit == FrameLimit.FpsLimit);
            Count(ref cpuIdle, load.Limit != FrameLimit.Cpu && load.BusiestThread >= 0
                && load.BusiestThread <= (Mode == Efficiency ? BusyInEfficiency : BusyOtherwise));
        }

        private static void Count(ref int count, bool isTrue) => count = isTrue ? count + 1 : 0;

        /// <summary>As start screens and menus often are. A faster CPU would bring nothing there.</summary>
        private static bool IsFasterThanDisplay(GameLoad load)
        {
            var pacing = load.FrameTimes == null ? null : FramePacing.From(load.FrameTimes);
            return pacing != null && pacing.FeltMs < load.RefreshMs;
        }

        private bool IsUneven(double refreshMs)
        {
            if (updates.Count < UnevenUpdates) return false;
            var pacing = Pacing(UnevenUpdates);
            // Without variable refresh the display itself moves frames by up to half a refresh.
            return pacing != null && pacing.JumpMs > pacing.AverageMs * UnevenShare + refreshMs / 2;
        }

        private FramePacing Pacing(int count)
        {
            var times = new List<double>();
            for (int i = Math.Max(0, updates.Count - count); i < updates.Count; i++)
            {
                if (updates[i].FrameTimes != null) times.AddRange(updates[i].FrameTimes);
            }
            return FramePacing.From(times);
        }

        private static string Describe(FramePacing pacing) => pacing == null ? "no frame times"
            : string.Format(CultureInfo.InvariantCulture, "{0:F1} FPS, {1:F1} ms per frame, uneven by {2:F1} ms, slowest 1% {3:F0} ms",
                pacing.Fps, pacing.AverageMs, pacing.JumpMs, pacing.SlowestMs);

        private string Describe(int count)
        {
            var last = updates.Skip(Math.Max(0, updates.Count - count)).ToList();
            if (last.Count == 0) return "no data";
            return Describe(Pacing(count)) + string.Format(CultureInfo.InvariantCulture,
                ", {0} of {1} s CPU bound, {2} GPU bound, {3:F0}% to spare, CPU {4:F0} W, GPU {5:F0} W",
                last.Count(u => u.Limit == FrameLimit.Cpu), last.Count, last.Count(u => u.Limit == FrameLimit.Gpu),
                last.Average(u => Math.Max(0, u.Spare)), last.Average(u => u.CpuWatts), last.Average(u => u.GpuWatts));
        }
    }
}
