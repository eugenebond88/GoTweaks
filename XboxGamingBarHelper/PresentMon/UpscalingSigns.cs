using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NLog;
using XboxGamingBarHelper.Performance;

namespace XboxGamingBarHelper.PresentMon
{
    /// <summary>Where the frames between the game's own come from.</summary>
    internal enum FrameGenerationKind { Unknown, DLSS, FSR, XeSS, AFMF, LosslessScaling }

    /// <summary>What enlarges the game's picture. Older FSR and XeSS can't be told from no upscaling.</summary>
    internal enum UpscalerKind { Unknown, DLSS, DLSSRayReconstruction, FSR4, FSR4Lite }

    /// <summary>
    /// Finds out what a game uses to upscale and to generate frames, from signs that can be
    /// seen without changing the game:
    ///   - NVIDIA's driver tells for each program which parts of DLSS are being computed;
    ///   - for FSR 4 see <see cref="Fsr4Watcher"/>;
    ///   - the frame generation libraries give their threads names.
    /// The libraries a game has loaded say nothing: many load all of them at start.
    /// </summary>
    internal sealed class UpscalingSigns
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private static readonly long HoldTicks = Stopwatch.Frequency * 5 / 2;  // a missed second must not flip the display
        private static readonly long RetryTicks = Stopwatch.Frequency * 10;

        private GetDlssStateDelegate getDlssState;
        private long nextDriverTry;
        private int processId;
        private ICollection<long> threadIds;
        private long upscalingSeen, rayReconstructionSeen, fsr4Seen;
        private UpscalerKind fsr4Model;
        private bool isDlssGenerating;
        private readonly Fsr4Watcher fsr4 = new Fsr4Watcher();

        public UpscalerKind Upscaler { get; private set; }

        public void Start(int gameProcessId, string gameExeName) => fsr4.Start(gameProcessId, gameExeName);

        public void Stop() => fsr4.Stop();

        /// <summary>Looks at the game. Call about once a second.</summary>
        /// <param name="gameThreadIds">Its threads, null if unknown.</param>
        public void Sample(int gameProcessId, ICollection<long> gameThreadIds)
        {
            if (gameProcessId != processId)
            {
                processId = gameProcessId;
                upscalingSeen = rayReconstructionSeen = fsr4Seen = 0;
            }
            threadIds = gameThreadIds;

            long now = Stopwatch.GetTimestamp();
            isDlssGenerating = false;
            if (ReadDlssState(now, out ulong upscaling, out ulong rayReconstruction, out ulong frameGeneration))
            {
                if ((upscaling & IsEvaluated) != 0) upscalingSeen = now;
                if ((rayReconstruction & IsEvaluated) != 0) rayReconstructionSeen = now;
                isDlssGenerating = (frameGeneration & IsEvaluated) != 0;
            }

            var model = fsr4.Sample();
            if (model != UpscalerKind.Unknown)
            {
                fsr4Model = model;
                fsr4Seen = now;
            }

            // Ray reconstruction upscales too, in place of the normal upscaler.
            var upscaler = IsRecent(rayReconstructionSeen, now) ? UpscalerKind.DLSSRayReconstruction
                : IsRecent(upscalingSeen, now) ? UpscalerKind.DLSS
                : IsRecent(fsr4Seen, now) ? fsr4Model
                : UpscalerKind.Unknown;
            if (upscaler != Upscaler) Logger.Info($"UpscalingSigns: upscaler {upscaler} in {gameProcessId}");
            Upscaler = upscaler;
        }

        /// <summary>
        /// What generates the frames, for a game known to do it. Only then are its threads looked at.
        /// </summary>
        public FrameGenerationKind FindFrameGeneration()
        {
            if (isDlssGenerating) return FrameGenerationKind.DLSS;

            bool hasXeSS = false, hasDlss = false;
            foreach (long id in threadIds ?? new long[0])
            {
                string name = GetThreadName((int)id);
                if (string.IsNullOrEmpty(name)) continue;
                // FSR's threads only exist while it is on. DLSS keeps its threads afterwards.
                if (name.StartsWith("AMD FSR Presenter", StringComparison.Ordinal)
                    || name.StartsWith("AMD FSR Interpolation", StringComparison.Ordinal)) return FrameGenerationKind.FSR;
                if (name.StartsWith("XeSS-FG", StringComparison.Ordinal)) hasXeSS = true;
                else if (name.StartsWith("nv.sl.dlss_g", StringComparison.Ordinal)) hasDlss = true;
            }
            return hasXeSS ? FrameGenerationKind.XeSS : hasDlss ? FrameGenerationKind.DLSS : FrameGenerationKind.Unknown;
        }

        private static bool IsRecent(long seen, long now) => seen != 0 && now - seen <= HoldTicks;

        #region NVIDIA's driver

        private const uint NvAPI_NGX_GetNGXOverrideState = 0x3fd96fba;
        private const int NotInitialized = -4;
        private const ulong IsEvaluated = 1 << 10; // NV_NGX_DLSS_OVERRIDE_FLAG_EVALUATE
        private const int StateSize = 64;          // NV_NGX_DLSS_OVERRIDE_GET_STATE_PARAMS_V1

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetDlssStateDelegate(IntPtr state);

        /// <returns>False if the game doesn't use DLSS or there is no NVIDIA card.</returns>
        private bool ReadDlssState(long now, out ulong upscaling, out ulong rayReconstruction, out ulong frameGeneration)
        {
            upscaling = rayReconstruction = frameGeneration = 0;
            if (getDlssState == null)
            {
                // The card may be connected later.
                if (now < nextDriverTry) return false;
                nextDriverTry = now + RetryTicks;
                if (!NvidiaDriver.IsReady()) return false;
                getDlssState = NvidiaDriver.GetFunction<GetDlssStateDelegate>(NvAPI_NGX_GetNGXOverrideState);
                if (getDlssState == null) return false; // driver older than 570
            }

            IntPtr state = Marshal.AllocHGlobal(StateSize);
            try
            {
                for (int i = 0; i < StateSize; i += 8) Marshal.WriteInt64(state, i, 0);
                Marshal.WriteInt32(state, 0, StateSize | 1 << 16);
                Marshal.WriteInt32(state, 4, processId);
                int error = getDlssState(state);
                if (error == NotInitialized) getDlssState = null;
                if (error != 0) return false;
                upscaling = (ulong)Marshal.ReadInt64(state, 8);
                rayReconstruction = (ulong)Marshal.ReadInt64(state, 16);
                frameGeneration = (ulong)Marshal.ReadInt64(state, 24);
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(state);
            }
        }

        #endregion

        #region Thread names

        private const uint ThreadQueryLimitedInformation = 0x0800;

        private static string GetThreadName(int threadId)
        {
            IntPtr thread = OpenThread(ThreadQueryLimitedInformation, false, threadId);
            if (thread == IntPtr.Zero) return null;
            try
            {
                if (GetThreadDescription(thread, out IntPtr text) < 0) return null;
                try { return Marshal.PtrToStringUni(text); }
                finally { LocalFree(text); }
            }
            finally
            {
                CloseHandle(thread);
            }
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenThread(uint access, bool inherit, int threadId);

        [DllImport("kernel32.dll")]
        private static extern int GetThreadDescription(IntPtr thread, out IntPtr text);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        #endregion
    }
}
