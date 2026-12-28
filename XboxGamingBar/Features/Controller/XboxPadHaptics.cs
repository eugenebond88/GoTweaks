using NLog;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Gaming.Input;

namespace XboxGamingBar
{
    internal enum HapticButtons { Face, Front, Back, Trigger }

    /// <summary>
    /// Reactive Haptics on Xbox controllers and compatible ones. While the widget is open, Windows
    /// keeps their buttons and motors from every other program, so the helper can't do it. It does
    /// the Legion's own controller. Others, like Sony's, can't navigate Game Bar.
    /// </summary>
    internal sealed class XboxPadHaptics
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private const ushort LegionVendorId = 0x17EF;

        // These motors need longer to get going than the Legion's, for which the pulse length is set.
        private const int Stretch = 3;

        private const GamepadButtons Face = GamepadButtons.A | GamepadButtons.B | GamepadButtons.X | GamepadButtons.Y;
        private const GamepadButtons Paddles = GamepadButtons.Paddle1 | GamepadButtons.Paddle2 | GamepadButtons.Paddle3 | GamepadButtons.Paddle4;

        // A trigger counts as pressed at the same point as the Legion's; it is let go a bit lower,
        // so that a trembling finger doesn't click twice.
        private const double TriggerPress = 0.25;
        private const double TriggerRelease = 0.19;

        private sealed class Pad
        {
            public Gamepad Gamepad;
            public string Name;
            public bool IsLegion;
            public bool IsXbox360; // like the virtual controller of the controller emulation
            public bool HasLast;
            public GamepadButtons Buttons;
            public bool Left;
            public bool Right;
            public bool IsClicking;
            public DateTime ClickEnd;
        }

        private readonly Func<HapticButtons, bool, double> getStrength;
        private readonly List<Pad> pads = new List<Pad>();

        /// <param name="getStrength">
        /// How strong these buttons click, 0 to 1, when they are pressed (true) or let go.
        /// </param>
        public XboxPadHaptics(Func<HapticButtons, bool, double> getStrength)
        {
            this.getStrength = getStrength;
        }

        /// <summary>Reads the buttons, starts clicks and ends those that are over.</summary>
        /// <param name="canClick">False only keeps track of what is held.</param>
        /// <param name="isEmulating">
        /// The controller emulation repeats the Legion's buttons on a virtual Xbox 360 controller
        /// and passes its vibration on to the Legion, which clicks already.
        /// </param>
        public void Poll(bool canClick, bool isEmulating, int milliseconds)
        {
            try
            {
                var connected = Gamepad.Gamepads.ToList();
                pads.RemoveAll(p => !connected.Contains(p.Gamepad));
                foreach (var gamepad in connected)
                {
                    var pad = pads.FirstOrDefault(p => p.Gamepad.Equals(gamepad));
                    if (pad == null) pads.Add(pad = Create(gamepad));
                    if (pad.IsLegion || (isEmulating && pad.IsXbox360)) continue;

                    if (pad.IsClicking && DateTime.UtcNow >= pad.ClickEnd) Stop(pad);
                    double strength = Update(pad, gamepad.GetCurrentReading());
                    if (!canClick || strength <= 0) continue;

                    gamepad.Vibration = new GamepadVibration { LeftMotor = strength, RightMotor = strength };
                    pad.IsClicking = true;
                    pad.ClickEnd = DateTime.UtcNow.AddMilliseconds(milliseconds * Stretch);
                }
            }
            catch (Exception ex)
            {
                // A controller can go away at any time.
                Logger.Debug($"Haptics: {ex.Message}");
            }
        }

        /// <summary>Ends all clicks and forgets what is held.</summary>
        public void Stop()
        {
            foreach (var pad in pads)
            {
                try { if (pad.IsClicking) Stop(pad); }
                catch (Exception ex) { Logger.Debug($"Haptics: {ex.Message}"); }
            }
            pads.Clear();
        }

        /// <summary>For the log: what each controller reports right now.</summary>
        public string Describe()
        {
            try { return string.Join(", ", pads.Select(p => $"{p.Name}: {p.Gamepad.GetCurrentReading().Buttons}")); }
            catch (Exception ex) { return ex.Message; }
        }

        private static Pad Create(Gamepad gamepad)
        {
            var type = RawGameController.FromGameController(gamepad);
            var pad = new Pad
            {
                Gamepad = gamepad,
                Name = type == null ? "unknown" : $"{type.HardwareVendorId:X4}:{type.HardwareProductId:X4}",
                IsLegion = type?.HardwareVendorId == LegionVendorId,
                IsXbox360 = type?.HardwareVendorId == 0x045E && type.HardwareProductId == 0x028E,
            };
            Logger.Info($"Haptics: found controller {pad.Name}");
            return pad;
        }

        private static void Stop(Pad pad)
        {
            pad.IsClicking = false;
            pad.Gamepad.Vibration = new GamepadVibration();
        }

        /// <returns>How strong the change since the last time clicks, 0 if it doesn't.</returns>
        private double Update(Pad pad, GamepadReading reading)
        {
            bool left = reading.LeftTrigger >= (pad.Left ? TriggerRelease : TriggerPress);
            bool right = reading.RightTrigger >= (pad.Right ? TriggerRelease : TriggerPress);
            var changed = reading.Buttons ^ pad.Buttons;
            var pressed = changed & reading.Buttons;
            bool triggerChanged = left != pad.Left || right != pad.Right;
            bool triggerPressed = (left && !pad.Left) || (right && !pad.Right);
            bool hadLast = pad.HasLast;

            pad.Buttons = reading.Buttons;
            pad.Left = left;
            pad.Right = right;
            pad.HasLast = true;
            // Whatever is held when the controller appears is no press.
            if (!hadLast) return 0;

            double strength = 0;
            void Add(GamepadButtons mask, HapticButtons group)
            {
                if ((changed & mask) != 0) strength = Math.Max(strength, getStrength(group, (pressed & mask) != 0));
            }
            Add(Face, HapticButtons.Face);
            Add(~(Face | Paddles), HapticButtons.Front);
            Add(Paddles, HapticButtons.Back);
            if (triggerChanged) strength = Math.Max(strength, getStrength(HapticButtons.Trigger, triggerPressed));
            return strength;
        }
    }
}
