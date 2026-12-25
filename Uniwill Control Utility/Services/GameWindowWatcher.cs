using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Tells Adaptive Mode when to look for the running game, instead of a timer scan. It
    /// hooks window events (no elevation needed), and raises <see cref="Changed"/> when a
    /// game's top-level window appears or takes a matching title, or a game window it saw
    /// closes or hides. Every other window event costs one process lookup and is dropped.
    /// A game shows a window, so its start and exit both arrive this way.
    ///
    /// Must be started on a thread with a message loop (the UI thread): the hook delivers
    /// its events there.
    /// </summary>
    internal sealed class GameWindowWatcher : IDisposable
    {
        private const uint EventObjectDestroy = 0x8001;
        private const uint EventObjectHide = 0x8003;
        private const uint EventObjectNameChange = 0x800C;
        private const uint WinEventOutOfContext = 0x0000;
        private const uint WinEventSkipOwnProcess = 0x0002;
        private const int ObjIdWindow = 0;
        private const int ChildIdSelf = 0;

        private readonly Func<WindowFacts, bool> _isGameWindow;
        private readonly HashSet<IntPtr> _gameWindows = new();
        private readonly DispatcherTimer _settle;
        private readonly DispatcherTimer _recheck;
        private readonly WinEventProc _onWinEvent;
        private readonly List<IntPtr> _hooks = new();

        /// <summary>Raised on the UI thread, once per burst of window events.</summary>
        public event EventHandler? Changed;

        /// <param name="isGameWindow">Whether a window belongs to a configured game.</param>
        /// <param name="settle">How long a burst of events (a game opening several windows) is gathered.</param>
        public GameWindowWatcher(Func<WindowFacts, bool> isGameWindow, TimeSpan settle)
        {
            _isGameWindow = isGameWindow;
            _onWinEvent = OnWinEvent; // held: the hook calls it for as long as it is installed
            _settle = OneShot(settle);
            _recheck = OneShot(settle);
        }

        public bool IsRunning => _hooks.Count > 0;

        /// <summary>Whether <see cref="Changed"/> is still to come: a check is due, or an open game window will close.</summary>
        public bool WillRaise => _settle.IsEnabled || _recheck.IsEnabled || _gameWindows.Count > 0;

        public void Start()
        {
            if (IsRunning)
                return;

            Hook(EventObjectDestroy, EventObjectHide); // destroy, show, hide
            Hook(EventObjectNameChange, EventObjectNameChange);
            Rescan();
        }

        public void Stop()
        {
            foreach (IntPtr hook in _hooks)
                UnhookWinEvent(hook);
            _hooks.Clear();
            _gameWindows.Clear();
            _settle.Stop();
            _recheck.Stop();
        }

        /// <summary>Re-reads the open windows (the game list changed) and raises <see cref="Changed"/>.</summary>
        public void Rescan()
        {
            if (!IsRunning)
                return;

            _gameWindows.Clear();
            foreach (WindowFacts window in TopLevelWindows.Visible())
            {
                if (_isGameWindow(window))
                    _gameWindows.Add(window.Handle);
            }
            RaiseSoon();
        }

        /// <summary>Raises <see cref="Changed"/> once more after <paramref name="delay"/>, events or not.</summary>
        public void CheckAgainIn(TimeSpan delay)
        {
            _recheck.Stop();
            _recheck.Interval = delay;
            _recheck.Start();
        }

        public void Dispose() => Stop();

        private void OnWinEvent(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (objectId != ObjIdWindow || childId != ChildIdSelf || window == IntPtr.Zero)
                return;

            if (eventType is EventObjectDestroy or EventObjectHide)
            {
                if (_gameWindows.Remove(window))
                    RaiseSoon();
                return;
            }

            if (_gameWindows.Contains(window) || IsNewGameWindow(window))
            {
                _gameWindows.Add(window);
                RaiseSoon();
            }
        }

        private bool IsNewGameWindow(IntPtr window) =>
            TopLevelWindows.IsTopLevel(window) && TopLevelWindows.FactsOf(window) is { } facts && _isGameWindow(facts);

        private void RaiseSoon()
        {
            _settle.Stop();
            _settle.Start();
        }

        private DispatcherTimer OneShot(TimeSpan interval)
        {
            var timer = new DispatcherTimer { Interval = interval };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Changed?.Invoke(this, EventArgs.Empty);
            };
            return timer;
        }

        private void Hook(uint first, uint last)
        {
            IntPtr hook = SetWinEventHook(first, last, IntPtr.Zero, _onWinEvent, 0, 0, WinEventOutOfContext | WinEventSkipOwnProcess);
            if (hook != IntPtr.Zero)
                _hooks.Add(hook);
            else
                Scripts.Misc.DiagnosticLogger.LogWarning($"[Adaptive] window event hook 0x{first:X}-0x{last:X} could not be installed");
        }

        private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc callback, uint processId, uint threadId, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWinEvent(IntPtr hook);
    }
}
