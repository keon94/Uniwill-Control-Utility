using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Tells when a process exits. Process.Exited opens the process with full access, which
    /// Windows refuses for one running as administrator while UCU does not; waiting for it
    /// needs only SYNCHRONIZE, which Windows grants.
    /// </summary>
    internal sealed class ProcessExitWatch : IDisposable
    {
        private const uint Synchronize = 0x00100000;

        private readonly ManualResetEvent _process;
        private readonly RegisteredWaitHandle _wait;

        private ProcessExitWatch(SafeWaitHandle process, Action exited)
        {
            _process = new ManualResetEvent(false);
            _process.SafeWaitHandle.Dispose();
            _process.SafeWaitHandle = process;
            _wait = ThreadPool.RegisterWaitForSingleObject(
                _process, (_, _) => exited(), null, Timeout.Infinite, executeOnlyOnce: true);
        }

        /// <summary>
        /// Calls <paramref name="exited"/> once, on a thread pool thread, when the process ends.
        /// Null when it is gone already or Windows refuses (a protected process).
        /// </summary>
        public static ProcessExitWatch? Start(int processId, Action exited)
        {
            var process = new SafeWaitHandle(OpenProcess(Synchronize, false, processId), ownsHandle: true);
            if (!process.IsInvalid)
                return new ProcessExitWatch(process, exited);

            process.Dispose();
            return null;
        }

        public void Dispose()
        {
            _wait.Unregister(null);
            _process.Dispose();
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);
    }
}
