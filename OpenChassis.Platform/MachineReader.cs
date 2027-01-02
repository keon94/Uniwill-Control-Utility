using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace OpenChassis.Platform
{
    /// <summary>
    /// Reads what the computer says about itself. The app and the engine both use it, so they
    /// always pick the same vendor. Fast and unprivileged; the GPU is the caller's to add.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static class MachineReader
    {
        private const string BiosKey = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
        private const string CpuKey = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0";

        private const uint FilterEnumerator = 0x1;
        private const uint FilterPresent = 0x100;

        public static Machine Read() => new(
            Manufacturer: ReadText(BiosKey, "SystemManufacturer"),
            Model: ReadText(BiosKey, "SystemProductName"),
            Baseboard: ReadText(BiosKey, "BaseBoardProduct"),
            SystemSku: ReadText(BiosKey, "SystemSKU"),
            Cpu: ReadText(CpuKey, "VendorIdentifier").Contains("Intel", StringComparison.OrdinalIgnoreCase) ? CpuVendor.Intel : CpuVendor.Amd,
            Gpu: "")
        {
            AcpiDevices = ReadAcpiDevices(),
        };

        private static string ReadText(string key, string value) =>
            (Registry.GetValue(key, value, null) as string)?.Trim() ?? "";

        // Only devices that are there now: the registry also keeps those of a laptop the disk came from.
        private static IReadOnlySet<string> ReadAcpiDevices()
        {
            const uint filter = FilterEnumerator | FilterPresent;
            if (CM_Get_Device_ID_List_SizeW(out uint length, "ACPI", filter) != 0)
                return new HashSet<string>();

            var list = new char[length];
            if (CM_Get_Device_ID_ListW("ACPI", list, length, filter) != 0)
                return new HashSet<string>();

            // Each entry is ACPI\<device>\<instance>.
            return new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(id => id.Split('\\')[1])
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);
    }
}
