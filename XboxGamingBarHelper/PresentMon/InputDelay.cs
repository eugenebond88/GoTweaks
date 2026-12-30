using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>
    /// How long it takes from input reaching the PC until the picture that shows it, in
    /// games that send NVIDIA's PC Latency markers (see <see cref="FrameMarkerListener"/>):
    ///
    ///   wait     The game's marker library posts a message to the game a few times a second
    ///            and reports when (InputSent). The game reports which frame took it (Ping).
    ///            The time until that frame started, averaged.
    ///   frame    From the start of a frame until it is shown, averaged. Each present belongs
    ///            to the frame whose present marker came last before it. With DLSS frame
    ///            generation the generated ones count too, each with the frame it leads to.
    ///
    /// This is NVIDIA's definition of PC latency. The controller's and the display's own delay
    /// aren't in it. Without markers it can't be told: many games simulate and render on
    /// different threads, so that a frame started long before anything of it can be seen from
    /// outside.
    ///
    /// Times are QPC ticks.
    /// </summary>
    internal sealed class InputDelay
    {
        private const uint SimulationStart = 0;
        private const uint PresentStart = 4;
        private const uint Ping = 8;
        /// <summary>From the thread that shows the frames when frames are generated.</summary>
        private const uint OutOfBandPresentStart = 11;

        private const int MaxFrames = 8192;     // PresentMon's rows can be several seconds late
        private const int MinWaits = 4;         // about a second; a single one says little
        private static readonly long Second = Stopwatch.Frequency;
        private static readonly long WaitWindow = Second * 5;
        private static readonly long MaxWait = Second / 2;   // longer: the game was loading
        private static readonly long MaxOutOfBandGap = Second / 20;

        /// <summary>A frame that reached the display.</summary>
        internal struct ShownFrame
        {
            public long Present;
            public long Shown;
        }

        private struct PresentMark
        {
            public long Time;
            public ulong Frame;
        }

        private readonly object _gate = new object();
        private readonly Dictionary<ulong, long> _starts = new Dictionary<ulong, long>();
        private readonly Queue<ulong> _startOrder = new Queue<ulong>();
        private readonly List<PresentMark> _presents = new List<PresentMark>();
        private readonly List<PresentMark> _outOfBandPresents = new List<PresentMark>();
        private readonly Queue<KeyValuePair<long, long>> _waits = new Queue<KeyValuePair<long, long>>(); // when sent, how long
        private long _inputSent;        // not taken by a frame yet
        private long _pingSent;         // taken by _pingFrame, which hasn't started yet
        private ulong _pingFrame;
        private long _newest;

        public void Clear()
        {
            lock (_gate)
            {
                _starts.Clear();
                _startOrder.Clear();
                _presents.Clear();
                _outOfBandPresents.Clear();
                _waits.Clear();
                _inputSent = _pingSent = _newest = 0;
            }
        }

        public void OnInputSent(long time)
        {
            lock (_gate) _inputSent = time;
        }

        public void OnMarker(uint marker, ulong frame, long time)
        {
            lock (_gate)
            {
                _newest = Math.Max(_newest, time);
                switch (marker)
                {
                    case SimulationStart:
                        if (!_starts.ContainsKey(frame)) _startOrder.Enqueue(frame);
                        _starts[frame] = time;
                        if (_startOrder.Count > MaxFrames) _starts.Remove(_startOrder.Dequeue());
                        if (_pingSent != 0 && _pingFrame == frame) AddWait(_pingSent, time);
                        break;

                    case PresentStart:
                        Add(_presents, frame, time);
                        break;

                    case OutOfBandPresentStart:
                        Add(_outOfBandPresents, frame, time);
                        break;

                    case Ping:
                        // Some games report a message twice, for the frame that took it and for the next.
                        if (_inputSent == 0 || _inputSent > time) break;
                        if (_starts.TryGetValue(frame, out long start)) AddWait(_inputSent, start);
                        else
                        {
                            _pingSent = _inputSent;
                            _pingFrame = frame;
                        }
                        _inputSent = 0;
                        break;
                }
            }
        }

        private static void Add(List<PresentMark> marks, ulong frame, long time)
        {
            if (marks.Count > 0 && time < marks[marks.Count - 1].Time) return;
            if (marks.Count >= MaxFrames) marks.RemoveRange(0, MaxFrames / 2);
            marks.Add(new PresentMark { Time = time, Frame = frame });
        }

        private void AddWait(long sent, long start)
        {
            _pingSent = 0;
            // A little below zero is right: it arrived after the frame's start and was still taken by it.
            if (Math.Abs(start - sent) > MaxWait) return;
            // Old ones stay until new ones come: there are none while the game is in the background.
            while (_waits.Count > 0 && sent - _waits.Peek().Key > WaitWindow) _waits.Dequeue();
            _waits.Enqueue(new KeyValuePair<long, long>(sent, start - sent));
        }

        /// <summary>Average delay of these frames in ms, 0 if it isn't known.</summary>
        /// <param name="isEachAnnounced">
        /// True if the thread that shows the frames named the game's frame for every single one, as
        /// DLSS frame generation does. Only then is it certain where generated frames belong.
        /// </param>
        public double Get(List<ShownFrame> frames, out bool isEachAnnounced)
        {
            isEachAnnounced = false;
            lock (_gate)
            {
                if (_waits.Count < MinWaits) return 0;

                double sum = 0;
                int count = 0, announced = 0;
                long lastMark = 0;
                foreach (var frame in frames)
                {
                    if (frame.Present > _newest) continue; // its marker may still be on the way
                    if (!TryFindFrame(frame.Present, out ulong id, out long mark) || !_starts.TryGetValue(id, out long start)) continue;
                    sum += frame.Shown - start;
                    count++;
                    if (mark != 0 && mark != lastMark) announced++;
                    lastMark = mark;
                }
                if (count == 0) return 0;
                isEachAnnounced = announced == count;

                double waits = 0;
                foreach (var wait in _waits) waits += wait.Value;
                return Math.Max(0, (sum / count + waits / _waits.Count) * 1000.0 / Second);
            }
        }

        /// <summary>The frame a present shows.</summary>
        /// <param name="mark">Time of the marker from the thread that shows the frames, 0 without one.</param>
        private bool TryFindFrame(long present, out ulong frame, out long mark)
        {
            int i = LastAtOrBefore(_outOfBandPresents, present);
            mark = i >= 0 && present - _outOfBandPresents[i].Time <= MaxOutOfBandGap ? _outOfBandPresents[i].Time : 0;
            if (mark != 0)
            {
                frame = _outOfBandPresents[i].Frame;
                return true;
            }
            // Can be a while before: a frame rate limit waits between the two.
            i = LastAtOrBefore(_presents, present);
            frame = i >= 0 ? _presents[i].Frame : 0;
            return i >= 0 && present - _presents[i].Time <= Second;
        }

        private static int LastAtOrBefore(List<PresentMark> marks, long time)
        {
            int low = 0, high = marks.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (marks[middle].Time <= time) low = middle + 1;
                else high = middle;
            }
            return low - 1;
        }
    }
}
