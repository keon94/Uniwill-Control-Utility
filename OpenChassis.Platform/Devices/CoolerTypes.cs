namespace OpenChassis.Platform.Devices
{
    /// <summary>What the cooler's light does.</summary>
    public enum RgbState : byte
    {
        Off = 0xFF,
        Static = 0x00,
        Breathe = 0x01,
        Colorful = 0x02,
        BreatheColor = 0x03
    }

    /// <summary>What the cooler's flow meter says.</summary>
    public enum FlowStatus
    {
        /// <summary>Pump is off — no flow expected.</summary>
        Off,
        /// <summary>No data yet — pump state unknown.</summary>
        Unknown,
        /// <summary>Pump just started — grace period before fault detection.</summary>
        Starting,
        /// <summary>Coolant flow detected — normal operation.</summary>
        Ok,
        /// <summary>Pump running but no flow — possible leak or blockage.</summary>
        Fault
    }

    /// <summary>Pump voltages. The numbers are the LCT coolers' own codes and not in order.</summary>
    public enum PumpVoltage : byte
    {
        Off = 0xFF,
        V7 = 0x02,
        V8 = 0x03,
        V11 = 0x00
    }

    /// <summary>The cooler's fan duty in percent. The names are only the presets: any number from 1 to 100 is valid.</summary>
    public enum FanSpeed : byte
    {
        Off = 0xFF,
        Percent25 = 25,
        Percent50 = 50,
        Percent75 = 75,
        Percent90 = 90,
        Percent95 = 95,
        Percent100 = 100
    }

    /// <summary>The colours the cooler's light is offered in.</summary>
    public enum RgbColor : byte
    {
        Red = 0x01,
        Green = 0x02,
        Blue = 0x03,
        White = 0x04
    }

    /// <summary>A liquid cooler found in reach.</summary>
    public sealed class WaterCoolerDeviceInfo
    {
        /// <summary>The Bluetooth address.</summary>
        public string Address { get; set; } = string.Empty;

        /// <summary>The friendly device name reported by the cooler.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Signal strength in dBm (negative value, closer to zero is stronger).</summary>
        public int Rssi { get; set; }
    }
}
