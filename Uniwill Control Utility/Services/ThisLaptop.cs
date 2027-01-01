using System;
using System.Diagnostics.CodeAnalysis;
using UCU.Contracts;
using UCU.Platform;
using UCU.Platform.Devices;
using UCU.Vendors.Uniwill.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts.GPUs.NVIDIA;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The laptop UCU runs on: what it reports, the vendor that recognises it, and what that
    /// vendor knows of it. A laptop no vendor recognises has the generic one, which knows nothing.
    /// </summary>
    public static class ThisLaptop
    {
        /// <summary>Every vendor the app knows. Nothing else in it names one.</summary>
        private static readonly IDeviceVendor[] Vendors = { new UniwillDeviceVendor() };

        static ThisLaptop() => Identify(MachineReader.Read());

        public static Machine Machine { get; private set; }

        public static IDeviceVendor Vendor { get; private set; }

        public static Chassis Chassis { get; private set; }

        [MemberNotNull(nameof(Machine), nameof(Vendor), nameof(Chassis))]
        internal static void Identify(Machine machine)
        {
            Machine = machine;
            Vendor = Vendors.For(machine, new GenericDeviceVendor());
            Chassis = Vendor.Identify(machine)!; // it was chosen because it recognises the machine
            Features = Vendor is GenericVendor ? LaptopFeatures.None : LaptopFeatures.All;
        }

        private static PowerTable? Power => Chassis.Power(Machine);

        /// <summary>Whether the vendor says what the laptop ships with; without it, a Default leaves the power to the system.</summary>
        public static bool HasStockPower => Power is not null;

        /// <summary>The maker's driver page for this laptop; null when there is none.</summary>
        public static string? DriverPage => Chassis.DriverPage(Machine);

        /// <summary>The picture's pack URI; null when there is none.</summary>
        public static string? PictureUri =>
            Chassis.Picture is { } picture ? $"pack://application:,,,/Assets/Laptops/{picture}" : null;

        /// <summary>The most this laptop ships with under <paramref name="cooling"/>; null when not known.</summary>
        public static PowerCeiling? CeilingFor(CoolingVariant cooling) =>
            cooling == CoolingVariant.Water ? Power?.Water : Power?.Air;

        /// <summary>What a category's Default runs under <paramref name="cooling"/>; null when not known.</summary>
        public static PowerMode? StockMode(PresetCategory category, CoolingVariant cooling) => category switch
        {
            PresetCategory.Office => Power?.Office,
            PresetCategory.Gaming => Power?.Gaming,
            _ => cooling == CoolingVariant.Water ? Power?.TurboOnWater : Power?.TurboOnAir,
        };

        /// <summary>Adds the GPU, which takes a while to ask, and logs who this is.</summary>
        public static void Detect()
        {
            Machine = Machine with { Gpu = NvTuning.GetGpuName() ?? "" };
            DiagnosticLogger.LogInfo(
                $"[Laptop] {Chassis.Name}, vendor {Vendor.Name} (maker '{Machine.Manufacturer}', model '{Machine.Model}', board '{Machine.Baseboard}')");
        }

        /// <summary>
        /// What the vendor supports on this laptop. Everything until the engine has said so: an
        /// engine that is down must not gray a page out, and the pages tell the user themselves
        /// what they cannot reach.
        /// </summary>
        public static LaptopFeatures Features { get; private set; }

        /// <summary>Bindings to <see cref="Features"/> find it by its name.</summary>
        public static event EventHandler? FeaturesChanged;

        public static bool Supports(LaptopFeatures feature) => Features.HasFlag(feature);

        /// <summary>Takes the features from the engine's report. On the UI thread: WPF drops changes of a static property from another one.</summary>
        public static void Learn(EngineInfoDto engine)
        {
            if (engine.Features is not { } reported)
                return;

            LaptopFeatures features = reported | (Features & LaptopFeatures.Lighting);
            if (features == Features)
                return;

            Features = features;
            DiagnosticLogger.LogInfo($"[Laptop] supports {Features}");
            FeaturesChanged?.Invoke(null, EventArgs.Empty);
        }
    }
}
