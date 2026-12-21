using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>What Adaptive Mode's game match reads from a top-level window and its process.</summary>
    internal sealed record WindowFacts(IntPtr Handle, string Title, string ClassName, string? ImagePath, string ProcessName, int ProcessId = 0);

    /// <summary>Top-level windows: the ones a game shows, read without elevation.</summary>
    internal static class TopLevelWindows
    {
        private const int GwlStyle = -16;
        private const long WsVisible = 0x10000000;
        private const uint GaRoot = 2;

        /// <summary>Every top-level window with WS_VISIBLE set (a minimized one included) and a title.</summary>
        public static List<WindowFacts> Visible()
        {
            var windows = new List<WindowFacts>();
            EnumWindows((handle, _) =>
            {
                if (IsVisibleStyle(handle) && FactsOf(handle) is { } facts)
                    windows.Add(facts);
                return true;
            }, IntPtr.Zero);
            return windows;
        }

        public static bool IsTopLevel(IntPtr handle) => GetAncestor(handle, GaRoot) == handle;

        /// <summary>The window's title, class and process, or null for an untitled or vanished window.</summary>
        public static WindowFacts? FactsOf(IntPtr handle)
        {
            string title = TextOf(handle);
            if (title.Length == 0 || GetWindowThreadProcessId(handle, out int processId) == 0)
                return null;

            string? imagePath = ProcessImage.PathOf(processId);
            return new WindowFacts(handle, title, ClassOf(handle), imagePath, ProcessNameOf(processId, imagePath), processId);
        }

        // A minimized window is still "visible" (WS_VISIBLE stays set); IsWindowVisible
        // would drop it, so read the style bit.
        private static bool IsVisibleStyle(IntPtr handle) => (GetWindowLongPtr(handle, GwlStyle).ToInt64() & WsVisible) != 0;

        private static string TextOf(IntPtr handle)
        {
            int length = GetWindowTextLength(handle);
            if (length == 0)
                return string.Empty;

            var text = new StringBuilder(length + 1);
            _ = GetWindowText(handle, text, text.Capacity);
            return text.ToString().Trim();
        }

        private static string ClassOf(IntPtr handle)
        {
            var name = new StringBuilder(256);
            _ = GetClassName(handle, name, name.Capacity);
            return name.ToString();
        }

        private static string ProcessNameOf(int processId, string? imagePath)
        {
            if (imagePath is not null)
                return Path.GetFileNameWithoutExtension(imagePath);

            try
            {
                using var process = Process.GetProcessById(processId);
                return process.ProcessName;
            }
            catch (ArgumentException)
            {
                return string.Empty; // exited meanwhile
            }
        }

        private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr handle, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr handle);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr handle, StringBuilder className, int maxCount);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr handle, int index);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr handle, out int processId);
    }
}
