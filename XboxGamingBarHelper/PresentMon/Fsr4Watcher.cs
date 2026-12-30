using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using NLog;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>
    /// Finds out whether a game upscales with FSR 4, and with which of its models, without
    /// touching the game. Two signs:
    ///   - AMD's library names what it creates in Direct3D 12, and Windows event tracing reports
    ///     those names. There is one "FFX_FSR4_PASS_n" for each step of the model.
    ///   - AMD's driver keeps a record about each game it runs in. "fsr4_upscale" there is 0 with
    ///     the time once an FSR 4 ended, and 1 while the driver's own FSR 4 runs (the FSR override).
    /// The names tell the start and the model. For the end, the record says when to ask Windows
    /// what still exists: having it report that objects are gone would mean an event for every
    /// single object the game creates.
    /// </summary>
    internal sealed class Fsr4Watcher
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private static readonly Guid Direct3D12Provider = new Guid("5d8087dd-3a9b-4f56-90df-49196cdc4f11");
        private const ulong Names = 1;
        private const string PassPrefix = "FFX_FSR4_PASS_";
        private const string AfterLastPass = "FFX_FSR4_RCAS_PASS";
        private const int LiteSteps = 10; // the full model has 27

        private const string RecordsKey = @"Software\AMD\HKIDs";
        private const string RecordField = "*fsr4_upscale?";

        // Asking what exists holds a big game up for some milliseconds, so rarely.
        private static readonly long AskAgainTicks = Stopwatch.Frequency * 60;
        private static readonly long AnswerTicks = Stopwatch.Frequency * 3;
        private static readonly long CloseTicks = Stopwatch.Frequency * 2;

        private readonly object _gate = new object();
        private readonly EventSession _events;
        private string _recordName;
        private string _record;
        private long _onSince; // of the driver's own FSR 4 without names, 0 when not
        private long _askedAt;
        private long _askAt; // 0 when not planned

        private volatile int _steps;
        private volatile bool _isComplete;

        public Fsr4Watcher()
        {
            // The answer to "what exists" comes in one go, so it needs room.
            _events = new EventSession("GoTweaks_Fsr4", Direct3D12Provider, Names, 64, 64, OnEvent);
        }

        public void Start(int processId, string exeName)
        {
            lock (_gate)
            {
                Forget();
                _onSince = 0;
                _askAt = 0;
                _recordName = processId.ToString("X") + "*" + exeName?.ToLowerInvariant();
                _record = ReadRecord();
                if (_events.Start(processId)) AskWhatExists();
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                _events.Stop();
                _recordName = null;
                Forget();
            }
        }

        /// <summary>FSR4, FSR4Lite or Unknown. Call about once a second.</summary>
        public UpscalerKind Sample()
        {
            lock (_gate)
            {
                if (_recordName == null) return UpscalerKind.Unknown;

                string before = _record;
                _record = ReadRecord();
                bool isKnown = _isComplete && _steps > 0;
                long now = Stopwatch.GetTimestamp();

                if (_record != before && _record != null && _record.StartsWith("0", StringComparison.Ordinal))
                {
                    // One FSR 4 ended. The game may have started the next one before that.
                    isKnown = false;
                    Forget();
                    _askAt = now + CloseTicks;
                }
                else if (isKnown && _record == null && now - _askedAt > AskAgainTicks)
                {
                    isKnown = false;
                    Forget();
                    _askAt = now;
                }
                if (_askAt != 0 && now >= _askAt) AskWhatExists();

                if (isKnown)
                {
                    _onSince = 0;
                    return _steps <= LiteSteps ? UpscalerKind.FSR4Lite : UpscalerKind.FSR4;
                }

                // The driver's FSR 4 without names after a while isn't in Direct3D 12, so the model stays unknown.
                if (_record == null || !_record.StartsWith("1", StringComparison.Ordinal))
                {
                    _onSince = 0;
                    return UpscalerKind.Unknown;
                }
                if (_onSince == 0) _onSince = now;
                return now - _onSince > AnswerTicks ? UpscalerKind.FSR4 : UpscalerKind.Unknown;
            }
        }

        private void AskWhatExists()
        {
            _askAt = 0;
            _askedAt = Stopwatch.GetTimestamp();
            _events.RequestState();
        }

        private void Forget()
        {
            _isComplete = false;
            _steps = 0;
        }

        /// <summary>The record's "fsr4_upscale": "1_time", "0_time" or empty. Null if there is no record.</summary>
        private string ReadRecord()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RecordsKey))
                {
                    if (!(key?.GetValue(_recordName) is string text)) return null;
                    int start = text.IndexOf(RecordField, StringComparison.Ordinal);
                    if (start < 0) return null;
                    start += RecordField.Length;
                    int end = text.IndexOf('*', start);
                    return end < 0 ? text.Substring(start) : text.Substring(start, end - start);
                }
            }
            catch (Exception ex)
            {
                Logger.Debug($"Fsr4Watcher: reading AMD's record failed: {ex.Message}");
                return null;
            }
        }

        private void OnEvent(IntPtr record)
        {
            string name = GetObjectName(record);
            if (name == null || !name.StartsWith("FFX_FSR4_", StringComparison.Ordinal)) return;

            if (name.StartsWith(PassPrefix, StringComparison.Ordinal))
            {
                if (int.TryParse(name.Substring(PassPrefix.Length), out int index)) _steps = Math.Max(_steps, index + 1);
            }
            else if (name == AfterLastPass) _isComplete = true;
        }

        /// <summary>
        /// The name in the events "Name" and "Name/DCStart" (an object that already existed):
        /// object (8 bytes), for the first the old name, then the name. Each name has its length first.
        /// </summary>
        private static string GetObjectName(IntPtr record)
        {
            int id = (ushort)Marshal.ReadInt16(record, 40);
            bool isWide = id == 55 || id == 56;
            bool hasOldName = id == 1 || id == 55;
            if (!isWide && !hasOldName && id != 2) return null;

            int size = (ushort)Marshal.ReadInt16(record, 86);
            IntPtr data = Marshal.ReadIntPtr(record, 96);
            int charSize = isWide ? 2 : 1;
            int pos = 8;
            for (int skip = hasOldName ? 1 : 0; ; skip--)
            {
                if (pos + 4 > size) return null;
                int length = Marshal.ReadInt32(data, pos);
                pos += 4;
                if (length < 0 || length > (size - pos) / charSize) return null;
                if (skip == 0)
                {
                    string name = isWide ? Marshal.PtrToStringUni(data + pos, length) : Marshal.PtrToStringAnsi(data + pos, length);
                    return name.TrimEnd('\0');
                }
                pos += length * charSize;
            }
        }
    }
}
