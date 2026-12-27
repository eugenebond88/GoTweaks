using HidSharp;
using NLog;
using System;
using System.Threading;

namespace XboxGamingBarHelper.Labs.Haptics
{
    /// <summary>
    /// A DualShock 4 or DualSense, over USB or Bluetooth. Windows doesn't treat them as Xbox
    /// controllers, so this reads and writes their own reports.
    /// </summary>
    internal sealed class SonyHapticPad : HapticPad
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private readonly HidStream stream;
        private readonly bool isDualSense;
        private readonly bool isUsb;
        private readonly int inputLength;
        private readonly int outputLength;
        private readonly bool isEdge;
        private bool? hasNewVibration;
        private int sequence;
        private volatile bool isGone;

        private SonyHapticPad(HidDevice device, HidStream stream, ClickRule rule)
            : base($"{(SonyReports.IsDualSense(device.ProductID) ? "DualSense" : "DualShock 4")} ({(device.GetMaxInputReportLength() == 64 ? "USB" : "Bluetooth")})", rule, 2)
        {
            this.stream = stream;
            Path = device.DevicePath;
            isDualSense = SonyReports.IsDualSense(device.ProductID);
            isEdge = device.ProductID == 0x0DF2;
            inputLength = device.GetMaxInputReportLength();
            outputLength = device.GetMaxOutputReportLength();
            isUsb = inputLength == 64;
            stream.ReadTimeout = 1000;
            stream.WriteTimeout = 200;
        }

        public string Path { get; }

        /// <summary>The controller was disconnected.</summary>
        public bool IsGone => isGone;

        /// <returns>Null if the controller can't be opened, for example because another program keeps it to itself.</returns>
        public static SonyHapticPad TryOpen(HidDevice device, ClickRule rule)
        {
            if (!device.TryOpen(out HidStream stream)) return null;
            try
            {
                return new SonyHapticPad(device, stream, rule);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public void Start() => new Thread(Read) { IsBackground = true, Name = "Haptics " + Name }.Start();

        private void Read()
        {
            var report = new byte[inputLength];
            while (!isGone)
            {
                try
                {
                    int length = stream.Read(report, 0, report.Length);
                    if (SonyReports.TryRead(report, length, isDualSense, isUsb, out uint buttons, out byte l2, out byte r2))
                    {
                        Update(SonyReports.ToXInput(buttons, Touchpad, Mute, FirstPaddle), l2, r2);
                    }
                }
                catch (TimeoutException)
                {
                    // Nothing sent for a while.
                }
                catch (Exception ex)
                {
                    if (!isGone) Logger.Info($"Haptics: {Name} is gone ({ex.Message})");
                    isGone = true;
                }
            }
        }

        protected override void SetMotors(byte strength)
        {
            if (isGone) return;
            try
            {
                if (hasNewVibration == null) hasNewVibration = isDualSense && ReadHasNewVibration();
                byte[] report = SonyReports.Rumble(strength, isDualSense, isUsb, hasNewVibration.Value, sequence++);
                if (report.Length < outputLength) Array.Resize(ref report, outputLength);
                stream.Write(report);
            }
            catch (Exception ex)
            {
                Logger.Debug($"Haptics: {Name}: {ex.Message}");
            }
        }

        // Only asked for at the first click: over Bluetooth it makes the controller send its full
        // reports, just like the click itself.
        private bool ReadHasNewVibration()
        {
            if (isEdge) return true;
            try
            {
                var report = new byte[64];
                report[0] = 0x20;
                stream.GetFeature(report);
                int firmware = report[44] | report[45] << 8;
                Logger.Info($"Haptics: {Name} has firmware {firmware:X4}");
                return firmware == 0 || firmware >= 0x0224;
            }
            catch (Exception ex)
            {
                Logger.Info($"Haptics: can't read the firmware of {Name}: {ex.Message}");
                return true;
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            isGone = true;
            stream.Dispose();
        }
    }
}
