using System;
using System.Runtime.InteropServices;
using System.Threading;
using NLog;

namespace XboxGamingBarHelper.Systems
{
    /// <summary>
    /// Volume and mute of the device Windows plays sound on. Follows changes made elsewhere
    /// (volume buttons, Windows' own slider) and switches along with the device.
    ///
    /// All calls to Windows are made on one thread of its own: these interfaces must not be used
    /// from a thread with a message loop, nor from inside their own notifications.
    /// </summary>
    internal sealed class VolumeControl
    {
        /// <summary>Volume while there is no device to play sound on.</summary>
        public const int NoDevice = -1;

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        // Marks our own changes in the notifications.
        private static readonly Guid Ours = new Guid("6B1F2D5E-0C0B-4C53-9E0B-3C8A5D0F7A21");

        /// <summary>0-100 or NoDevice, not raised for changes made with SetVolume.</summary>
        public event Action<int> VolumeChanged;
        public event Action<bool> MutedChanged;

        private readonly object gate = new object();
        private readonly AutoResetEvent work = new AutoResetEvent(false);
        private int? wantedVolume;
        private bool? wantedMuted;
        private bool deviceChanged = true;
        private bool readAgain;

        // Only used on the thread. The two listeners must stay referenced while registered.
        private IMMDeviceEnumerator devices;
        private DeviceListener deviceListener;
        private VolumeListener volumeListener;
        private IAudioEndpointVolume endpoint;
        private int? volume;
        private bool? muted;

        public void Start()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "Volume" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            work.Set();
        }

        /// <summary>Also unmutes, like Windows' own slider, unless it is 0.</summary>
        public void SetVolume(int percent)
        {
            // Changes that come in faster than Windows applies them replace each other.
            lock (gate) wantedVolume = Math.Max(0, Math.Min(100, percent));
            work.Set();
        }

        public void SetMuted(bool value)
        {
            lock (gate) wantedMuted = value;
            work.Set();
        }

        private void Run()
        {
            while (true)
            {
                work.WaitOne();
                try
                {
                    Work();
                }
                catch (Exception ex)
                {
                    // Usually the device has just been unplugged: look for the new one next time.
                    Logger.Warn($"Volume: {ex.Message}");
                    Release();
                    lock (gate) deviceChanged = true;
                }
            }
        }

        private void Work()
        {
            int? newVolume;
            bool? newMuted;
            bool read;
            lock (gate)
            {
                newVolume = wantedVolume;
                newMuted = wantedMuted;
                read = readAgain || deviceChanged;
                if (deviceChanged) Release();
                wantedVolume = null;
                wantedMuted = null;
                readAgain = deviceChanged = false;
            }

            if (endpoint == null) Connect();
            if (endpoint == null)
            {
                Report(NoDevice, false);
                return;
            }

            var ours = Ours;
            if (newVolume != null)
            {
                Check(endpoint.SetMasterVolumeLevelScalar(newVolume.Value / 100f, ref ours));
                volume = newVolume;
                if (newVolume > 0 && muted == true) newMuted = false;
            }
            if (newMuted != null)
            {
                Check(endpoint.SetMute(newMuted.Value, ref ours));
                Report(volume, newMuted);
            }

            if (read)
            {
                Check(endpoint.GetMasterVolumeLevelScalar(out float level));
                Check(endpoint.GetMute(out bool isMuted));
                // A newer change of ours is waiting: the level just read is already outdated.
                lock (gate) if (wantedVolume != null) return;
                Report((int)Math.Round(level * 100), isMuted);
            }
        }

        private void Report(int? newVolume, bool? newMuted)
        {
            if (newVolume != volume)
            {
                volume = newVolume;
                VolumeChanged?.Invoke(newVolume ?? NoDevice);
            }
            if (newMuted != muted)
            {
                muted = newMuted;
                MutedChanged?.Invoke(newMuted == true);
            }
        }

        private void Connect()
        {
            if (devices == null)
            {
                devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                deviceListener = new DeviceListener(this);
                Check(devices.RegisterEndpointNotificationCallback(deviceListener));
            }

            int result = devices.GetDefaultAudioEndpoint(Render, Console, out IMMDevice device);
            if (result == NotFound) return;
            Check(result);

            var id = typeof(IAudioEndpointVolume).GUID;
            Check(device.Activate(ref id, InProcServer, IntPtr.Zero, out object activated));
            var volumeInterface = (IAudioEndpointVolume)activated;
            volumeListener = new VolumeListener(this);
            Check(volumeInterface.RegisterControlChangeNotify(volumeListener));
            endpoint = volumeInterface;
        }

        private void Release()
        {
            if (endpoint == null) return;
            try { endpoint.UnregisterControlChangeNotify(volumeListener); } catch { }
            endpoint = null;
            volumeListener = null;
        }

        private static void Check(int result)
        {
            if (result < 0) Marshal.ThrowExceptionForHR(result);
        }

        private const int Render = 0;        // EDataFlow.eRender
        private const int Console = 0;       // ERole.eConsole, what games and Windows' slider use
        private const int InProcServer = 1;  // CLSCTX_INPROC_SERVER
        private const int NotFound = unchecked((int)0x80070490);

        private sealed class VolumeListener : IAudioEndpointVolumeCallback
        {
            private readonly VolumeControl owner;
            public VolumeListener(VolumeControl owner) { this.owner = owner; }

            public int OnNotify(IntPtr data)
            {
                // The data starts with the mark given by whoever made the change.
                if (data != IntPtr.Zero && Marshal.PtrToStructure<Guid>(data) == Ours) return 0;
                lock (owner.gate) owner.readAgain = true;
                owner.work.Set();
                return 0;
            }
        }

        private sealed class DeviceListener : IMMNotificationClient
        {
            private readonly VolumeControl owner;
            public DeviceListener(VolumeControl owner) { this.owner = owner; }

            public int OnDefaultDeviceChanged(int flow, int role, string id)
            {
                if (flow != Render || role != Console) return 0;
                lock (owner.gate) owner.deviceChanged = true;
                owner.work.Set();
                return 0;
            }

            public int OnDeviceStateChanged(string id, int state) => 0;
            public int OnDeviceAdded(string id) => 0;
            public int OnDeviceRemoved(string id) => 0;
            public int OnPropertyValueChanged(string id, PropertyKey key) => 0;
        }

        // Windows' own interfaces. Up to the last one used, every function must be listed, in this order:
        // a missing one makes the calls after it end up in the wrong function.

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IntPtr collection);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid Format;
            public int Id;
        }

        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
        }

        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolumeCallback
        {
            [PreserveSig] int OnNotify(IntPtr data);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback client);
            [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback client);
            [PreserveSig] int GetChannelCount(out int count);
            [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float decibels);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(int channel, float decibels, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(int channel, out float decibels);
            [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }
    }
}
