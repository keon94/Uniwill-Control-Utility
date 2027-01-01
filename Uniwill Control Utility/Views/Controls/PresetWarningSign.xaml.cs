using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// The title bar's warning sign: shown while the last preset switch left something not applied
    /// (<see cref="PresetApplyReport"/>), with the errors in its tooltip.
    /// </summary>
    public partial class PresetWarningSign : UserControl
    {
        private HwndSource? _window;

        public PresetWarningSign()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += (_, _) => PresetApplyReport.LatestChanged -= OnReportChanged;

            // Only while it shows. The newest hook is asked first, and the title bar adds its own
            // once the window is drawn, so this waits for that.
            IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(HookWindow, DispatcherPriority.ContextIdle);
        }

        public sealed record Warning(string Heading, IReadOnlyList<string> Lines);

        /// <summary>What the tooltip says about a switch; null when all of it applied.</summary>
        public static Warning? For(PresetApplyReport report)
        {
            IReadOnlyList<PresetProblem> problems = report.Problems;
            return problems.Count == 0
                ? null
                : new Warning(
                    LocalizationService.Format("{0}: not everything was applied", report.PresetName),
                    problems.Select(p => $"{NameOf(p.Part)}: {p.Message}").ToArray());
        }

        private static string NameOf(PresetPart part) => LocalizationService.Get(part switch
        {
            PresetPart.Cpu => "CPU",
            PresetPart.Gpu => "GPU",
            PresetPart.Fans => "Fans",
            PresetPart.Lighting => "Lighting",
            _ => "Preset",
        });

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            PresetApplyReport.LatestChanged -= OnReportChanged; // Loaded can come twice
            PresetApplyReport.LatestChanged += OnReportChanged;
            Show();
        }

        private void OnReportChanged(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(Show, DispatcherPriority.Background);

        private void Show()
        {
            Warning? warning = For(PresetApplyReport.Latest);
            tip.DataContext = warning;
            AutomationProperties.SetName(this, warning is null ? "" : string.Join(Environment.NewLine, warning.Lines.Prepend(warning.Heading)));
            Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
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