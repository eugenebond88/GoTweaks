using System;
using System.Runtime.InteropServices;
using System.Threading;
using NLog;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>
    /// Listens to what Windows event tracing reports about one process. Nothing is loaded into
    /// that process. Times are raw QPC ticks.
    /// </summary>
    internal sealed class EventSession
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private readonly string _name;
        private readonly Guid _provider;
        private readonly ulong _keywords;
        private readonly int _bufferKb;
        private readonly int _maxBuffers;
        private readonly EventRecordCallback _callback; // kept so it isn't collected while Windows calls it

        private int _processId;
        private ulong _session;
        private ulong _trace;
        private Thread _thread;

        /// <param name="keywords">Which of the provider's events, 0 for all.</param>
        /// <param name="maxBuffers">How many buffers of <paramref name="bufferKb"/> a burst may fill, 0 for Windows' choice.</param>
        /// <param name="onEvent">Gets each EVENT_RECORD, on a thread of its own.</param>
        public EventSession(string name, Guid provider, ulong keywords, int bufferKb, int maxBuffers, Action<IntPtr> onEvent)
        {
            _name = name;
            _provider = provider;
            _keywords = keywords;
            _bufferKb = bufferKb;
            _maxBuffers = maxBuffers;
            _callback = record =>
            {
                try
                {
                    if (Marshal.ReadInt32(record, 12) == _processId) onEvent(record);
                }
                catch { /* never throw into Windows' callback */ }
            };
            // A session outlives its process, so don't leave ours behind.
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Stop();
        }

        /// <returns>False if it can't listen, the reason is in the log.</returns>
        public bool Start(int processId)
        {
            Stop();
            try
            {
                uint error = StartSession(out _session);
                if (error == ErrorAlreadyExists)
                {
                    // Left over from a helper that was ended without closing it.
                    ControlSession(ControlStop);
                    error = StartSession(out _session);
                }
                if (error != 0)
                {
                    _session = 0;
                    Logger.Warn($"{_name}: StartTrace failed ({error})");
                    return false;
                }

                _processId = processId;
                _trace = OpenSession();
                if (_trace == InvalidTrace)
                {
                    Logger.Warn($"{_name}: OpenTrace failed ({Marshal.GetLastWin32Error()})");
                    Stop();
                    return false;
                }

                error = EnableProvider(EnableEvents);
                if (error != 0)
                {
                    Logger.Warn($"{_name}: EnableTraceEx2 failed ({error})");
                    Stop();
                    return false;
                }

                ulong trace = _trace;
                _thread = new Thread(() => ProcessTrace(new[] { trace }, 1, IntPtr.Zero, IntPtr.Zero))
                {
                    IsBackground = true,
                    Name = _name,
                };
                _thread.Start();
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn($"{_name}: start failed: {ex.GetType().Name}: {ex.Message}");
                Stop();
                return false;
            }
        }

        public void Stop()
        {
            try
            {
                if (_session != 0) ControlSession(ControlStop); // also ends ProcessTrace
                if (_trace != 0 && _trace != InvalidTrace) CloseTrace(_trace);
                if (_thread != null && _thread != Thread.CurrentThread) _thread.Join(2000);
            }
            catch (Exception ex)
            {
                Logger.Debug($"{_name}: stop threw {ex.Message}");
            }
            _session = 0;
            _trace = 0;
            _thread = null;
            _processId = 0;
        }

        /// <summary>Asks Windows for the events it still holds; they arrive within milliseconds.</summary>
        public void Flush()
        {
            if (_session != 0) ControlSession(ControlFlush);
        }

        /// <summary>Asks the provider to report what already exists, where it can do that.</summary>
        public void RequestState()
        {
            if (_session == 0) return;
            uint error = EnableProvider(CaptureState);
            if (error != 0) Logger.Warn($"{_name}: asking for the state failed ({error})");
        }

        private const uint ErrorAlreadyExists = 183;
        private const ulong InvalidTrace = ulong.MaxValue;
        private const uint ControlStop = 1, ControlFlush = 3;
        private const uint EnableEvents = 1, CaptureState = 2;
        private const int PropertiesSize = 120;
        private const int PropertiesTotal = PropertiesSize + 256;

        /// <summary>EVENT_TRACE_PROPERTIES followed by room for the session name.</summary>
        private IntPtr NewProperties()
        {
            IntPtr p = Marshal.AllocHGlobal(PropertiesTotal);
            for (int i = 0; i < PropertiesTotal; i += 8) Marshal.WriteInt64(p, i, 0);
            Marshal.WriteInt32(p, 0, PropertiesTotal);
            Marshal.WriteInt32(p, 40, 1);          // clock: QPC
            Marshal.WriteInt32(p, 44, 0x20000);    // WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 48, _bufferKb);
            Marshal.WriteInt32(p, 56, _maxBuffers);
            Marshal.WriteInt32(p, 64, 0x100);      // real time
            Marshal.WriteInt32(p, 68, 1);          // deliver every second
            Marshal.WriteInt32(p, 116, PropertiesSize);
            return p;
        }

        private uint StartSession(out ulong session)
        {
            IntPtr p = NewProperties();
            try { return StartTrace(out session, _name, p); }
            finally { Marshal.FreeHGlobal(p); }
        }

        private void ControlSession(uint control)
        {
            IntPtr p = NewProperties();
            try { ControlTrace(0, _name, p, control); }
            finally { Marshal.FreeHGlobal(p); }
        }

        private ulong OpenSession()
        {
            const int logfileSize = 448;           // EVENT_TRACE_LOGFILEW
            IntPtr log = Marshal.AllocHGlobal(logfileSize);
            IntPtr name = Marshal.StringToHGlobalUni(_name);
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

        private uint EnableProvider(uint control)
        {
            IntPtr pid = Marshal.AllocHGlobal(4);
            IntPtr filter = Marshal.AllocHGlobal(16);
            IntPtr parameters = Marshal.AllocHGlobal(48);
            try
            {
                Marshal.WriteInt32(pid, _processId);
                Marshal.WriteInt64(filter, 0, pid.ToInt64());
                Marshal.WriteInt32(filter, 8, 4);
                Marshal.WriteInt32(filter, 12, unchecked((int)0x80000004)); // only this process
                for (int i = 0; i < 48; i += 8) Marshal.WriteInt64(parameters, i, 0);
                Marshal.WriteInt32(parameters, 0, 2);
                Marshal.WriteIntPtr(parameters, 32, filter);
                Marshal.WriteInt32(parameters, 40, 1);
                Guid provider = _provider;
                return EnableTraceEx2(_session, ref provider, control, 5, _keywords, 0, 0, parameters);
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
    }
}
