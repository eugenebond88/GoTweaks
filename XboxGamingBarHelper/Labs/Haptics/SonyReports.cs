namespace XboxGamingBarHelper.Labs.Haptics
{
    /// <summary>
    /// The HID reports of DualShock 4 and DualSense controllers. Offsets as in the Linux driver
    /// (hid-playstation) and SDL. Byte 0 is the report's ID.
    /// </summary>
    internal static class SonyReports
    {
        public const int VendorId = 0x054C;
        private const int BluetoothLength = 78;
        private const uint Hat = 0x0F;

        public static bool IsDualSense(int productId) => productId == 0x0CE6 || productId == 0x0DF2;

        public static bool IsDualShock4(int productId) => productId == 0x05C4 || productId == 0x09CC || productId == 0x0BA0;

        /// <param name="buttons">The three button bytes, the first one lowest.</param>
        /// <returns>False if the report holds no buttons.</returns>
        public static bool TryRead(byte[] report, int length, bool isDualSense, bool isUsb, out uint buttons, out byte l2, out byte r2)
        {
            buttons = 0;
            l2 = r2 = 0;

            // Over Bluetooth both start with short reports, laid out like a DualShock 4's over
            // USB, until something makes them send the full ones: the first rumble does.
            int buttonsAt, triggersAt;
            if (length < 10) return false;
            if (report[0] == 0x01)
            {
                buttonsAt = isDualSense && isUsb ? 8 : 5;
                triggersAt = isDualSense && isUsb ? 5 : 8;
            }
            else if (isDualSense && report[0] == 0x31)
            {
                buttonsAt = 9;
                triggersAt = 6;
            }
            else if (!isDualSense && report[0] == 0x11 && (report[1] & 0x80) != 0)
            {
                buttonsAt = 7;
                triggersAt = 10;
            }
            else
            {
                return false;
            }
            if (length < buttonsAt + 3 || length < triggersAt + 2) return false;

            // The upper bits of the third byte are a counter, except in a DualSense's full report.
            uint third = report[buttonsAt + 2];
            if (!isDualSense || (report[0] == 0x01 && !isUsb)) third &= 0x03;

            buttons = report[buttonsAt] | (uint)report[buttonsAt + 1] << 8 | third << 16;
            l2 = report[triggersAt];
            r2 = report[triggersAt + 1];
            return true;
        }

        /// <summary>From Sony's button bytes to XInput's bits, with the paddles and other extras above them.</summary>
        public static uint ToXInput(uint buttons, uint touchpad, uint mute, uint firstPaddle)
        {
            uint result = 0;
            void Map(uint from, uint to) { if ((buttons & from) != 0) result |= to; }

            uint hat = buttons & Hat; // 0 is up, then clockwise; from 8 on nothing is pressed
            if (hat == 7 || hat <= 1) result |= 0x0001;
            if (hat >= 3 && hat <= 5) result |= 0x0002;
            if (hat >= 5 && hat <= 7) result |= 0x0004;
            if (hat >= 1 && hat <= 3) result |= 0x0008;
            Map(0x10, 0x4000);     // Square, X
            Map(0x20, 0x1000);     // Cross, A
            Map(0x40, 0x2000);     // Circle, B
            Map(0x80, 0x8000);     // Triangle, Y
            Map(0x0100, 0x0100);   // L1
            Map(0x0200, 0x0200);   // R1
            Map(0x1000, 0x0020);   // Create or Share, View
            Map(0x2000, 0x0010);   // Options, Menu
            Map(0x4000, 0x0040);   // L3
            Map(0x8000, 0x0080);   // R3
            Map(0x010000, 0x0400); // PS, Xbox button
            Map(0x020000, touchpad);
            Map(0x040000, mute);
            for (int i = 0; i < 4; i++) Map(0x100000u << i, firstPaddle << i); // DualSense Edge
            return result;
        }

        /// <param name="hasNewVibration">DualSense: firmware 2.24 or newer, or a DualSense Edge.</param>
        /// <param name="sequence">DualSense over Bluetooth: counts the reports.</param>
        public static byte[] Rumble(byte strength, bool isDualSense, bool isUsb, bool hasNewVibration, int sequence)
        {
            byte[] report;
            int at;
            if (isUsb)
            {
                report = new byte[isDualSense ? 48 : 32];
                report[0] = (byte)(isDualSense ? 0x02 : 0x05);
                at = 1;
            }
            else
            {
                report = new byte[BluetoothLength];
                report[0] = (byte)(isDualSense ? 0x31 : 0x11);
                report[1] = (byte)(isDualSense ? (sequence & 0x0F) << 4 : 0xC4); // 0xC4: has a checksum, sends every 4 ms
                report[2] = (byte)(isDualSense ? 0x10 : 0x00);
                at = 3;
            }

            // The flags say which parts of the report count, so lights and the rest stay as they are.
            if (!isDualSense)
            {
                report[at] = 0x01;
                report[at + 3] = strength;
                report[at + 4] = strength;
            }
            else if (strength > 0)
            {
                report[at] = (byte)(hasNewVibration ? 0x02 : 0x03);
                report[at + 2] = strength;
                report[at + 3] = strength;
                if (hasNewVibration) report[at + 38] = 0x04;
            }
            // else: without the flags a DualSense stops, and goes back to the haptics that games
            // play as sound.

            if (!isUsb)
            {
                uint crc = Crc32(report, BluetoothLength - 4);
                for (int i = 0; i < 4; i++) report[BluetoothLength - 4 + i] = (byte)(crc >> (8 * i));
            }
            return report;
        }

        /// <summary>CRC-32 over 0xA2, which stands for "output report", and the bytes.</summary>
        internal static uint Crc32(byte[] bytes, int length)
        {
            uint crc = 0xFFFFFFFF;
            void Add(byte value)
            {
                crc ^= value;
                for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            }
            Add(0xA2);
            for (int i = 0; i < length; i++) Add(bytes[i]);
            return ~crc;
        }
    }
}
