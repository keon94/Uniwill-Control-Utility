using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OpenChassis.Vendors.Uniwill.Devices.Ite8291
{
    /// <summary>One HID collection of the controller, open for writing. Each call answers whether the report went out.</summary>
    internal interface IHidPort : IDisposable
    {
        bool SetFeature(byte[] report);

        /// <summary>Writes an output report straight to the device.</summary>
        bool Write(byte[] report);

        /// <summary>The same through the HID driver, for a collection that refuses <see cref="Write"/>.</summary>
        bool SetOutputReport(byte[] report);
    }

    internal sealed class HidPort : IHidPort
    {
        private const uint GenericRead = 0x80000000;
        private const uint GenericWrite = 0x40000000;
        private const uint ShareReadWrite = 0x3;
        private const uint OpenExisting = 3;
        private const uint IoctlHidSetOutputReport = 0x000B0195;
        private const uint PresentInterfaces = 0x12; // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
        private const int HidpStatusSuccess = 0x110000;

        private readonly SafeFileHandle _handle;

        private HidPort(SafeFileHandle handle) => _handle = handle;

        /// <summary>Null when Windows does not give access.</summary>
        public static HidPort? Open(string path) =>
            OpenHandle(path, GenericRead | GenericWrite, GenericWrite, GenericRead) is { } handle ? new HidPort(handle) : null;

        public bool SetFeature(byte[] report) => HidD_SetFeature(_handle, report, report.Length);

        public bool Write(byte[] report) => WriteFile(_handle, report, (uint)report.Length, out _, 0);

        public bool SetOutputReport(byte[] report) =>
            DeviceIoControl(_handle, IoctlHidSetOutputReport, report, (uint)report.Length, 0, 0, out _, 0);

        public void Dispose() => _handle.Dispose();

        /// <summary>What a collection is for, and how long its feature reports are; null when it does not say.</summary>
        public static (ushort Usage, ushort UsagePage, ushort FeatureLength)? ReadCapabilities(string path)
        {
            using SafeFileHandle? handle = OpenHandle(path, 0, GenericRead, GenericWrite);
            if (handle is null || !HidD_GetPreparsedData(handle, out nint preparsed))
                return null;

            try
            {
                return HidP_GetCaps(preparsed, out HidpCaps caps) == HidpStatusSuccess
                    ? (caps.Usage, caps.UsagePage, caps.FeatureReportByteLength)
                    : null;
            }
            finally
            {
                HidD_FreePreparsedData(preparsed);
            }
        }

        /// <summary>The paths of every HID collection present whose path holds <paramref name="mark"/>.</summary>
        public static List<string> Find(string mark)
        {
            var paths = new List<string>();
            HidD_GetHidGuid(out Guid hid);
            nint devices = SetupDiGetClassDevsW(ref hid, 0, 0, PresentInterfaces);
            if (devices is 0 or -1)
                return paths;

            try
            {
                var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(devices, 0, ref hid, i, ref data); i++)
                {
                    if (ReadPath(devices, ref data) is { } path && path.Contains(mark, StringComparison.OrdinalIgnoreCase))
                        paths.Add(path);
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(devices);
            }

            return paths;
        }

        private static string? ReadPath(nint devices, ref InterfaceData data)
        {
            const int pathOffset = 4;
            SetupDiGetDeviceInterfaceDetailW(devices, ref data, 0, 0, out uint size, 0);
            nint detail = Marshal.AllocHGlobal((int)size);
            try
            {
                Marshal.WriteInt32(detail, Environment.Is64BitProcess ? 8 : 6); // the size Windows expects of the fixed part
                return SetupDiGetDeviceInterfaceDetailW(devices, ref data, detail, size, out _, 0)
                    ? Marshal.PtrToStringUni(detail + pathOffset)
                    : null;
            }
            finally
            {
                Marshal.FreeHGlobal(detail);
            }
        }

        private static SafeFileHandle? OpenHandle(string path, params uint[] accessInOrder)
        {
            foreach (uint access in accessInOrder)
            {
                SafeFileHandle handle = CreateFileW(path, access, ShareReadWrite, 0, OpenExisting, 0, 0);
                if (!handle.IsInvalid)
                    return handle;
                handle.Dispose();
            }
            return null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData
        {
            public int Size;
            public Guid Class;
            public int Flags;
            public nint Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HidpCaps
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] report, int length);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out nint preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_FreePreparsedData(nint preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetCaps(nint preparsedData, out HidpCaps caps);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint SetupDiGetClassDevsW(ref Guid classGuid, nint enumerator, nint parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(nint devices, nint device, ref Guid classGuid, uint index, ref InterfaceData data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetailW(nint devices, ref InterfaceData data, nint detail, uint detailSize, out uint requiredSize, nint device);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(nint devices);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, uint inputSize, nint output, uint outputSize, out uint returned, nint overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle handle, byte[] buffer, uint length, out uint written, nint overlapped);
    }
}
