using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NLog;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>
    /// Hears when a game starts each of its own frames, from NVIDIA's PC Latency
    /// markers. Every game with DLSS frame generation sends them to Windows event
    /// tracing (sl.pcl.dll, on any graphics card), once per rendered frame and never
    /// for a generated one. PresentMon can't tell the two apart for DLSS.
    ///
    /// They also tell the game's input delay, see <see cref="InputDelay"/>.
    ///
    /// Only listens to the one game it is given; nothing is loaded into the game.
    /// Times are raw QPC ticks, the same clock as PresentMon's --qpc_time.
    /// </summary>
    internal sealed class FrameMarkerListener
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private static readonly Guid PclStatsProvider = new Guid("0d216f06-82a6-4d49-bc4f-8f38ae56efab");

        // Markers a game sends once per frame, best one first: simulation start,
        // render submit start, present start.
        private static readonly uint[] FrameMarkers = { 0, 2, 4 };
        private const int MaxTimes = 4096;

        private readonly object _gate = new object();
        private readonly List<long>[] _times = { new List<long>(), new List<long>(), new List<long>() };
        private readonly ulong[] _lastFrameIds = new ulong[3];
        private readonly InputDelay _delay = new InputDelay();
        private readonly EventSession _events;
        private int _processId;

        public FrameMarkerListener()
        {
            _events = new EventSession("GoTweaks_FrameMarkers", PclStatsProvider, 0, 16, 0, OnEvent);
        }

        public void Start(int processId)
        {
            Stop();
            _processId = processId;
            if (!_events.Start(processId)) Logger.Warn("FrameMarkerListener: DLSS frame generation won't be recognised");
        }

        public void Stop()
        {
            _events.Stop();
            _processId = 0;
            lock (_gate)
            {
                foreach (var times in _times) times.Clear();
            }
            _delay.Clear();
        }

        /// <summary>Asks Windows for the markers it still holds; they arrive within milliseconds.</summary>
        public void Flush() => _events.Flush();

        /// <summary>Time of the newest marker, 0 when the game sends none.</summary>
        public long LastTime
        {
            get
            {
                lock (_gate)
                {
                    long last = 0;
                    foreach (var times in _times)
                        if (times.Count > 0) last = Math.Max(last, times[times.Count - 1]);
                    return last;
                }
            }
        }

        /// <summary>The game's own frames per second between two moments, 0 when unknown.</summary>
        public double GetRate(long from, long to)
        {
            lock (_gate)
            {
                foreach (var times in _times)
                {
                    int first = LastAtOrBefore(times, from);
                    int last = LastAtOrBefore(times, to);
                    if (first < 0) first = 0;
                    if (last > first && times[last] > times[first])
                        return (last - first) * (double)System.Diagnostics.Stopwatch.Frequency / (times[last] - times[first]);
                }
            }
            return 0;
        }

        /// <summary>Average input delay of these frames in ms, 0 when unknown.</summary>
        /// <param name="isEachAnnounced">True if it is certain which of the game's frames each generated one belongs to.</param>
        public double GetInputDelay(List<InputDelay.ShownFrame> frames, out bool isEachAnnounced) => _delay.Get(frames, out isEachAnnounced);

        private static int LastAtOrBefore(List<long> times, long time)
        {
            int i = times.BinarySearch(time);
            return i >= 0 ? i : ~i - 1;
        }

        private void OnEvent(IntPtr record)
        {
            string name = GetEventName(record);
            if (name == null) return;
            long time = Marshal.ReadInt64(record, 16);

            // "ReflexStats" is the same thing in older games.
            if (name.StartsWith("PCLStatsInput", StringComparison.Ordinal)
                || name.StartsWith("ReflexStatsInput", StringComparison.Ordinal))
            {
                _delay.OnInputSent(time);
                return;
            }
            if (!name.StartsWith("PCLStatsEvent", StringComparison.Ordinal)
                && !name.StartsWith("ReflexStatsEvent", StringComparison.Ordinal)) return;

            // Payload: Marker (UInt32), FrameID (UInt64); later versions append more.
            if ((ushort)Marshal.ReadInt16(record, 86) < 12) return;
            IntPtr data = Marshal.ReadIntPtr(record, 96);
            uint marker = (uint)Marshal.ReadInt32(data);
            ulong frameId = (ulong)Marshal.ReadInt64(data, 4);
            _delay.OnMarker(marker, frameId, time);

            int slot = Array.IndexOf(FrameMarkers, marker);
            if (slot < 0) return;

            lock (_gate)
            {
                var times = _times[slot];
                if (times.Count > 0 && (frameId == _lastFrameIds[slot] || time < times[times.Count - 1])) return;
                if (times.Count == 0)
                    Logger.Info($"FrameMarkerListener: game {_processId} announces its frames (marker {FrameMarkers[slot]})");
                if (times.Count >= MaxTimes) times.RemoveRange(0, MaxTimes / 2);
                times.Add(time);
                _lastFrameIds[slot] = frameId;
            }
        }

        /// <summary>
        /// The event's name is in its schema: size (UInt16), tag bytes up to one
        /// without the high bit, then the name.
        /// </summary>
        private static string GetEventName(IntPtr record)
        {
            int count = (ushort)Marshal.ReadInt16(record, 84);
            IntPtr items = Marshal.ReadIntPtr(record, 88);
            for (int i = 0; i < count; i++)
            {
                IntPtr item = items + i * 16;
                if (Marshal.ReadInt16(item, 2) != EventSchemaTl) continue;
                int size = (ushort)Marshal.ReadInt16(item, 6);
                IntPtr schema = Marshal.ReadIntPtr(item, 8);
                int pos = 2;
                while (pos < size && (Marshal.ReadByte(schema, pos) & 0x80) != 0) pos++;
                pos++;
                return pos < size ? Marshal.PtrToStringAnsi(schema + pos) : null;
            }
            return null;
        }

        private const short EventSchemaTl = 11;
    }
}
