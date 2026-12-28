using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>
    /// How much of the time a game's threads run. PresentMon's CPU busy time can't
    /// tell that: it runs until the game hands over the frame, so it also counts the time a
    /// Direct3D 12 game waits for the graphics card.
    ///
    /// Asks Windows for the list of all threads instead of opening the game, which protected
    /// games refuse.
    /// </summary>
    internal sealed class GameThreadLoad
    {
        // Windows counts processor time in steps of 15.6 ms, too coarse for one second.
        private const double WindowSeconds = 3;

        private const int SystemProcessInformation = 5;
        private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

        // SYSTEM_PROCESS_INFORMATION and the SYSTEM_THREAD_INFORMATION after it, 64 bit
        private const int ThreadCountOffset = 4;
        private const int ProcessIdOffset = 0x50;
        private const int ThreadsOffset = 0x100;
        private const int ThreadSize = 0x50;
        private const int KernelTimeOffset = 0;
        private const int UserTimeOffset = 8;
        private const int ThreadIdOffset = 0x30;

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int size, out int needed);

        private struct Snapshot
        {
            public long Time;
            public Dictionary<long, long> Threads; // id, processor time in 100 ns
        }

        private readonly Queue<Snapshot> snapshots = new Queue<Snapshot>();
        private int processId;

        /// <summary>The game's threads at the last sample, null if unknown.</summary>
        public ICollection<long> ThreadIds { get; private set; }

        private int bufferSize = 1 << 20;

        /// <summary>Percent of the last seconds the busiest thread ran, or -1 if unknown. Call about once a second.</summary>
        /// <param name="allThreads">The same for all threads together, more than 100 if several run at a time.</param>
        public int Sample(int gameProcessId, out int allThreads)
        {
            allThreads = -1;
            if (gameProcessId != processId)
            {
                snapshots.Clear();
                processId = gameProcessId;
            }

            var threads = ReadThreads(gameProcessId);
            ThreadIds = threads?.Keys;
            if (threads == null)
            {
                snapshots.Clear();
                return -1;
            }

            var now = new Snapshot { Time = Stopwatch.GetTimestamp(), Threads = threads };
            snapshots.Enqueue(now);
            while (snapshots.Count > 2 && Seconds(snapshots.Peek(), now) > WindowSeconds + 0.5) snapshots.Dequeue();

            var first = snapshots.Peek();
            double seconds = Seconds(first, now);
            if (seconds < 0.5) return -1;

            long most = 0, all = 0;
            foreach (var thread in threads)
            {
                first.Threads.TryGetValue(thread.Key, out long before);
                most = Math.Max(most, thread.Value - before);
                all += thread.Value - before;
            }
            allThreads = (int)Math.Round(all / 1e7 / seconds * 100);
            return (int)Math.Round(Math.Min(100, most / 1e7 / seconds * 100));
        }

        private static double Seconds(Snapshot from, Snapshot to) => (to.Time - from.Time) / (double)Stopwatch.Frequency;

        private Dictionary<long, long> ReadThreads(int wantedProcessId)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
                try
                {
                    int status = NtQuerySystemInformation(SystemProcessInformation, buffer, bufferSize, out int needed);
                    if (status == StatusInfoLengthMismatch)
                    {
                        bufferSize = Math.Max(bufferSize, needed) + (256 << 10);
                        continue;
                    }
                    if (status != 0) return null;

                    IntPtr process = buffer;
                    while (true)
                    {
                        if (Marshal.ReadInt64(process, ProcessIdOffset) == wantedProcessId) return ReadThreads(process);
                        int next = Marshal.ReadInt32(process);
                        if (next == 0) return null;
                        process += next;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            return null;
        }

        private static Dictionary<long, long> ReadThreads(IntPtr process)
        {
            int count = Marshal.ReadInt32(process, ThreadCountOffset);
            var result = new Dictionary<long, long>(count);
            for (int i = 0; i < count; i++)
            {
                IntPtr thread = process + ThreadsOffset + i * ThreadSize;
                result[Marshal.ReadInt64(thread, ThreadIdOffset)] = Marshal.ReadInt64(thread, KernelTimeOffset) + Marshal.ReadInt64(thread, UserTimeOffset);
            }
            return result;
        }
    }
}
