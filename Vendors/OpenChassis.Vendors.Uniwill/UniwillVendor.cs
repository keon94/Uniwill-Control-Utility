using OpenChassis.Platform;
using OpenChassis.Vendors.Uniwill.Models;

namespace OpenChassis.Vendors.Uniwill
{
    /// <summary>Uniwill builds these laptops; other brands sell them under their own names.</summary>
    public class UniwillVendor : IVendor
    {
        /// <summary>The ACPI device of Uniwill's controller, which UWACPIDriver.sys binds to.</summary>
        private const string Controller = "INOU0000";

        public string Name => "Uniwill";

        /// <summary>Every model OpenChassis knows by name. A new one is added here and in its own file.</summary>
        public static IReadOnlyList<Chassis> Models { get; } = new[]
        {
            Hydroc16.G2,
            XmgNeo16.A25, XmgNeo16.E25, XmgNeo16.M26,
            Recoil16.Amd, Recoil16.Intel,
            Mifcom16.Amd, Mifcom16.Intel,
            Stellaris16.Gen7Amd, Stellaris16.Gen7Intel,
            Mechrevo16.Dragon, Mechrevo16.Aurora,
        };

        /// <summary>A model OpenChassis knows, or any other laptop that has Uniwill's controller.</summary>
        public Chassis? Identify(Machine machine) =>
            Models.FirstOrDefault(chassis => chassis.Matches(machine))
            ?? (machine.AcpiDevices.Contains(Controller) ? Unlisted(machine) : null);

        // It works the same under a brand OpenChassis does not know.
        private static Chassis Unlisted(Machine machine) => new()
        {
            Name = machine.Model.Length > 0 ? machine.Model : "Uniwill laptop",
            Matches = _ => true,
            Power = StockPower.For,
            Picture = machine.HasBoard("X6") || machine.HasBoard("XA") ? Pictures.Generic : null,
        };
    }

    /// <summary>The marks in the baseboard name that tell Uniwill's own designs apart.</summary>
    internal static class Boards
    {
        public const string Amd2025 = "X6FR";
        public const string Intel2025 = "X6AR";
        public const string Intel2026 = "XxAF";
    }

    internal static class Pictures
    {
        /// <summary>The laptop as Uniwill builds it, without a brand.</summary>
        public const string Generic = "Uniwill/IDY.png";
    }
}
