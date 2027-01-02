namespace OpenChassis.Platform
{
    public enum CpuVendor
    {
        Amd,
        Intel,
    }

    /// <summary>What a computer says about itself. Text it does not report is empty.</summary>
    public sealed record Machine(
        string Manufacturer,
        string Model,
        string Baseboard,
        string SystemSku,
        CpuVendor Cpu,
        string Gpu)
    {
        public static Machine Unknown { get; } = new("", "", "", "", CpuVendor.Amd, "");

        /// <summary>The ACPI hardware ids of the devices in it. A vendor's own controller shows here whatever the brand.</summary>
        public IReadOnlySet<string> AcpiDevices { get; init; } = new HashSet<string>();

        public bool IsMadeBy(string manufacturer) =>
            Manufacturer.Equals(manufacturer, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether the baseboard's name holds <paramref name="marker"/>; brands add their own text around it.</summary>
        public bool HasBoard(string marker) =>
            Baseboard.Contains(marker, StringComparison.OrdinalIgnoreCase);

        public bool HasGpu(string name) =>
            Gpu.Contains(name, StringComparison.OrdinalIgnoreCase);
    }
}
