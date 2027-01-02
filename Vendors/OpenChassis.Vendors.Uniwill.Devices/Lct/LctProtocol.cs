using OpenChassis.Platform.Devices;

namespace OpenChassis.Vendors.Uniwill.Devices.Lct
{
    /// <summary>
    /// What the LCT coolers (LCT21001, LCT22002) understand, over the Nordic UART service:
    /// 8-byte frames FE [command] [on/off] [4 bytes] EF, without a checksum.
    /// </summary>
    internal static class LctProtocol
    {
        public static readonly Guid UartService = new("6E400001-B5A3-F393-E0A9-E50E24DCCA9E");
        public static readonly Guid UartWrite = new("6E400002-B5A3-F393-E0A9-E50E24DCCA9E");
        public static readonly Guid UartNotify = new("6E400003-B5A3-F393-E0A9-E50E24DCCA9E");

        public const byte FrameStart = 0xFE;
        public const byte FrameEnd = 0xEF;

        public const byte SystemCommand = 0x19;
        public const byte FanCommand = 0x1B;
        public const byte PumpCommand = 0x1C;
        public const byte LightCommand = 0x1E;

        /// <summary>The cooler reports its flow meter on its own.</summary>
        public const byte MeterPush = 0x31;
        public const byte MeterQuery = 0x32;

        /// <summary>The duty the pump runs at; its voltage sets the speed.</summary>
        public const byte PumpDuty = 60;

        /// <summary>All outputs off, the link stays. Also sent before disconnecting.</summary>
        public static byte[] Sleep() => Frame(SystemCommand, false, 0x01);

        /// <summary>The maker's mode for filling the loop with water.</summary>
        public static byte[] Filling(bool on) => Frame(SystemCommand, on, 0x04, on ? (byte)0x50 : (byte)0);

        public static byte[] Pump(PumpVoltage voltage, byte duty = PumpDuty) =>
            voltage == PumpVoltage.Off ? Frame(PumpCommand, false) : Frame(PumpCommand, true, duty, (byte)voltage);

        public static byte[] Fan(FanSpeed speed) =>
            speed == FanSpeed.Off ? Frame(FanCommand, false) : Frame(FanCommand, true, (byte)speed);

        public static byte[] Light(RgbState mode, RgbColor color)
        {
            if (mode == RgbState.Off)
                return Frame(LightCommand, false);

            (byte r, byte g, byte b) = color switch
            {
                RgbColor.Green => ((byte)0, (byte)255, (byte)0),
                RgbColor.Blue => ((byte)0, (byte)0, (byte)255),
                RgbColor.White => ((byte)255, (byte)255, (byte)255),
                _ => ((byte)255, (byte)0, (byte)0),
            };
            return Frame(LightCommand, true, r, g, b, (byte)mode);
        }

        public static byte[] QueryMeter() => Frame(MeterQuery, false);

        /// <summary>Asks for the firmware version: the letters "sw" without a frame. The answer is plain text.</summary>
        public static byte[] QueryFirmware() => "sw"u8.ToArray();

        public static bool IsFrame(byte[] data) =>
            data.Length >= 5 && data[0] == FrameStart && data[^1] == FrameEnd;

        private static byte[] Frame(byte command, bool on, byte a = 0, byte b = 0, byte c = 0, byte d = 0) =>
            [FrameStart, command, on ? (byte)1 : (byte)0, a, b, c, d, FrameEnd];
    }
}