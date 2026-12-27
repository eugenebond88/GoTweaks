using System;

namespace XboxGamingBarHelper.Labs.Haptics
{
    /// <summary>Decides if and how a button clicks, from the user's haptics settings.</summary>
    /// <param name="milliseconds">The pulse length for the Legion's motors.</param>
    /// <returns>False if this button shouldn't click.</returns>
    internal delegate bool ClickRule(LegionButtonGroup group, bool pressed, out byte strength, out int milliseconds);

    /// <summary>
    /// A connected controller other than the Legion's own: turns its button changes into clicks
    /// on its own motors.
    /// </summary>
    internal abstract class HapticPad : IDisposable
    {
        // The first 16 bits are XInput's.
        protected const uint Touchpad = 0x10000;
        protected const uint Mute = 0x20000;
        protected const uint FirstPaddle = 0x40000;
        private const uint Paddles = 0xF * FirstPaddle;
        private const uint LeftTrigger = 0x1000000;
        private const uint RightTrigger = 0x2000000;

        private const uint Face = 0xF000;
        private const uint Front = 0x0FFF | Touchpad | Mute;

        // A trigger counts as pressed at the same point as the Legion's; it is let go a bit
        // lower, so that a trembling finger doesn't click twice.
        private const byte TriggerPress = 64;
        private const byte TriggerRelease = 48;

        private readonly object motorLock = new object();
        private readonly ClickRule rule;
        private readonly int stretch;
        private uint lastButtons;
        private bool hasLastButtons;
        private long clickEnd;
        private bool isClicking;

        /// <param name="stretch">
        /// How many times longer than on the Legion a pulse has to be: these motors need longer to
        /// get going.
        /// </param>
        protected HapticPad(string name, ClickRule rule, int stretch)
        {
            Name = name;
            this.rule = rule;
            this.stretch = stretch;
        }

        public string Name { get; }

        /// <summary>A click started, so its end has to be watched.</summary>
        public event Action ClickStarted;

        /// <summary>Sets the motors, 0 to stop.</summary>
        protected abstract void SetMotors(byte strength);

        protected void Update(uint buttons, byte leftTrigger, byte rightTrigger)
        {
            buttons |= Trigger(leftTrigger, LeftTrigger) | Trigger(rightTrigger, RightTrigger);
            uint changed = buttons ^ lastButtons;
            lastButtons = buttons;
            if (!hasLastButtons)
            {
                // Whatever is held when the controller appears is no press.
                hasLastButtons = true;
                return;
            }
            if (changed == 0) return;

            byte strongest = 0;
            int milliseconds = 0;
            void Add(uint mask, LegionButtonGroup group)
            {
                if ((changed & mask) == 0) return;
                bool pressed = (changed & mask & buttons) != 0;
                if (rule(group, pressed, out byte strength, out int length) && strength > strongest)
                {
                    strongest = strength;
                    milliseconds = length;
                }
            }
            Add(Face, LegionButtonGroup.Face);
            Add(Front, LegionButtonGroup.Front);
            Add(Paddles, LegionButtonGroup.Back);
            Add(LeftTrigger | RightTrigger, LegionButtonGroup.Trigger);
            if (strongest == 0) return;

            lock (motorLock)
            {
                SetMotors(strongest);
                clickEnd = DateTime.UtcNow.Ticks + milliseconds * stretch * TimeSpan.TicksPerMillisecond;
                isClicking = true;
            }
            ClickStarted?.Invoke();
        }

        private uint Trigger(byte value, uint bit)
        {
            bool isDown = value >= ((lastButtons & bit) != 0 ? TriggerRelease : TriggerPress);
            return isDown ? bit : 0;
        }

        /// <summary>Stops a click that is over.</summary>
        /// <returns>True while a click is still running.</returns>
        public bool Tick()
        {
            lock (motorLock)
            {
                if (isClicking && DateTime.UtcNow.Ticks >= clickEnd) Stop();
                return isClicking;
            }
        }

        private void Stop()
        {
            isClicking = false;
            SetMotors(0);
        }

        /// <summary>Ends a running click.</summary>
        public virtual void Dispose()
        {
            lock (motorLock)
            {
                if (isClicking) Stop();
            }
        }
    }
}
