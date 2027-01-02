using OpenChassis.Platform;

namespace OpenChassis.Vendors.Uniwill
{
    /// <summary>
    /// The power limits the 16-inch design ships with. Every brand that sells it uses the same
    /// ones so far; a model that differs gets its own table in its own file.
    /// </summary>
    internal static class StockPower
    {
        private const int DynamicBoost = 25;
        private const int OfficeTgp = 95;

        public static PowerTable For(Machine machine)
        {
            // The RTX 5080 and 5090 share one limit, and it stands in for a GPU OpenChassis does not know.
            int tgp = machine.HasGpu("5070 Ti") ? 115 : 150;
            return machine.Cpu == CpuVendor.Intel ? CoreUltra9(tgp) : Ryzen9(tgp);
        }

        // Ryzen 9 9955HX / 9955HX3D. Turbo runs the sustained ceiling of the cooling.
        private static PowerTable Ryzen9(int tgp) => new(
            Air: new PowerCeiling(130, 135, tgp, DynamicBoost),
            Water: new PowerCeiling(160, 160, tgp, DynamicBoost),
            Office: new PowerMode(45, 45, OfficeTgp),
            Gaming: new PowerMode(75, 85, tgp),
            TurboOnAir: new PowerMode(130, 130, tgp, DynamicBoost),
            TurboOnWater: new PowerMode(160, 160, tgp, DynamicBoost));

        // Core Ultra 9 275HX.
        private static PowerTable CoreUltra9(int tgp) => new(
            Air: new PowerCeiling(160, 200, tgp, DynamicBoost),
            Water: new PowerCeiling(200, 200, tgp, DynamicBoost),
            Office: new PowerMode(45, 45, OfficeTgp),
            Gaming: new PowerMode(75, 75, tgp),
            TurboOnAir: new PowerMode(160, 200, tgp, DynamicBoost),
            TurboOnWater: new PowerMode(160, 200, tgp, DynamicBoost));
    }
}
