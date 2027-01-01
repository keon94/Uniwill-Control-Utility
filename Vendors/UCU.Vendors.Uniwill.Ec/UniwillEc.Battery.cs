using System.Diagnostics;
using UCU.Core.Ec;
using UCU.Hardware.Ec;
using static UCU.Core.Ec.Generated.EcVault;

namespace UCU.Vendors.Uniwill.Ec
{
    // Charging mode and battery readings; two-byte values are little-endian.
    //
    // REG_BATTERY_LIMIT_UP and _DOWN are a threshold pair on another chassis family. On this
    // one they are not (they read 0 and 95), so nothing writes them.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Reads the battery charging mode from EC register 0x7A6.
        /// Mode bits are in bits 3-5 (mask 0x38). Raw values: 0x08, 0x18, 0x28.
        /// Returns: 0 = 100% (High Capacity), 1 = 80% (Balanced), 2 = 60% (Stationary)
        /// Returns 0 if no mode is set (raw bits 3-5 are clear).
        /// </summary>
        public int GetBatteryMode()
        {
            EnsureInitialized();
            byte val = ReadECRegister(REG_BATTERY_MODE);
            // The mode is the field at bits 3-5; the EC may hold other flags in the
            // same register, so an exact-byte match is unreliable. EcBatteryCodec
            // masks the field and falls back to High Capacity on an unknown value.
            int mode = EcBatteryCodec.DecodeMode(val);
            DebugLog($"[Battery] GetBatteryMode: raw=0x{val:X2}, masked=0x{val & EcBatteryCodec.ModeMask:X2}, mode={mode}");
            return mode;
        }

        /// <summary>
        /// Writes the battery charging mode to EC register 0x7A6.
        /// Mode: 0 = 100% (High Capacity, 0x08), 1 = 80% (Balanced, 0x18), 2 = 60% (Stationary, 0x28)
        /// </summary>
        public void SetBatteryMode(int mode)
        {
            EnsureInitialized();
            byte val = EcBatteryCodec.EncodeMode(mode);
            WriteECRegister(REG_BATTERY_MODE, val);
            DebugLog($"[Battery] SetBatteryMode: mode={mode} (raw=0x{val:X2})");
        }

        /// <summary>
        /// Live charge-gate state: true while the EC gates charging (the battery
        /// sits at/above its ceiling). Read-only status row — 0x0742!bit4; the
        /// same bit is the fan-turbo support flag on fan rows (the EC byte is
        /// feature-multiplexed, and each row reads its own meaning).
        /// </summary>
        public bool GetBatteryGateStatus()
        {
            EnsureInitialized();
            byte val = ReadECRegister(REG_BATTERY_GATE_STATUS);
            bool active = EcBatteryCodec.IsChargeGateActive(val);
            DebugLog($"[Battery] GetBatteryGateStatus: raw=0x{val:X2}, gate={active}");
            return active;
        }

        /// <summary>
        /// True while a platform override is pinned on 0x0770 (anything but the
        /// documented reset 0xFF). Read-only awareness row: a firmware-side or
        /// third-party pin changes how the EC applies charge modes, and the
        /// charge-limit UI must say when the EC is not answering naively.
        /// </summary>
        public bool GetBatteryPlatformOverride()
        {
            EnsureInitialized();
            byte val = ReadECRegister(REG_BATTERY_PLATFORM_OVERRIDE);
            bool active = EcBatteryCodec.IsPlatformOverrideActive(val);
            DebugLog($"[Battery] GetBatteryPlatformOverride: raw=0x{val:X2}, override={active}");
            return active;
        }

        /// <summary>
        /// The charge-threshold pair the current mode implies (ceiling +
        /// hysteresis). Derived from the verified mode register — this chassis
        /// exposes no threshold registers (see REG_BATTERY_LIMIT_UP above), so
        /// there is no threshold write path, only an honest read-back view.
        /// </summary>
        public (int UpPercent, int DownPercent) GetBatteryThresholds()
        {
            int mode = GetBatteryMode();
            var pair = EcBatteryCodec.ThresholdsForMode(mode);
            EcBatteryCodec.ValidateThresholds(pair.UpPercent, pair.DownPercent);
            return pair;
        }

        /// <summary>
        /// Reads battery telemetry directly from EC registers (matches MechControl approach).
        /// Returns null if battery info is unavailable.
        /// </summary>
        public BatteryTelemetry? ReadBatteryTelemetry()
        {
            EnsureInitialized();
            try
            {
                // Power source: bit 0 of 0x490
                byte powerSource = ReadECRegister(REG_BATTERY_POWER_SOURCE);
                bool isAcPowered = EcWordCodec.IsAcPowered(powerSource);

                // State of charge from 0x4AB (byte, percentage)
                int stateOfCharge = ReadECRegister(REG_BATTERY_SOC);

                // Cycle count: LE u16 at 0x4A6
                int cycleCount = ReadEcUInt16(REG_BATTERY_CYCLE_COUNT_LO);

                // Temperature: LE u16 at 0x4A2, value is Kelvin×10
                int tempKelvinX10 = ReadEcUInt16(REG_BATTERY_TEMP_LO);
                int temperatureC = EcWordCodec.KelvinTenthsToCelsius(tempKelvinX10);

                // Present voltage: LE u16 at 0x438 (mV)
                int presentVoltageMv = ReadEcUInt16(REG_BATTERY_PRESENT_VOLTAGE_LO);

                // Charge rate: LE u16 at 0x434 (mA)
                int chargeRateMa = ReadEcUInt16(REG_BATTERY_CHARGE_RATE_LO);

                // Health: FullChargeCapacity / DesignCapacity × 100
                int designCapacityMah = ReadEcUInt16(REG_BATTERY_DESIGN_CAP_LO);
                int fullChargeCapacityMah = ReadEcUInt16(REG_BATTERY_FULL_CHARGE_CAP_LO);
                int healthPercent = EcWordCodec.ComputeHealthPercent(fullChargeCapacityMah, designCapacityMah);

                var telemetry = new BatteryTelemetry
                {
                    IsAcPowered = isAcPowered,
                    StateOfCharge = stateOfCharge,
                    HealthPercent = healthPercent,
                    TemperatureC = temperatureC,
                    CycleCount = cycleCount,
                    PresentVoltageMv = presentVoltageMv,
                    ChargeRateMa = chargeRateMa
                };

                Debug.WriteLine($"[EC] [Battery] ReadBatteryTelemetry: AC={(isAcPowered ? "plugged" : "unplugged")}, SoC={stateOfCharge}%, Health={healthPercent}%, Temp={temperatureC}°C, Cycles={cycleCount}, Voltage={presentVoltageMv}mV, ChargeRate={chargeRateMa}mA");
                return telemetry;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Reads only the battery temperature from the EC (Kelvin×10 at 0x4A2).
        /// Lightweight — reads a single register pair, no full telemetry.
        /// </summary>
        public int ReadBatteryTemperatureC()
        {
            EnsureInitialized();
            int tempKelvinX10 = ReadEcUInt16(REG_BATTERY_TEMP_LO);
            return EcWordCodec.KelvinTenthsToCelsius(tempKelvinX10);
        }

        /// <summary>
        /// Reads a little-endian uint16 from two consecutive EC registers.
        /// </summary>
        private int ReadEcUInt16(ushort loAddress)
        {
            byte lo = ReadECRegister(loAddress);
            byte hi = ReadECRegister((ushort)(loAddress + 1));
            return EcWordCodec.CombineLittleEndian(lo, hi);
        }
    }
}
