using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Interop;

namespace OpenChassis.Services
{
    /// <summary>
    /// Raises <see cref="TaskbarCreated"/> when Explorer starts again after a crash or a
    /// restart. A new Explorer has an empty notification area: every app must add its icon
    /// again, and WPF-UI's tray icon (4.3) does not, so OpenChassis running tray-only (a guardian
    /// relaunch) was left with no window and no icon (field, 2026-12-10).
    ///
    /// Explorer broadcasts the registered "TaskbarCreated" message to top-level windows, so
    /// this keeps one of its own: hidden, never shown. An elevated OpenChassis would not receive the
    /// broadcast from the unelevated Explorer, so the message is let through the filter.
    /// </summary>
    internal sealed class TaskbarRestartWatcher : IDisposable
    {
        private const uint MsgFltAllow = 1;

        // A plain overlapped window without WS_VISIBLE, and a tool window: never shown, never
        // on the taskbar or in Alt+Tab, and not the process's main window. HwndSourceParameters
        // defaults to a visible captioned window, which Process.MainWindowHandle then picks.
        private const int WsOverlapped = 0;
        private const int WsExToolWindow = 0x80;

        private static readonly uint TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

        private readonly HwndSource _window;

        public TaskbarRestartWatcher()
        {
            _window = new HwndSource(new HwndSourceParameters("OpenChassis taskbar watcher")
            {
                Width = 0,
                Height = 0,
                WindowStyle = WsOverlapped,
                ExtendedWindowStyle = WsExToolWindow,
            });
            _window.AddHook(WndProc);
            ChangeWindowMessageFilterEx(_window.Handle, TaskbarCreatedMessage, MsgFltAllow, IntPtr.Zero);
        }

        /// <summary>Explorer started again; raised on the dispatcher thread that created the watcher.</summary>
        public event EventHandler? TaskbarCreated;

        /// <summary>Completes on the next TaskbarCreated broadcast.</summary>
        public Task NextTaskbarCreatedAsync()
        {
            var created = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler? handler = null;
            handler = (_, _) =>
            {
                TaskbarCreated -= handler;
                created.TrySetResult();
            };
            TaskbarCreated += handler;
            return created.Task;
        }

        public void Dispose()
        {
            _window.RemoveHook(WndProc);
            _window.Dispose();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (TaskbarCreatedMessage != 0 && (uint)msg == TaskbarCreatedMessage)
                TaskbarCreated?.Invoke(this, EventArgs.Empty);

            return IntPtr.Zero;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string message);

        [DllImport("user32.dll")]
        private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr changeInfo);
    }
}
