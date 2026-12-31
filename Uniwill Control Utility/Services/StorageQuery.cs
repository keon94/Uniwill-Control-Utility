using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>A drive's totals since boot; the times count 100 ns, QueryTime being the moment of the reading.</summary>
    internal readonly record struct DiskCounters(long BytesRead, long BytesWritten, long IdleTime, long QueryTime);

    /// <summary>The storage queries of winioctl.h that are open to every user.</summary>
    internal static class StorageQuery
    {
        private const uint IoctlStorageQueryProperty = 0x2D1400, IoctlStorageGetDeviceNumber = 0x2D1080, IoctlDiskPerformance = 0x70020;

        /// <summary>Buses of drives that come and go or exist in software only: 1394, USB, iSCSI, SD, virtual, file-backed.</summary>
        private static readonly int[] ExternalBuses = { 4, 7, 9, 12, 14, 15 };

        public static SafeFileHandle OpenDrive(int number) => Open($@"\\.\PhysicalDrive{number}");

        /// <param name="letter">"C:"</param>
        public static SafeFileHandle OpenVolume(string letter) => Open($@"\\.\{letter}");

        private static SafeFileHandle Open(string path)
        {
            const uint noAccess = 0, shareReadWrite = 3, openExisting = 3;
            return CreateFileW(path, noAccess, shareReadWrite, IntPtr.Zero, openExisting, 0, IntPtr.Zero);
        }

        /// <summary>The drive's name; null for one that is not an internal drive.</summary>
        public static string? ReadInternalModel(SafeFileHandle drive)
        {
            // STORAGE_PROPERTY_QUERY for StorageDeviceProperty (0), answered by a STORAGE_DEVICE_DESCRIPTOR.
            const int removable = 10, vendorOffset = 12, productOffset = 16, busType = 28;
            byte[] query = new byte[12], descriptor = new byte[1024];
            if (!Query(drive, IoctlStorageQueryProperty, query, descriptor) || descriptor[removable] != 0 ||
                ExternalBuses.Contains(BitConverter.ToInt32(descriptor, busType)))
                return null;

            string Text(int field)
            {
                int start = BitConverter.ToInt32(descriptor, field);
                if (start <= 0 || start >= descriptor.Length)
                    return "";
                int end = Array.IndexOf(descriptor, (byte)0, start);
                return Encoding.ASCII.GetString(descriptor, start, (end < 0 ? descriptor.Length : end) - start).Trim();
            }
            return $"{Text(vendorOffset)} {Text(productOffset)}".Trim();
        }

        /// <summary>The NVMe SMART / Health Information log; null when the drive has none.</summary>
        public static DiskHealth? ReadHealth(SafeFileHandle drive)
        {
            const int protocolSpecificProperty = 50, protocolNvme = 3, logPage = 2, healthLog = 2;
            const int request = 8, requestSize = 40;

            // STORAGE_PROPERTY_QUERY with a STORAGE_PROTOCOL_SPECIFIC_DATA; the answer keeps the
            // layout, with the log behind it.
            byte[] buffer = new byte[request + requestSize + DiskHealth.LogSize];
            void Put(int offset, int value) => BitConverter.TryWriteBytes(buffer.AsSpan(offset), value);
            Put(0, protocolSpecificProperty);
            Put(request, protocolNvme);
            Put(request + 4, logPage);
            Put(request + 8, healthLog);
            Put(request + 16, requestSize);
            Put(request + 20, DiskHealth.LogSize);

            return Query(drive, IoctlStorageQueryProperty, buffer, buffer)
                ? DiskHealth.Parse(buffer.AsSpan(request + requestSize))
                : null;
        }

        /// <summary>
        /// The number of the drive a volume is on; -1 when it is not on one. A cloud drive's letter
        /// also answers, with a number but another device type.
        /// </summary>
        public static int ReadDriveNumber(SafeFileHandle volume)
        {
            const int deviceTypeDisk = 7;
            byte[] device = new byte[12]; // STORAGE_DEVICE_NUMBER: type, number, partition
            return Query(volume, IoctlStorageGetDeviceNumber, null, device) && BitConverter.ToInt32(device, 0) == deviceTypeDisk
                ? BitConverter.ToInt32(device, 4)
                : -1;
        }

        public static DiskCounters? ReadCounters(SafeFileHandle drive)
        {
            byte[] performance = new byte[88]; // DISK_PERFORMANCE
            long At(int offset) => BitConverter.ToInt64(performance, offset);
            return Query(drive, IoctlDiskPerformance, null, performance)
                ? new DiskCounters(BytesRead: At(0), BytesWritten: At(8), IdleTime: At(32), QueryTime: At(56))
                : null;
        }

        private static bool Query(SafeFileHandle handle, uint code, byte[]? input, byte[] output) =>
            !handle.IsInvalid && DeviceIoControl(handle, code, input, input?.Length ?? 0, output, output.Length, out _, IntPtr.Zero);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
    }
}