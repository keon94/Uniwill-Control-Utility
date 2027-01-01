using UCU.Platform;
using UCU.Vendors.Uniwill.Models;

namespace UCU.Vendors.Uniwill
{
    /// <summary>Every laptop model UCU knows by name. A new one is added here and in its own file.</summary>
    public static class UniwillLaptops
    {
        public static IReadOnlyList<Chassis> All { get; } = new[]
        {
            Hydroc16.G2,
            XmgNeo16.A25, XmgNeo16.E25, XmgNeo16.M26,
            Recoil16.Amd, Recoil16.Intel,
            Mifcom16.Amd, Mifcom16.Intel,
            Stellaris16.Gen7Amd, Stellaris16.Gen7Intel,
            Mechrevo16.Dragon, Mechrevo16.Aurora,
        };

        /// <summary>The definition for <paramref name="machine"/>; one no entry matches gets a generic one.</summary>
        public static Chassis Identify(Machine machine) =>
            All.FirstOrDefault(chassis => chassis.Matches(machine)) ?? Unlisted(machine);

        // Another brand may sell the same laptop, so UCU treats an unlisted machine as one.
        private static Chassis Unlisted(Machine machine) => new()
        {
            Name = machine.Model.Length > 0 ? machine.Model : "Unknown laptop",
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
