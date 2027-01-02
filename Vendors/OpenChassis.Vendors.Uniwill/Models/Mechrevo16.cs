using OpenChassis.Platform;

namespace OpenChassis.Vendors.Uniwill.Models
{
    /// <summary>Mechrevo 16 Ultra: Dragon with AMD, Aurora with Intel.</summary>
    internal static class Mechrevo16
    {
        public static Chassis Dragon { get; } = Define("Dragon", Boards.Amd2025);
        public static Chassis Aurora { get; } = Define("Aurora", Boards.Intel2025);

        private static Chassis Define(string name, string board) => new()
        {
            Name = $"Mechrevo {name} 16 Ultra",
            Matches = m => m.IsMadeBy("MECHREVO") && m.HasBoard(board),
            Power = StockPower.For,
            Picture = $"Mechrevo/{name}-16-Ultra.png",
        };
    }
}
