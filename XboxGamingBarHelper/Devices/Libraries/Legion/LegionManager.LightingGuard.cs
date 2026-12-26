using System;
using System.Threading;
using System.Threading.Tasks;
using XboxGamingBarHelper.Services;

namespace XboxGamingBarHelper.Devices.Libraries.Legion
{
    /// <summary>
    /// Keeps the user's stick lighting on the controllers.
    ///
    /// The light properties only write to hardware when their value CHANGES, so once
    /// something else has repainted the sticks (Windows Dynamic Lighting after sign-in, a
    /// controller that re-enumerated and fell back to its stored colors) or the one write at
    /// startup found no controller, the helper and the widget kept showing the right settings
    /// and nothing ever sent them again until the user moved a slider. The moments when that
    /// happens are known, so the full lighting state is sent again at each of them.
    /// </summary>
    internal partial class LegionManager
    {
        private const int ReopenReapplyMinIntervalSeconds = 30;

        private readonly object _lightReapplyLock = new object();
        private long _lastReopenReapplyTicksUtc;
        private volatile int _userRgbSlot;

        /// <summary>Tells whether the user wants Windows kept off the stick lights. Set by Program.</summary>
        public Func<bool> KeepWindowsOffLights { get; set; }

        /// <summary>Tells whether a reactive effect is painting the sticks right now. Set by Program.</summary>
        public Func<bool> LightEffectActive { get; set; }

        /// <summary>True while a game drives the stick lights through the emulated pad's lightbar.</summary>
        public bool LightbarMirrorActive { get; set; }

        /// <summary>
        /// True once lighting was set by the user or loaded from their profile. False while the
        /// properties still hold the built-in defaults, which must never reach the hardware (#81).
        /// </summary>
        public bool HasUserLighting =>
            (LegionLightMode?.HasUserValue ?? false) ||
            (LegionLightColor?.HasUserValue ?? false) ||
            (LegionLightBrightness?.HasUserValue ?? false) ||
            (LegionLightSpeed?.HasUserValue ?? false);

        /// <summary>
        /// The user picked one of the controller's stored lighting profiles. Our own settings
        /// live in slot 3, so slots 1 and 2 must be re-activated instead of overwritten.
        /// </summary>
        internal void NoteUserRgbSlot(int slot)
        {
            _userRgbSlot = slot == 3 ? 0 : slot;
        }

        /// <summary>
        /// Sends the user's lighting again at each of the given times, in seconds from now.
        /// More than one because Windows and the controller finish settling at their own pace.
        /// </summary>
        public void ScheduleLightingReapply(string reason, params int[] secondsFromNow)
        {
            _ = Task.Run(async () =>
            {
                int elapsed = 0;
                foreach (int at in secondsFromNow)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, at - elapsed)));
                    elapsed = at;
                    try { ReapplyUserLighting(reason); }
                    catch (Exception ex) { Logger.Warn($"Lighting re-apply ({reason}) failed: {ex.Message}"); }
                }
            });
        }

        private void ReapplyUserLighting(string reason)
        {
            lock (_lightReapplyLock)
            {
                if ((KeepWindowsOffLights?.Invoke() ?? false) && WindowsDynamicLighting.Block() > 0)
                {
                    // Give Windows a moment to let go, or it paints over the write below.
                    Thread.Sleep(1500);
                }

                if (LightbarMirrorActive)
                {
                    // The cached fields hold the game's color; send that one again.
                    bool resent = SetLightMode(lightMode, out _);
                    Logger.Info($"Lighting re-apply ({reason}): game color {lightColor} => {resent}");
                    return;
                }

                if (!HasUserLighting)
                {
                    Logger.Debug($"Lighting re-apply ({reason}) skipped: no lighting set in GoTweaks");
                    return;
                }

                int slot = _userRgbSlot;
                if (slot != 0)
                {
                    bool activated = Labs.LegionButtonMonitor.Current?.ApplyRgbActiveProfile(slot) ?? false;
                    Logger.Info($"Lighting re-apply ({reason}): stored profile {slot} => {activated}");
                    return;
                }

                // The cached fields keep the last value that was WRITTEN, which is still the
                // default if the controller was missing at the time. The properties hold what
                // the user asked for.
                if (!string.IsNullOrEmpty(LegionLightColor.Value)) lightColor = LegionLightColor.Value;
                lightBrightness = Math.Max(0, Math.Min(100, LegionLightBrightness.Value));
                lightSpeed = Math.Max(0, Math.Min(100, LegionLightSpeed.Value));
                lightMode = LegionLightMode.Value;
                _lightStateKnown = true;

                if (LightEffectActive?.Invoke() ?? false)
                {
                    // The effect repaints the sticks itself and returns to the state above.
                    Logger.Debug($"Lighting re-apply ({reason}) left to the running light effect");
                    return;
                }

                bool ok = SetLightMode(lightMode, out string failure);
                Logger.Info($"Lighting re-apply ({reason}): mode={lightMode}, color={lightColor}, " +
                    $"brightness={lightBrightness}, speed={lightSpeed} => {(ok ? "sent" : failure)}");
            }
        }

        /// <summary>
        /// The controller service had to reopen its handle in the middle of a command, which
        /// means the controller re-enumerated without <see cref="Update"/> noticing.
        /// </summary>
        private void OnControllerHandleReopened()
        {
            long now = DateTime.UtcNow.Ticks;
            long last = Interlocked.Read(ref _lastReopenReapplyTicksUtc);
            // Also stops a controller that needs a reopen for every write from looping here.
            if (now - last < TimeSpan.FromSeconds(ReopenReapplyMinIntervalSeconds).Ticks) return;
            if (Interlocked.CompareExchange(ref _lastReopenReapplyTicksUtc, now, last) != last) return;
            ScheduleLightingReapply("controller re-enumerated", 3, 10);
        }
    }
}
