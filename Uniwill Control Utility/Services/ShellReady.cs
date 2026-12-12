using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Serilog;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Waits until Explorer's taskbar answers, then a little longer, before UCU touches the
    /// display stack at logon. On 5 of 13 boots (2026-12-12) Explorer hung about 2 s after
    /// the startup GPU power-saving apply (the DirectX preference, NVAPI and a PnP query)
    /// ran in the middle of Explorer's own start; boots where it did not run never hung.
    /// </summary>
    internal static class ShellReady
    {
        // Explorer keeps loading tray icons and startup apps after the taskbar first answers.
        private static readonly TimeSpan Settle = TimeSpan.FromSeconds(15);

        // How long to wait for a taskbar that does not exist yet, or does not answer.
        private const uint AnswerTimeoutMs = 60_000;
        private static readonly TimeSpan CreateTimeout = TimeSpan.FromMinutes(2);

        /// <summary>
        /// Completes once the taskbar has answered a message and <see cref="Settle"/> has passed.
        /// <paramref name="taskbarCreated"/> completes on Explorer's TaskbarCreated broadcast; it
        /// is awaited only when there is no taskbar yet. Never throws, never waits forever.
        /// </summary>
        public static async Task WaitAsync(Task taskbarCreated)
        {
            var waited = Stopwatch.StartNew();

            if (FindWindow("Shell_TrayWnd", null) == IntPtr.Zero)
                await Task.WhenAny(taskbarCreated, Task.Delay(CreateTimeout)).ConfigureAwait(false);

            bool answered = await Task.Run(TaskbarAnswers).ConfigureAwait(false);
            await Task.Delay(Settle).ConfigureAwait(false);

            // A warning on purpose: one line per start, and the default log level drops Info.
            Log.Warning("[Startup] Shell ready after {Seconds:F0} s (taskbar answered: {Answered})",
                waited.Elapsed.TotalSeconds, answered);
        }

        /// <summary>Sends the taskbar a no-op message and waits until it is processed.</summary>
        private static bool TaskbarAnswers()
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            return taskbar != IntPtr.Zero &&
                   SendMessageTimeout(taskbar, WmNull, IntPtr.Zero, IntPtr.Zero, SmtoNormal, AnswerTimeoutMs, out _) != IntPtr.Zero;
        }

        private const uint WmNull = 0x0000;
        private const uint SmtoNormal = 0x0000;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string? windowName);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeoutMs, out IntPtr result);
    }
}
