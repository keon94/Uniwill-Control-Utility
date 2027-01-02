namespace OpenChassis.Platform
{
    /// <summary>The most a chassis ships with under one kind of cooling, in watts.</summary>
    public sealed record PowerCeiling(int CpuSustained, int CpuBoost, int GpuTgp, int DynamicBoost);

    /// <summary>What one of the laptop's own power modes runs, in watts. No Dynamic Boost is 0.</summary>
    public sealed record PowerMode(int CpuSustained, int CpuBoost, int GpuTgp, int DynamicBoost = 0);

    /// <summary>A chassis's stock power limits. Only Turbo depends on the cooling.</summary>
    public sealed record PowerTable(
        PowerCeiling Air,
        PowerCeiling Water,
        PowerMode Office,
        PowerMode Gaming,
        PowerMode TurboOnAir,
        PowerMode TurboOnWater);
}
