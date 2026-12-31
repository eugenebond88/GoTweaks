using System;
using System.Collections.Generic;
using System.Diagnostics;
using NLog;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>
    /// Turns PresentMon's rows into two frame rates: the frames the game renders
    /// itself and the frames that are shown, which are more with frame generation.
    ///
    /// Producer: <see cref="PresentMonRunner"/>, one call per CSV row and one flush per
    /// second. Consumer: the overlay.
    ///
    /// The rates come from the rows' own timestamps, not from how many rows arrive per
    /// second: PresentMon buffers its output, so rows reach us in bursts of several
    /// seconds (issue #104, Legion Go 2). For the same reason a second without rows
    /// keeps the last values.
    ///
    /// How the game's own frames are recognised:
    ///   - labels: PresentMon names the generated frames (AFMF, XeSS, recent FSR);
    ///   - markers: PresentMon calls every DLSS frame "Application", so the game's own
    ///     rate comes from <see cref="FrameMarkerListener"/>, over the same time span;
    ///   - Lossless Scaling shows its frames from its own process.
    /// Older FSR frame generation gives no sign, then both rates are the same.
    /// What generates them comes from the labels or from <see cref="UpscalingSigns"/>.
    /// </summary>
    internal sealed class PresentMonMetrics
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private const double SmoothingAlpha = 0.5;
        private const double SmoothingLimit = 0.1;  // bigger changes are real, follow them at once
        private const int HoldMs = 3000;            // keep the last rates this long into a delivery gap
        private const double MinGeneratedRatio = 1.4; // 2x is the least real frame generation does
        private const int WindowsToSwitch = 2;      // one odd second must not flip the display
        private const int RecentUpdates = 5;        // for the log, which gets a line every 5 seconds
        private static readonly long Second = Stopwatch.Frequency;
        // Generated frames come in clumps, a shorter window would cut through them.
        private static readonly long MinWindow = Second * 9 / 10;
        // Long enough for several frames in the slowest 1%, short enough to follow the game.
        private static readonly long LowWindow = Second * 30;

        /// <summary>The rows of one swap chain since the last flush.</summary>
        private sealed class Stream
        {
            public int ProcessId;
            public long Start;      // time of the last row before this window
            public long Last;
            public long AppStart;   // the same for the game's own frames
            public long AppLast;
            public int Rows;
            public int AppRows;
            public int GeneratedRows;
            public FrameType GeneratedType;
            public double CpuBusyMs;
            public double GpuBusyMs;
            public readonly Queue<long> Times = new Queue<long>(); // of the rows in LowWindow
            public readonly List<InputDelay.ShownFrame> Shown = new List<InputDelay.ShownFrame>();
            private readonly List<long> shownTimes = new List<long>(); // not yet given out as frame times

            public double Rate => RateOf(Rows, Start, Last);
            public double AppRate => RateOf(AppRows, AppStart, AppLast);

            private static double RateOf(int rows, long start, long last) =>
                rows > 0 && last > start ? rows * (double)Second / (last - start) : 0;

            public void Restart(long time)
            {
                Start = Last = time;
                AppStart = AppLast = 0;
                shownTimes.Clear();
                NextWindow();
            }

            public void AddShown(long present, long shown)
            {
                Shown.Add(new InputDelay.ShownFrame { Present = present, Shown = shown });
                shownTimes.Add(shown);
            }

            public void DropFrameTimes() => shownTimes.Clear();

            /// <summary>
            /// Times between the game's own frames since the last call, as they appeared on the
            /// display. With frame generation a frame lasts until the next one of the game.
            /// </summary>
            /// <param name="groupSize">Frames shown per frame of the game, 1 without frame generation.</param>
            public double[] TakeFrameTimes(int groupSize)
            {
                var times = shownTimes;
                if (times.Count * 2 < Rows) // PresentMon doesn't know when they appeared
                {
                    shownTimes.Clear();
                    times = new List<long>();
                    foreach (long time in Times) if (time >= Start) times.Add(time);
                }
                times.Sort();

                // Which ones are the game's own isn't always known. Groups that start with another
                // frame mix two of the game's, which makes them look more even than they are.
                double[] best = new double[0];
                double mostUneven = -1;
                int used = 0;
                for (int first = 0; first < groupSize && first + groupSize < times.Count; first++)
                {
                    var frameMs = new double[(times.Count - 1 - first) / groupSize];
                    double uneven = 0;
                    for (int i = 0; i < frameMs.Length; i++)
                    {
                        int at = first + i * groupSize;
                        frameMs[i] = (times[at + groupSize] - times[at]) * 1000.0 / Second;
                        if (i > 0) uneven += Math.Abs(frameMs[i] - frameMs[i - 1]);
                    }
                    if (uneven <= mostUneven + 0.001) continue;
                    mostUneven = uneven;
                    best = frameMs;
                    used = first + frameMs.Length * groupSize;
                }
                times.RemoveRange(0, used);
                return best;
            }

            public void NextWindow()
            {
                Start = Last;
                AppStart = AppLast;
                Rows = AppRows = GeneratedRows = 0;
                CpuBusyMs = GpuBusyMs = 0;
                Shown.Clear();
            }
        }

        private readonly object _gate = new object();
        private readonly Dictionary<string, Stream> _streams = new Dictionary<string, Stream>();
        private readonly FrameMarkerListener _markers;
        private long _lastUpdateTicksUtc;
        private double _rendered;
        private double _displayed;
        private double _cpuBusy;
        private double _gpuBusy;
        private double _inputDelay;
        private int _switchCount;

        private volatile int _renderedFps;
        private volatile int _displayedFps;
        private volatile int _lowFps;
        private volatile bool _frameGeneration;
        private volatile FrameGenerationKind _generationKind;
        private volatile int _generationFactor;
        private volatile UpscalerKind _upscaler;
        private volatile int _cpuBusyPct;
        private volatile int _gpuBusyPct;
        private volatile int _inputDelayMs;
        private volatile int _measuredDelayMs;
        private volatile int _busiestThreadPct = -1;
        private volatile int _allThreadsPct = -1;
        private volatile int _updateCount;
        private volatile double[] _frameTimes = new double[0];
        private readonly Queue<double[]> _recentFrameTimes = new Queue<double[]>(); // for the log

        public PresentMonMetrics(FrameMarkerListener markers)
        {
            _markers = markers;
        }

        /// <summary>Frames per second the game renders itself.</summary>
        public int RenderedFps => _renderedFps;
        /// <summary>Frames per second shown, generated ones included.</summary>
        public int DisplayedFps => _displayedFps;
        /// <summary>1% low of the shown frames over the last 30 seconds, 0 if not known yet.</summary>
        public int LowFps => _lowFps;
        /// <summary>True while frames are being generated between the game's own.</summary>
        public bool IsFrameGeneration => _frameGeneration;
        /// <summary>What generates the frames, only meaningful while IsFrameGeneration.</summary>
        public FrameGenerationKind GenerationKind => _generationKind;
        /// <summary>Shown frames per frame of the game, 2 or more while IsFrameGeneration.</summary>
        public int GenerationFactor => _generationFactor;
        /// <summary>What enlarges the game's picture, as far as it can be seen.</summary>
        public UpscalerKind Upscaler => _upscaler;
        /// <summary>% of the time from one frame handed over to the next, waiting for the GPU included.</summary>
        public int CpuBusyPct => _cpuBusyPct;
        /// <summary>% of the time the GPU spent on render work.</summary>
        public int GpuBusyPct => _gpuBusyPct;
        /// <summary>% of the time the game's busiest thread ran, -1 if unknown.</summary>
        public int BusiestThreadPct => _busiestThreadPct;
        /// <summary>The same for all its threads together, can be more than 100.</summary>
        public int AllThreadsPct => _allThreadsPct;
        /// <summary>
        /// Time from input reaching the PC until it can be seen, 0 if unknown. Also 0 with frame
        /// generation other than DLSS: those frames don't say which of the game's frames they
        /// belong to, or are added outside the game.
        /// </summary>
        public int InputDelayMs => _inputDelayMs;
        /// <summary>The same, but with all generated frames. For the log.</summary>
        public int MeasuredDelayMs => _measuredDelayMs;
        /// <summary>Goes up with every new set of values, about once a second.</summary>
        public int UpdateCount => _updateCount;
        /// <summary>Times between the game's own frames on the display since the update before, in milliseconds.</summary>
        public double[] FrameTimes => _frameTimes;
        /// <summary>How evenly the game's own frames were shown over the last updates, null if unknown.</summary>
        public FramePacing RecentPacing
        {
            get
            {
                var times = new List<double>();
                lock (_gate) foreach (var update in _recentFrameTimes) times.AddRange(update);
                return FramePacing.From(times);
            }
        }
        /// <summary>RenderedFps and DisplayedFps, not rounded.</summary>
        public void GetRates(out double rendered, out double displayed)
        {
            lock (_gate)
            {
                rendered = _frameGeneration ? _rendered : _displayed;
                displayed = _displayed;
            }
        }

        /// <summary>True when a frame line has been parsed in the last <paramref name="staleMs"/>.</summary>
        public bool IsLive(int staleMs = 2000)
        {
            long last = System.Threading.Interlocked.Read(ref _lastUpdateTicksUtc);
            return last != 0 && (DateTime.UtcNow.Ticks - last) < staleMs * TimeSpan.TicksPerMillisecond;
        }

        /// <summary>Called by PresentMonRunner for each CSV frame line. Time is in QPC ticks.</summary>
        /// <param name="untilShownMs">From then until the frame was on the display, below 0 if it never was.</param>
        public void Push(int processId, string swapChain, FrameType frameType, long time, double cpuBusyMs, double gpuBusyMs, double untilShownMs)
        {
            lock (_gate)
            {
                System.Threading.Interlocked.Exchange(ref _lastUpdateTicksUtc, DateTime.UtcNow.Ticks);

                string key = processId + ":" + swapChain;
                if (!_streams.TryGetValue(key, out var stream))
                {
                    stream = new Stream { ProcessId = processId };
                    stream.Restart(time);
                    _streams[key] = stream;
                }
                else if (time - stream.Last > Second)
                {
                    // Paused, loading or in the background: the gap is no frame time.
                    stream.Restart(time);
                }
                else
                {
                    stream.Last = Math.Max(stream.Last, time);
                    stream.Rows++;
                    stream.CpuBusyMs += cpuBusyMs;
                    stream.GpuBusyMs += gpuBusyMs;
                    if (untilShownMs >= 0)
                        stream.AddShown(time, time + (long)(untilShownMs * Second / 1000));
                }

                stream.Times.Enqueue(time);
                while (time - stream.Times.Peek() > LowWindow) stream.Times.Dequeue();

                if (frameType == FrameType.Application)
                {
                    if (stream.AppStart == 0) stream.AppStart = time;
                    else stream.AppRows++;
                    stream.AppLast = time;
                }
                else if (frameType != FrameType.Repeated)
                {
                    stream.GeneratedRows++;
                    stream.GeneratedType = frameType;
                }
            }
        }

        /// <summary>
        /// Works out the rates from the rows since the last call. Called at ~1 Hz.
        /// </summary>
        public void FlushPerSecond(int losslessScalingPid, int busiestThreadPct, int allThreadsPct, UpscalingSigns signs)
        {
            lock (_gate)
            {
                _upscaler = signs.Upscaler;
                _busiestThreadPct = busiestThreadPct;
                _allThreadsPct = allThreadsPct;
                Stream game = null, scaler = null;
                foreach (var s in _streams.Values)
                {
                    if (s.Rows == 0) continue;
                    if (s.ProcessId == losslessScalingPid)
                    {
                        if (scaler == null || s.Rows > scaler.Rows) scaler = s;
                    }
                    else if (game == null || s.Rows > game.Rows) game = s;
                }

                if (game == null || game.Last - game.Start < MinWindow)
                {
                    if (!IsLive(HoldMs)) Clear();
                    return;
                }

                long markerTime = _markers?.LastTime ?? 0;
                bool hasMarkers = markerTime > 0 && game.Last - markerTime < 3 * Second;
                // The markers of this span may still be on their way: take the rows next time.
                if (hasMarkers && markerTime < game.Last - Second / 5) return;

                double displayed = game.Rate;
                double rendered = displayed;
                string source = "none";
                Stream shown = game;
                bool labelled = false;
                if (game.GeneratedRows > 0 && game.AppRate > 0)
                {
                    rendered = Math.Min(displayed, game.AppRate);
                    source = "labels";
                    labelled = true;
                }
                else if (hasMarkers)
                {
                    double rate = _markers.GetRate(game.Start, game.Last);
                    if (rate > 0 && rate < displayed)
                    {
                        rendered = rate;
                        source = "markers";
                    }
                }
                if (scaler != null && scaler.Rate >= rendered * MinGeneratedRatio)
                {
                    displayed = scaler.Rate;
                    shown = scaler;
                    source = "Lossless Scaling";
                    labelled = false;
                }

                bool generating = displayed >= rendered * MinGeneratedRatio;
                _switchCount = generating == _frameGeneration ? 0 : _switchCount + 1;
                bool switched = generating != _frameGeneration && (_switchCount >= WindowsToSwitch || labelled || _displayed <= 0);
                if (switched)
                {
                    _frameGeneration = generating;
                    _generationKind = FrameGenerationKind.Unknown;
                    _switchCount = 0;
                    // The frames until now belong to another frame rate.
                    foreach (var s in _streams.Values) s.Times.Clear();
                    _recentFrameTimes.Clear();
                    Logger.Info($"PresentMonMetrics: frame generation {(generating ? "on" : "off")} " +
                                $"(rendered {rendered:F1}, shown {displayed:F1} per second, from {source})");
                }

                _rendered = Smooth(_rendered, rendered);
                _displayed = Smooth(_displayed, displayed);
                _displayedFps = (int)Math.Round(_displayed);
                _renderedFps = (int)Math.Round(_frameGeneration ? _rendered : _displayed);

                int groupSize = _frameGeneration ? Math.Max(2, (int)Math.Round(_displayed / _rendered)) : 1;
                _generationFactor = groupSize;
                if (_frameGeneration && generating)
                {
                    var kind = FindKind(shown == scaler, labelled ? game.GeneratedType : FrameType.Application, signs);
                    // Unknown for a moment, for example while the game changes its settings: keep the name.
                    if (kind != _generationKind && kind != FrameGenerationKind.Unknown)
                    {
                        _generationKind = kind;
                        Logger.Info($"PresentMonMetrics: frames generated by {kind}, {groupSize}x");
                    }
                }
                _lowFps = OnePercentLow.FromTimes(shown.Times.ToArray(), groupSize, Second);
                _frameTimes = shown.TakeFrameTimes(groupSize);
                _recentFrameTimes.Enqueue(_frameTimes);
                while (_recentFrameTimes.Count > RecentUpdates) _recentFrameTimes.Dequeue();

                double spanMs = (game.Last - game.Start) * 1000.0 / Second;
                _cpuBusy = Smooth(_cpuBusy, Math.Min(100.0, game.CpuBusyMs / spanMs * 100.0));
                _gpuBusy = Smooth(_gpuBusy, Math.Min(100.0, game.GpuBusyMs / spanMs * 100.0));
                _cpuBusyPct = (int)Math.Round(_cpuBusy);
                _gpuBusyPct = (int)Math.Round(_gpuBusy);

                bool isEachAnnounced = false;
                double delay = _markers?.GetInputDelay(game.Shown, out isEachAnnounced) ?? 0;
                _inputDelay = delay > 0 ? Smooth(_inputDelay, delay) : 0;
                _measuredDelayMs = (int)Math.Round(_inputDelay);
                bool isDelayCertain = !generating && !_frameGeneration || isEachAnnounced && !labelled && shown == game;
                _inputDelayMs = isDelayCertain ? _measuredDelayMs : 0;
                _updateCount++;

                long newest = game.Last;
                var old = new List<string>();
                foreach (var pair in _streams)
                {
                    if (newest - pair.Value.Last > 10 * Second) old.Add(pair.Key);
                    else
                    {
                        pair.Value.NextWindow();
                        if (pair.Value != shown) pair.Value.DropFrameTimes();
                    }
                }
                foreach (var key in old) _streams.Remove(key);
            }
        }

        /// <param name="label">PresentMon's name for the generated frames, Application if it has none.</param>
        private static FrameGenerationKind FindKind(bool isLosslessScaling, FrameType label, UpscalingSigns signs)
        {
            if (isLosslessScaling) return FrameGenerationKind.LosslessScaling;
            switch (label)
            {
                case FrameType.Intel_XEFG: return FrameGenerationKind.XeSS;
                case FrameType.AMD_AFMF: return FrameGenerationKind.AFMF;
                case FrameType.AMD_FSR_FG: return FrameGenerationKind.FSR;
            }
            return signs.FindFrameGeneration();
        }

        private static double Smooth(double previous, double value) =>
            Math.Abs(value - previous) > previous * SmoothingLimit ? value : SmoothingAlpha * value + (1 - SmoothingAlpha) * previous;

        /// <summary>Called when the runner stops so consumers see "no data" immediately.</summary>
        public void Reset()
        {
            lock (_gate)
            {
                _streams.Clear();
                System.Threading.Interlocked.Exchange(ref _lastUpdateTicksUtc, 0);
                Clear();
            }
        }

        private void Clear()
        {
            _rendered = _displayed = 0;
            _switchCount = 0;
            _renderedFps = _displayedFps = _lowFps = 0;
            _frameGeneration = false;
            _generationKind = FrameGenerationKind.Unknown;
            _generationFactor = 1;
            _upscaler = UpscalerKind.Unknown;
            _cpuBusy = _gpuBusy = 0;
            _cpuBusyPct = _gpuBusyPct = 0;
            _inputDelay = 0;
            _inputDelayMs = _measuredDelayMs = 0;
            _busiestThreadPct = _allThreadsPct = -1;
            _frameTimes = new double[0];
            _recentFrameTimes.Clear();
        }
    }

    internal enum FrameType : byte
    {
        Unknown = 0,        // a generated frame of a kind this PresentMon has no name for (FSR)
        Application = 1,
        Repeated = 2,
        Intel_XEFG = 50,
        AMD_AFMF = 100,
        AMD_FSR_FG = 101,
    }
}
