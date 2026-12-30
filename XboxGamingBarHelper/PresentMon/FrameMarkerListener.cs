using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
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

        private const string SessionName = "GoTweaks_FrameMarkers";
        private static readonly Guid PclStatsProvider = new Guid("0d216f06-82a6-4d49-bc4f-8f38ae56efab");

        // Markers a game sends once per frame, best one first: simulation start,
        // render submit start, present start.
        private static readonly uint[] FrameMarkers = { 0, 2, 4 };
        private const int MaxTimes = 4096;

        private readonly object _gate = new object();
        private readonly List<long>[] _times = { new List<long>(), new List<long>(), new List<long>() };
        private readonly ulong[] _lastFrameIds = new ulong[3];
        private readonly InputDelay _delay = new InputDelay();
        private readonly EventRecordCallback _callback; // kept so it isn't collected while Windows calls it

        private int _processId;
        private ulong _session;
        private ulong _trace;
        private Thread _thread;

        public FrameMarkerListener()
        {
            _callback = OnEvent;
            // A session outlives its process, so don't leave ours behind.
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Stop();
        }

        public void Start(int processId)
        {
            Stop();
            try
            {
                uint error = StartSession(out _session);
                if (error == ErrorAlreadyExists)
                {
                    // Left over from a helper that was ended without closing it.
                    StopSession();
                    error = StartSession(out _session);
                }
                if (error != 0)
                {
                    _session = 0;
                    Logger.Warn($"FrameMarkerListener: StartTrace failed ({error}); DLSS frame generation won't be recognised");
                    return;
                }

                _processId = processId;
                _trace = OpenSession();
                if (_trace == InvalidTrace)
                {
                    Logger.Warn($"FrameMarkerListener: OpenTrace failed ({Marshal.GetLastWin32Error()})");
                    Stop();
                    return;
                }

                error = EnableProvider(processId);
                if (error != 0)
                {
                    Logger.Warn($"FrameMarkerListener: EnableTraceEx2 failed ({error})");
                    Stop();
                    return;
                }

                ulong trace = _trace;
                _thread = new Thread(() => ProcessTrace(new[] { trace }, 1, IntPtr.Zero, IntPtr.Zero))
                {
                    IsBackground = true,
                    Name = "FrameMarkerListener",
                };
                _thread.Start();
            }
            catch (Exception ex)
            {
                Logger.Warn($"FrameMarkerListener: start failed: {ex.GetType().Name}: {ex.Message}");
                Stop();
            }
        }

        public void Stop()
        {
            try
            {
                if (_session != 0) StopSession(); // also ends ProcessTrace
                if (_trace != 0 && _trace != InvalidTrace) CloseTrace(_trace);
                if (_thread != null && _thread != Thread.CurrentThread) _thread.Join(2000);
            }
            catch (Exception ex)
            {
                Logger.Debug($"FrameMarkerListener: stop threw {ex.Message}");
            }
            _session = 0;
            _trace = 0;
            _thread = null;
            _processId = 0;
            lock (_gate)
            {
                foreach (var times in _times) times.Clear();
            }
            _delay.Clear();
        }

        /// <summary>Asks Windows for the markers it still holds; they arrive within milliseconds.</summary>
        public void Flush()
        {
            if (_session != 0) ControlSession(3);
        }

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
            try
            {
                if (Marshal.ReadInt32(record, 12) != _processId) return;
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
            catch { /* never throw into Windows' callback */ }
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

        #region Windows event tracing

        private const uint ErrorAlreadyExists = 183;
        private const ulong InvalidTrace = ulong.MaxValue;
        private const short EventSchemaTl = 11;
        private const int PropertiesSize = 120;
        private const int PropertiesTotal = PropertiesSize + 256;

        /// <summary>EVENT_TRACE_PROPERTIES followed by room for the session name.</summary>
        private static IntPtr NewProperties()
        {
            IntPtr p = Marshal.AllocHGlobal(PropertiesTotal);
            for (int i = 0; i < PropertiesTotal; i += 8) Marshal.WriteInt64(p, i, 0);
            Marshal.WriteInt32(p, 0, PropertiesTotal);
            Marshal.WriteInt32(p, 40, 1);          // clock: QPC
            Marshal.WriteInt32(p, 44, 0x20000);    // WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 48, 16);         // buffer size, KB
            Marshal.WriteInt32(p, 64, 0x100);      // real time
            Marshal.WriteInt32(p, 68, 1);          // deliver every second
            Marshal.WriteInt32(p, 116, PropertiesSize);
            return p;
        }

        private static uint StartSession(out ulong session)
        {
            IntPtr p = NewProperties();
            try { return StartTrace(out session, SessionName, p); }
            finally { Marshal.FreeHGlobal(p); }
        }

        private static void StopSession() => ControlSession(1);

        private static void ControlSession(uint control)
        {
            IntPtr p = NewProperties();
            try { ControlTrace(0, SessionName, p, control); }
            finally { Marshal.FreeHGlobal(p); }
        }

        private ulong OpenSession()
        {
            const int logfileSize = 448;           // EVENT_TRACE_LOGFILEW
            IntPtr log = Marshal.AllocHGlobal(logfileSize);
            IntPtr name = Marshal.StringToHGlobalUni(SessionName);
            try
            {
                for (int i = 0; i < logfileSize; i += 8) Marshal.WriteInt64(log, i, 0);
                Marshal.WriteIntPtr(log, 8, name);
                Marshal.WriteInt32(log, 28, 0x10001100); // event records, raw timestamps, real time
                Marshal.WriteIntPtr(log, 424, Marshal.GetFunctionPointerForDelegate(_callback));
                return OpenTrace(log);
            }
            finally
            {
                Marshal.FreeHGlobal(name);
                Marshal.FreeHGlobal(log);
            }
        }

        private uint EnableProvider(int processId)
        {
            IntPtr pid = Marshal.AllocHGlobal(4);
            IntPtr filter = Marshal.AllocHGlobal(16);
            IntPtr parameters = Marshal.AllocHGlobal(48);
            try
            {
                Marshal.WriteInt32(pid, processId);
                Marshal.WriteInt64(filter, 0, pid.ToInt64());
                Marshal.WriteInt32(filter, 8, 4);
                Marshal.WriteInt32(filter, 12, unchecked((int)0x80000004)); // only this process
                for (int i = 0; i < 48; i += 8) Marshal.WriteInt64(parameters, i, 0);
                Marshal.WriteInt32(parameters, 0, 2);
                Marshal.WriteIntPtr(parameters, 32, filter);
                Marshal.WriteInt32(parameters, 40, 1);
                Guid provider = PclStatsProvider;
                return EnableTraceEx2(_session, ref provider, 1, 5, 0, 0, 0, parameters);
            }
            finally
            {
                Marshal.FreeHGlobal(parameters);
                Marshal.FreeHGlobal(filter);
                Marshal.FreeHGlobal(pid);
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void EventRecordCallback(IntPtr record);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")]
        private static extern uint StartTrace(out ulong session, string name, IntPtr properties);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")]
        private static extern uint ControlTrace(ulong session, string name, IntPtr properties, uint control);

        [DllImport("advapi32.dll")]
        private static extern uint EnableTraceEx2(ulong session, ref Guid provider, uint control, byte level,
            ulong matchAny, ulong matchAll, uint timeout, IntPtr parameters);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenTraceW", SetLastError = true)]
        private static extern ulong OpenTrace(IntPtr logfile);

        [DllImport("advapi32.dll")]
        private static extern uint ProcessTrace([In] ulong[] traces, uint count, IntPtr start, IntPtr end);

        [DllImport("advapi32.dll")]
        private static extern uint CloseTrace(ulong trace);

        #endregion
    }
}
