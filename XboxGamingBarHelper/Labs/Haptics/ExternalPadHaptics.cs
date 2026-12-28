using HidSharp;
using Microsoft.Win32.SafeHandles;
using NLog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace XboxGamingBarHelper.Labs.Haptics
{
    /// <summary>
    /// Reactive haptics for connected DualShock 4 and DualSense controllers. Each clicks for its own
    /// buttons. The widget does Xbox controllers itself: while it is open, Windows keeps them from
    /// every other program.
    /// </summary>
    internal sealed class ExternalPadHaptics : IDisposable
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private const int PollMs = 5;
        private const int SearchMs = 3000;

        private readonly ClickRule rule;
        private readonly Func<bool> isNeeded;
        private readonly List<SonyHapticPad> sonyPads = new List<SonyHapticPad>();
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly Thread thread;
        private volatile bool isStopping;

        /// <param name="isNeeded">
        /// Whether anything can click right now. While not, the controllers are left alone. Call
        /// <see cref="Wake"/> when it changes.
        /// </param>
        public ExternalPadHaptics(ClickRule rule, Func<bool> isNeeded)
        {
            this.rule = rule;
            this.isNeeded = isNeeded;
            thread = new Thread(Run) { IsBackground = true, Name = "ExternalPadHaptics" };
            thread.Start();
        }

        public void Wake() => wake.Set();

        private void Run()
        {
            using (var timer = new PreciseTimer())
            {
                var handles = new WaitHandle[] { wake, timer };
                int lastSearch = Environment.TickCount - SearchMs;
                bool failed = false;
                while (!isStopping)
                {
                    try
                    {
                        if (!isNeeded())
                        {
                            ReleaseAll();
                            wake.WaitOne();
                            lastSearch = Environment.TickCount - SearchMs;
                            continue;
                        }

                        if (Environment.TickCount - lastSearch >= SearchMs)
                        {
                            lastSearch = Environment.TickCount;
                            SearchSony();
                        }

                        bool isBusy = false;
                        foreach (var pad in sonyPads) isBusy |= pad.Tick();

                        // They report by themselves, so there is nothing to do but look for new
                        // ones, or end a click.
                        timer.Set(isBusy ? PollMs : SearchMs);
                        WaitHandle.WaitAny(handles);
                        failed = false;
                    }
                    catch (Exception ex)
                    {
                        if (!failed) Logger.Warn($"Haptics: {ex}");
                        failed = true;
                        Thread.Sleep(SearchMs);
                    }
                }
            }

            ReleaseAll();
        }

        private void ReleaseAll()
        {
            foreach (var pad in sonyPads) pad.Dispose();
            sonyPads.Clear();
        }

        private void SearchSony()
        {
            foreach (var pad in sonyPads.Where(p => p.IsGone).ToList())
            {
                sonyPads.Remove(pad);
                pad.Dispose();
            }

            foreach (var device in DeviceList.Local.GetHidDevices(SonyReports.VendorId))
            {
                if (!SonyReports.IsDualSense(device.ProductID) && !SonyReports.IsDualShock4(device.ProductID)) continue;
                if (sonyPads.Any(p => p.Path == device.DevicePath) || OwnVirtualPads.Is(device.DevicePath)) continue;

                var pad = SonyHapticPad.TryOpen(device, rule);
                if (pad == null) continue;
                pad.ClickStarted += () => wake.Set();
                sonyPads.Add(pad);
                pad.Start();
                Logger.Info($"Haptics: found {pad.Name}");
            }
        }

        public void Dispose()
        {
            isStopping = true;
            wake.Set();
            thread.Join(1000);
        }

        /// <summary>
        /// Exact to about a millisecond. Thread.Sleep can take 16, longer than a click, unless the
        /// whole process gets a faster clock.
        /// </summary>
        private sealed class PreciseTimer : WaitHandle
        {
            private const uint HighResolution = 0x2;
            private const uint AllAccess = 0x1F0003;

            public PreciseTimer()
            {
                SafeWaitHandle = CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, AllAccess);
                if (SafeWaitHandle.IsInvalid) SafeWaitHandle = CreateWaitableTimerExW(IntPtr.Zero, null, 0, AllAccess);
            }

            public void Set(int milliseconds)
            {
                long due = -milliseconds * TimeSpan.TicksPerMillisecond; // negative: from now
                SetWaitableTimer(SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false);
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern SafeWaitHandle CreateWaitableTimerExW(IntPtr security, string name, uint flags, uint access);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);
        }
    }
}
