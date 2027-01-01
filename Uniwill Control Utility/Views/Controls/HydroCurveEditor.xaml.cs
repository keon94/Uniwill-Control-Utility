using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using UCU.Platform.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Services.Hydro;
using Wpf.Ui.Appearance;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// Editor for the water cooler's Smart Mode curve. Each grid temperature has a fan dot
    /// (0–100 %, left axis) and a pump square (Off / 7 / 8 / 11 V, right axis). The fan is drawn
    /// as a line, as it is interpolated between points; the pump as a staircase, as each
    /// voltage holds until the next point. Both are kept non-decreasing while dragging.
    /// </summary>
    public partial class HydroCurveEditor : UserControl
    {
        private const double HandleSize = 16;
        private const double HandleHalf = HandleSize / 2;
        private const int FanGridStepPercent = 20;

        private static readonly Brush FallbackBrush = new SolidColorBrush(Colors.Gray) { Opacity = 0.4 };

        private readonly int[] _temperatures = HydroSmartCurve.GridTemperatures().ToArray();
        private readonly List<Slider> _fanHandles = new();
        private readonly List<Slider> _pumpHandles = new();
        private bool _settingCurve;
        private bool _isReadOnly;

        /// <summary>Raised when the user changes a fan or pump point.</summary>
        public event EventHandler? CurveChanged;

        /// <summary>When true the curve is shown dimmed and its points cannot be moved.</summary>
        public bool IsReadOnly
        {
            set
            {
                _isReadOnly = value;
                foreach (var handle in _fanHandles.Concat(_pumpHandles))
                {
                    handle.Focusable = !value;
                    handle.Opacity = value ? 0.5 : 1;
                }
            }
        }

        public HydroCurveEditor()
        {
            InitializeComponent();
            BuildColumns();

            FanLegend.Text = LocalizationService.Get("Fan");
            PumpLegend.Text = LocalizationService.Get("Pump");

            SizeChanged += (_, _) => Redraw();
            Loaded += (_, _) => { ApplicationThemeManager.Changed += OnThemeChanged; Redraw(); };
            Unloaded += (_, _) => ApplicationThemeManager.Changed -= OnThemeChanged;
        }

        private static int PumpRungCount => HydroSmartCurve.PumpLadder.Count;

        public void SetCurve(IReadOnlyList<HydroCurvePoint> curve)
        {
            _settingCurve = true;
            try
            {
                for (int i = 0; i < _temperatures.Length; i++)
                {
                    var target = HydroSmartCurve.Evaluate(curve, _temperatures[i]);
                    _fanHandles[i].Value = target.FanPercent;
                    _pumpHandles[i].Value = HydroSmartCurve.RungOf(target.Pump);
                }
            }
            finally
            {
                _settingCurve = false;
            }
            Redraw();
        }

        public List<HydroCurvePoint> GetCurve() =>
            _temperatures
                .Select((t, i) => new HydroCurvePoint(t, (int)_fanHandles[i].Value, PumpAt(_pumpHandles[i])))
                .ToList();

        /* ------------------------------------------------------------------ */
        /*  Layout                                                             */
        /* ------------------------------------------------------------------ */

        private void BuildColumns()
        {
            for (int i = 0; i < _temperatures.Length; i++)
            {
                HandleColumns.ColumnDefinitions.Add(new ColumnDefinition());
                TemperatureAxis.ColumnDefinitions.Add(new ColumnDefinition());

                _fanHandles.Add(AddHandle("FanHandleStyle", i));
                var pump = AddHandle("PumpHandleStyle", i);
                pump.Maximum = PumpRungCount - 1;
                _pumpHandles.Add(pump);

                var label = new TextBlock
                {
                    Text = $"{_temperatures[i]}°",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Style = (Style)FindResource("AxisLabelStyle"),
                };
                Grid.SetColumn(label, i);
                TemperatureAxis.Children.Add(label);
            }
        }

        private Slider AddHandle(string styleKey, int column)
        {
            var handle = new Slider { Style = (Style)FindResource(styleKey), ToolTip = new ToolTip() };
            handle.ValueChanged += Handle_ValueChanged;
            handle.PreviewMouseDown += (_, e) => e.Handled = _isReadOnly;
            Grid.SetColumn(handle, column);
            HandleColumns.Children.Add(handle);
            UpdateToolTip(handle);
            return handle;
        }

        /* ------------------------------------------------------------------ */
        /*  Editing                                                            */
        /* ------------------------------------------------------------------ */

        private void Handle_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (sender is not Slider handle)
                return;

            UpdateToolTip(handle);
            if (_settingCurve || !IsBeingDragged(handle))
                return;

            KeepNonDecreasing(_fanHandles.Contains(handle) ? _fanHandles : _pumpHandles, handle);
            Redraw();
            CurveChanged?.Invoke(this, EventArgs.Empty);
        }

        private static bool IsBeingDragged(Slider handle) =>
            handle.IsMouseCaptureWithin || handle.IsKeyboardFocusWithin;

        /// <summary>Raising a point raises the points after it; lowering it lowers the points before it.</summary>
        private static void KeepNonDecreasing(List<Slider> handles, Slider moved)
        {
            int index = handles.IndexOf(moved);
            for (int i = 0; i < handles.Count; i++)
            {
                if (i < index && handles[i].Value > moved.Value) handles[i].Value = moved.Value;
                if (i > index && handles[i].Value < moved.Value) handles[i].Value = moved.Value;
            }
        }

        private void UpdateToolTip(Slider handle)
        {
            int column = Grid.GetColumn(handle);
            string value = _pumpHandles.Contains(handle) ? PumpLabel(PumpAt(handle)) : $"{handle.Value:0} %";
            ((ToolTip)handle.ToolTip).Content = $"{_temperatures[column]} °C  ·  {value}";
        }

        private void GraphArea_MouseLeave(object sender, MouseEventArgs e)
        {
            foreach (var handle in _fanHandles.Concat(_pumpHandles))
                ((ToolTip)handle.ToolTip).IsOpen = false;
        }

        /* ------------------------------------------------------------------ */
        /*  Drawing                                                            */
        /* ------------------------------------------------------------------ */

        private void OnThemeChanged(ApplicationTheme theme, Color accent) => Redraw();

        private void Redraw()
        {
            double height = Plot.ActualHeight;
            if (height <= HandleSize || Plot.ActualWidth <= 0 || _fanHandles.Any(h => h.ActualWidth <= 0))
                return;

            Plot.Children.Clear();
            DrawGuides(height);
            DrawFanCurve(height);
            DrawPumpStaircase(height);
            DrawAxisLabels(height);
        }

        private void DrawGuides(double height)
        {
            var guide = FindBrush("DividerStrokeColorDefaultBrush");
            foreach (var handle in _fanHandles)
            {
                double x = CenterX(handle);
                Plot.Children.Add(new Line { X1 = x, X2 = x, Y1 = HandleHalf, Y2 = height - HandleHalf, Stroke = guide, StrokeThickness = 1, Opacity = 0.6 });
            }
            for (int percent = FanGridStepPercent; percent < 100; percent += FanGridStepPercent)
            {
                double y = YFor(percent / 100.0, height);
                Plot.Children.Add(new Line { X1 = 0, X2 = Plot.ActualWidth, Y1 = y, Y2 = y, Stroke = guide, StrokeThickness = 1, Opacity = 0.35 });
            }
        }

        private void DrawFanCurve(double height)
        {
            var brush = FindBrush("AccentFillColorDefaultBrush");
            var points = _fanHandles.Select(h => new Point(CenterX(h), YFor(h.Value / 100, height))).ToList();

            var area = new List<Point> { new(points[0].X, height - 1) };
            area.AddRange(points);
            area.Add(new Point(points[^1].X, height - 1));

            Plot.Children.Add(new Polygon { Fill = brush, Opacity = 0.15, Points = new PointCollection(area) });
            Plot.Children.Add(new Polyline
            {
                Stroke = brush,
                StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round,
                Points = new PointCollection(points),
            });
        }

        private void DrawPumpStaircase(double height)
        {
            var stairs = new PointCollection();
            for (int i = 0; i < _pumpHandles.Count; i++)
            {
                double x = CenterX(_fanHandles[i]);
                double nextX = i + 1 < _fanHandles.Count ? CenterX(_fanHandles[i + 1]) : Plot.ActualWidth;
                double y = YFor(_pumpHandles[i].Value / (PumpRungCount - 1), height);
                stairs.Add(new Point(x, y));
                stairs.Add(new Point(nextX, y));
            }

            Plot.Children.Add(new Polyline
            {
                Stroke = FindBrush("SystemFillColorCautionBrush"),
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 3, 2 },
                Points = stairs,
            });
        }

        private void DrawAxisLabels(double height)
        {
            FanAxis.Children.Clear();
            for (int percent = 0; percent <= 100; percent += FanGridStepPercent)
                PlaceAxisLabel(FanAxis, $"{percent}%", YFor(percent / 100.0, height), alignRight: true);

            PumpAxis.Children.Clear();
            for (int rung = 0; rung < PumpRungCount; rung++)
                PlaceAxisLabel(PumpAxis, PumpLabel(HydroSmartCurve.PumpLadder[rung]), YFor(rung / (double)(PumpRungCount - 1), height), alignRight: false);
        }

        private void PlaceAxisLabel(Canvas axis, string text, double y, bool alignRight)
        {
            var label = new TextBlock { Text = text, Style = (Style)FindResource("AxisLabelStyle") };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetTop(label, y - label.DesiredSize.Height / 2);
            Canvas.SetLeft(label, alignRight ? axis.ActualWidth - label.DesiredSize.Width - 6 : 6);
            axis.Children.Add(label);
        }

        /// <summary>Handle centre for a 0–1 fraction; handles travel between their half-size insets.</summary>
        private static double YFor(double fraction, double height) =>
            HandleHalf + (1 - Math.Clamp(fraction, 0, 1)) * (height - HandleSize);

        private double CenterX(Slider handle) =>
            handle.TranslatePoint(new Point(handle.ActualWidth / 2, 0), Plot).X;

        private Brush FindBrush(string key) =>
            Application.Current?.TryFindResource(key) as Brush ?? TryFindResource(key) as Brush ?? FallbackBrush;

        /* ------------------------------------------------------------------ */
        /*  Pump rungs                                                         */
        /* ------------------------------------------------------------------ */

        private static PumpVoltage PumpAt(Slider handle) => HydroSmartCurve.PumpLadder[(int)Math.Round(handle.Value)];

        private static string PumpLabel(PumpVoltage pump) => pump switch
        {
            PumpVoltage.Off => LocalizationService.Get("Off"),
            PumpVoltage.V7 => "7 V",
            PumpVoltage.V8 => "8 V",
            _ => "11 V",
        };
    }
}
