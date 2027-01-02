using OpenChassis.Platform;

namespace OpenChassis.Vendors.Uniwill.Models
{
    /// <summary>XMG NEO 16, by Schenker.</summary>
    internal static class XmgNeo16
    {
        public static Chassis A25 { get; } = Define("A25", Boards.Amd2025);
        public static Chassis E25 { get; } = Define("E25", Boards.Intel2025);
        public static Chassis M26 { get; } = Define("M26", Boards.Intel2026);

        private static Chassis Define(string generation, string board) => new()
        {
            Name = $"XMG NEO 16 ({generation})",
            Matches = m => m.IsMadeBy("SchenkerTechnologiesGmbH") && m.HasBoard(board),
            Power = StockPower.For,
            Picture = "XMG/Neo-25.png",
            DriverPage = _ => $"https://download.schenker-tech.de/package/xmg-neo-16-{generation.ToLowerInvariant()}-xne16{generation.ToLowerInvariant()}/",
        };
    }
}
