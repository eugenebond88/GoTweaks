using NLog;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace XboxGamingBarHelper.Performance
{
    /// <summary>
    /// Processor and memory readings that Windows itself has, so that no extra driver is needed.
    /// A value is -1 if Windows doesn't know it.
    /// </summary>
    internal sealed class WindowsReadings
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        public float CpuUsage { get; private set; } = -1;        // %
        /// <summary>The average of all cores, the same number as in Task Manager.</summary>
        public float CpuClock { get; private set; } = -1;        // MHz
        /// <summary>Without the built-in graphics if Windows knows them apart, else the whole chip.</summary>
        public float CpuPower { get; private set; } = -1;        // W
        /// <summary>The whole chip, which is what the power limit counts.</summary>
        public float PackagePower { get; private set; } = -1;    // W
        public float MemoryUsage { get; private set; } = -1;     // %
        public float MemoryUsed { get; private set; } = -1;      // GB
        public float MemoryAvailable { get; private set; } = -1; // GB

        private readonly object sync = new object();
        private IntPtr query, usage, clock, power;
        private DateTime openedAt;
        private int retriesLeft = 5;

        /// <summary>The counters need two readings to count, so the first one is taken here.</summary>
        public void Open()
        {
            lock (sync) OpenQuery();
        }

        public void Update()
        {
            lock (sync) ReadAll();
        }

        public void Close()
        {
            lock (sync) CloseQuery();
        }

        private void OpenQuery()
        {
            CloseQuery();
            openedAt = DateTime.UtcNow;
            uint error = PdhOpenQueryW(null, IntPtr.Zero, out query);
            if (error != 0)
            {
                Logger.Warn($"Windows performance counters can't be opened (0x{error:X8})");
                query = IntPtr.Zero;
                return;
            }
            usage = Add("\\Processor Information(_Total)\\% Processor Time");
            clock = Add("\\Processor Information(_Total)\\Actual Frequency");
            power = Add("\\Energy Meter(*)\\Power");
            PdhCollectQueryData(query);
        }

        private void ReadAll()
        {
            ReadMemory();

            // Shortly after Windows started the power readings may not be there yet.
            if (query == IntPtr.Zero || (PackagePower < 0 && retriesLeft > 0 && DateTime.UtcNow - openedAt > TimeSpan.FromMinutes(1)))
            {
                if (retriesLeft == 0) return;
                retriesLeft--;
                OpenQuery();
                return;
            }

            bool hasData = PdhCollectQueryData(query) == 0;
            CpuUsage = hasData ? Pick(Read(usage), 1, "_Total") : -1;
            CpuClock = hasData ? Pick(Read(clock), 1, "_Total") : -1;
            var watts = hasData ? Read(power) : null;
            PackagePower = Pick(watts, 0.001, "RAPL_Package0_PKG", "Apu Power", "Socket Power");
            CpuPower = Pick(watts, 0.001, "CPU Power");
            if (CpuPower < 0) CpuPower = PackagePower;
        }

        private void CloseQuery()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = usage = clock = power = IntPtr.Zero;
        }

        /// <summary>What can be read on this device, for the log.</summary>
        public override string ToString()
        {
            return $"usage {CpuUsage:F0} %, clock {CpuClock:F0} MHz, CPU {CpuPower:F1} W, package {PackagePower:F1} W, memory {MemoryUsed:F1} + {MemoryAvailable:F1} GB";
        }

        private IntPtr Add(string path)
        {
            uint error = PdhAddEnglishCounterW(query, path, IntPtr.Zero, out IntPtr counter);
            if (error == 0) return counter;
            Logger.Warn($"Windows has no counter {path} (0x{error:X8})");
            return IntPtr.Zero;
        }

        private static float Pick(Dictionary<string, double> values, double factor, params string[] names)
        {
            if (values == null) return -1;
            foreach (string name in names)
            {
                if (values.TryGetValue(name, out double value) && value >= 0) return (float)(value * factor);
            }
            return -1;
        }

        private static Dictionary<string, double> Read(IntPtr counter)
        {
            if (counter == IntPtr.Zero) return null;
            uint size = 0;
            if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out uint count, IntPtr.Zero) != PDH_MORE_DATA) return null;
            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out count, buffer) != 0) return null;
                var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                int itemSize = Marshal.SizeOf(typeof(CounterItem));
                for (int i = 0; i < count; i++)
                {
                    var item = (CounterItem)Marshal.PtrToStructure(buffer + i * itemSize, typeof(CounterItem));
                    if (item.Status != 0 && item.Status != PDH_CSTATUS_NEW_DATA) continue;
                    values[Marshal.PtrToStringUni(item.Name) ?? ""] = item.Value;
                }
                return values;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private void ReadMemory()
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (!GlobalMemoryStatusEx(ref status) || status.TotalPhysical == 0)
            {
                MemoryUsage = MemoryUsed = MemoryAvailable = -1;
                return;
            }
            const float GB = 1024f * 1024f * 1024f;
            MemoryAvailable = status.AvailablePhysical / GB;
            MemoryUsed = (status.TotalPhysical - status.AvailablePhysical) / GB;
            MemoryUsage = 100f - 100f * status.AvailablePhysical / status.TotalPhysical;
        }

        private const uint PDH_FMT_DOUBLE = 0x200;
        private const uint PDH_MORE_DATA = 0x800007D2;
        private const uint PDH_CSTATUS_NEW_DATA = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterItem
        {
            public IntPtr Name;
            public uint Status;
            public double Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length;
            public uint Load;
            public ulong TotalPhysical;
            public ulong AvailablePhysical;
            public ulong TotalPageFile;
            public ulong AvailablePageFile;
            public ulong TotalVirtual;
            public ulong AvailableVirtual;
            public ulong AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQueryW(string dataSource, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
}
