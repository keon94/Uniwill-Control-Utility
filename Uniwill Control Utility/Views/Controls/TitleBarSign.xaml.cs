using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>A sign beside the title bar's Active Preset, with its reason in the tooltip. Hidden while it has none.</summary>
    public abstract partial class TitleBarSign : UserControl
    {
        private HwndSource? _window;

        protected TitleBarSign(string glyph, string brush)
        {
            InitializeComponent();
            icon.Glyph = glyph;
            icon.SetResourceReference(ForegroundProperty, brush);
            Loaded += OnLoaded;
            Unloaded += (_, _) => Unfollow(OnChange);

            // Only while it shows. The newest hook is asked first, and the title bar adds its own
            // once the window is drawn, so this waits for that.
            IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(HookWindow, DispatcherPriority.ContextIdle);
        }

        public sealed record Notice(string Heading, IReadOnlyList<string> Lines);

        /// <summary>What the sign has to say now; null hides it.</summary>
        protected abstract Notice? Current { get; }

        /// <summary>Subscribes to whatever changes <see cref="Current"/>. Any thread may raise it.</summary>
        protected abstract void Follow(EventHandler onChange);

        protected abstract void Unfollow(EventHandler onChange);

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Unfollow(OnChange); // Loaded can come twice
            Follow(OnChange);
            Show();
        }

        private void OnChange(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(Show, DispatcherPriority.Background);

        private void Show()
        {
            Notice? notice = Current;
            tip.DataContext = notice;
            AutomationProperties.SetName(this, notice is null ? "" : string.Join(Environment.NewLine, notice.Lines.Prepend(notice.Heading)));
            Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void HookWindow()
        {
            _window?.RemoveHook(OnWindowMessage);
            _window = IsVisible ? PresentationSource.FromVisual(this) as HwndSource : null;
            _window?.AddHook(OnWindowMessage);
        }

        /// <summary>
        /// The title bar tells Windows that all of it is for dragging the window, which keeps the
        /// mouse from everything in it. The sign takes its own spot back, for the tooltip.
        /// </summary>
        private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_NCHITTEST = 0x0084;
            const int HTCLIENT = 1;

            if (message != WM_NCHITTEST || !IsVisible)
                return IntPtr.Zero;

            int at = unchecked((int)lParam.ToInt64());
            Point mouse = PointFromScreen(new Point((short)at, (short)(at >> 16)));
            if (!new Rect(RenderSize).Contains(mouse))
                return IntPtr.Zero;

            handled = true;
            return HTCLIENT;
        }
    }
}