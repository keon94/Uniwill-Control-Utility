using System;
using System.Linq;
using System.Management;
using UCU.Contracts;
using UCU.Platform;
using UCU.Vendors.Uniwill;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Scripts.GPUs.NVIDIA;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The laptop UCU runs on: what it reports, and the vendor's definition that matches. Until
    /// <see cref="Detect"/> ran, an unlisted laptop with the default limits.
    /// </summary>
    public static class ThisLaptop
    {
        public static Machine Machine { get; private set; } = Machine.Unknown;

        public static Chassis Chassis { get; private set; } = UniwillLaptops.Identify(Machine.Unknown);

        private static PowerTable Power => Chassis.Power(Machine);

        /// <summary>The maker's driver page for this laptop; null when there is none.</summary>
        public static string? DriverPage => Chassis.DriverPage(Machine);

        /// <summary>The picture's pack URI; null when there is none.</summary>
        public static string? PictureUri =>
            Chassis.Picture is { } picture ? $"pack://application:,,,/Assets/Laptops/{picture}" : null;

        /// <summary>The most this laptop ships with under <paramref name="cooling"/>.</summary>
        public static PowerCeiling CeilingFor(CoolingVariant cooling) =>
            cooling == CoolingVariant.Water ? Power.Water : Power.Air;

        /// <summary>What a category's Default runs under <paramref name="cooling"/>.</summary>
        public static PowerMode StockMode(PresetCategory category, CoolingVariant cooling) => category switch
        {
            PresetCategory.Office => Power.Office,
            PresetCategory.Gaming => Power.Gaming,
            _ => cooling == CoolingVariant.Water ? Power.TurboOnWater : Power.TurboOnAir,
        };

        /// <summary>Reads the machine's identity. Needs the CPU family, so it runs after that is known.</summary>
        public static void Detect()
        {
            Machine = new Machine(
                Manufacturer: ReadWmi("Win32_ComputerSystem", "Manufacturer"),
                Model: ReadWmi("Win32_ComputerSystem", "Model"),
                Baseboard: ReadWmi("Win32_BaseBoard", "Product"),
                SystemSku: ReadWmi("Win32_ComputerSystem", "SystemSKUNumber"),
                Cpu: Family.TYPE == Family.ProcessorType.Intel ? CpuVendor.Intel : CpuVendor.Amd,
                Gpu: NvTuning.GetGpuName() ?? "");
            Chassis = UniwillLaptops.Identify(Machine);

            DiagnosticLogger.LogInfo(
                $"[Laptop] {Chassis.Name} (maker '{Machine.Manufacturer}', model '{Machine.Model}', board '{Machine.Baseboard}')");
        }

        /// <summary>
        /// What the laptop's EC offers. Everything until the engine has said so: an engine that is
        /// down must not hide a page, and the pages tell the user themselves what they cannot reach.
        /// </summary>
        public static LaptopFeatures Features { get; private set; } = LaptopFeatures.All;

        /// <summary>May come from any thread.</summary>
        public static event Action? FeaturesChanged;

        public static bool Supports(LaptopFeatures feature) => Features.HasFlag(feature);

        /// <summary>Takes the features from the engine's report. One without any comes from an older engine.</summary>
        public static void Learn(EngineInfoDto engine)
        {
            if (!engine.EcAvailable || engine.Features == LaptopFeatures.None || engine.Features == Features)
                return;

            Features = engine.Features;
            DiagnosticLogger.LogInfo($"[Laptop] the EC offers {Features}");
            FeaturesChanged?.Invoke();
        }

        private static string ReadWmi(string wmiClass, string property)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(@"root\CIMV2", $"SELECT {property} FROM {wmiClass}");
                return searcher.Get().Cast<ManagementBaseObject>().FirstOrDefault()?[property]?.ToString()?.Trim() ?? "";
            }
            catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException)
            {
                DiagnosticLogger.LogError(ex, $"Could not read {wmiClass}.{property}");
                return "";
            }
        }
    }
}
