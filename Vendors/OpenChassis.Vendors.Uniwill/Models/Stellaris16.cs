using OpenChassis.Platform;

namespace OpenChassis.Vendors.Uniwill.Models
{
    /// <summary>TUXEDO Stellaris 16.</summary>
    internal static class Stellaris16
    {
        public static Chassis Gen7Amd { get; } = Define("AMD", Boards.Amd2025);
        public static Chassis Gen7Intel { get; } = Define("Intel", Boards.Intel2025);

        private static Chassis Define(string cpu, string board) => new()
        {
            Name = $"Tuxedo Stellaris 16 Gen7 ({cpu})",
            Matches = m => m.IsMadeBy("TUXEDO") && m.HasBoard(board),
            Power = StockPower.For,
            Picture = "TuxedoComputers/Stellaris-16-Gen7.png",
            DriverPage = _ => $"https://mytuxedo.de/index.php/s/ZeB8FTf8CrpEtJr?dir=/Stellaris_Series/Stellaris_Gen7_{cpu}",
        };
    }
}
