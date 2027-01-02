using OpenChassis.Platform;

namespace OpenChassis.Vendors.Uniwill.Models
{
    /// <summary>
    /// Eluktronics HYDROC-16. Its baseboard carries the product name in place of Uniwill's mark,
    /// so the model name tells the generations apart.
    /// </summary>
    internal static class Hydroc16
    {
        public static Chassis G2 { get; } = new()
        {
            Name = "Eluktronics HYDROC-16 G2",
            Matches = m => m.IsMadeBy("Eluktronics Inc.") && m.Model.Equals("HYDROC-16 G2", StringComparison.OrdinalIgnoreCase),
            Power = StockPower.For,
            Picture = Pictures.Generic,
        };
    }
}
