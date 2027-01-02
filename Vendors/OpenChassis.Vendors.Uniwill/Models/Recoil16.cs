using OpenChassis.Platform;

namespace OpenChassis.Vendors.Uniwill.Models
{
    /// <summary>PCSpecialist Recoil III 16.</summary>
    internal static class Recoil16
    {
        public static Chassis Amd { get; } = Define("AMD", Boards.Amd2025);
        public static Chassis Intel { get; } = Define("Intel", Boards.Intel2025);

        private static Chassis Define(string cpu, string board) => new()
        {
            Name = $"PCSpecialist Recoil III 16 ({cpu})",
            Matches = m => m.IsMadeBy("PCSpecialist") && m.HasBoard(board),
            Power = StockPower.For,
            Picture = $"PCSpecialist/Recoil-3-16-{cpu}.png",
            // A custom BIOS can leave the SKU empty, and the page is found by it.
            DriverPage = m => m.SystemSku.Length > 0 ? $"https://www.pcspecialist.ie/drivers/{m.SystemSku}/w11/" : null,
        };
    }
}
