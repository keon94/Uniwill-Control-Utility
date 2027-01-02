using OpenChassis.Platform;

namespace OpenChassis.Vendors.Uniwill.Models
{
    internal static class Mifcom16
    {
        public static Chassis Amd { get; } = Define("AMD", Boards.Amd2025);
        public static Chassis Intel { get; } = Define("Intel", Boards.Intel2025);

        private static Chassis Define(string cpu, string board) => new()
        {
            Name = $"Mifcom 16 ({cpu})",
            Matches = m => m.IsMadeBy("AiStone") && m.HasBoard(board),
            Power = StockPower.For,
            Picture = "Mifcom/16.png",
        };
    }
}
