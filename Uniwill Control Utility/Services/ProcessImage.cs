using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The full .exe path of a running process. Process.MainModule throws for elevated and
    /// protected processes; QueryFullProcessImageName with limited-information access reads
    /// most of them.
    /// </summary>
    internal static class ProcessImage
    {
        private const uint ProcessQueryLimitedInformation = 0x1000;

        /// <summary>The image path, or null when Windows will not tell (or the process is gone).</summary>
        public static string? PathOf(int processId)
        {
            IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle == IntPtr.Zero)
                return null;

            try
            {
                var path = new StringBuilder(1024);
                int size = path.Capacity;
                return QueryFullProcessImageNameW(handle, 0, path, ref size) ? path.ToString(0, size) : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder exeName, ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
