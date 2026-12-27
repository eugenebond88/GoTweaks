using System.Runtime.InteropServices;
using XboxGamingBarHelper.ControllerEmulation.Viiper;

namespace XboxGamingBarHelper.Labs.Haptics
{
    /// <summary>An Xbox controller, or any other that Windows treats as one.</summary>
    internal sealed class XInputHapticPad : HapticPad
    {
        private readonly uint slot;

        public XInputHapticPad(uint slot, ushort vendorId, ushort productId, ClickRule rule)
            : base($"XInput slot {slot} ({vendorId:X4}:{productId:X4})", rule, 3)
        {
            this.slot = slot;
            VendorId = vendorId;
            ProductId = productId;
        }

        public ushort VendorId { get; }

        public ushort ProductId { get; }

        /// <returns>False if the controller is gone.</returns>
        public bool Poll()
        {
            var state = new ViiperXInputState();
            if (GetStateWithGuide(slot, ref state) != ViiperXInput.ErrorSuccess) return false;
            Update(state.Gamepad.Buttons, state.Gamepad.LeftTrigger, state.Gamepad.RightTrigger);
            return true;
        }

        protected override void SetMotors(byte strength)
        {
            ushort speed = (ushort)(strength * 257); // 0..255 -> 0..65535
            var vibration = new ViiperXInputVibration { LeftMotorSpeed = speed, RightMotorSpeed = speed };
            ViiperXInput.SetState(slot, ref vibration);
        }

        // Like XInputGetState, but with the Xbox button. Undocumented, but stable and used by
        // Steam and SDL.
        [DllImport("xinput1_4.dll", EntryPoint = "#100")]
        private static extern uint GetStateWithGuide(uint slot, ref ViiperXInputState state);
    }
}
