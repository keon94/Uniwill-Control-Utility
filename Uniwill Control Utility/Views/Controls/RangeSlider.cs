using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>
/// One track with two thumbs: the low one sets <see cref="Lower"/>, the high one
/// <see cref="Upper"/>. Values snap to <see cref="Step"/>. The low thumb never passes
/// <see cref="LowerCeiling"/>, which a tick on the track marks. Arrow keys move a focused
/// thumb; a click on the track moves the nearer one.
/// </summary>
public sealed class RangeSlider : Control
{
    private const double ThumbSize = 18;
    private const double TrackHeight = 4;

    private readonly Canvas _canvas = new() { Background = Brushes.Transparent, Height = ThumbSize + 4, ClipToBounds = false };
    private readonly Rectangle _track = Bar("ControlStrongFillColorDefaultBrush");
    private readonly Rectangle _range = Bar("AccentFillColorDefaultBrush");
    private readonly Rectangle _ceilingTick = new() { Width = 2, Height = ThumbSize - 4 };
    private readonly Thumb _low = RoundThumb();
    private readonly Thumb _high = RoundThumb();

    // Where a drag has got to, unsnapped, so slow drags still move.
    private double _dragValue;

    public RangeSlider()
    {
        Focusable = false;
        _ceilingTick.SetResourceReference(Shape.FillProperty, "TextFillColorTertiaryBrush");
        _canvas.Children.Add(_track);
        _canvas.Children.Add(_range);
        _canvas.Children.Add(_ceilingTick);
        _canvas.Children.Add(_low);
        _canvas.Children.Add(_high);
        AddVisualChild(_canvas);

        foreach (Thumb thumb in new[] { _low, _high })
        {
            thumb.DragStarted += (_, _) => _dragValue = ValueOf(thumb);
            thumb.DragDelta += (_, e) => Drag(thumb, e.HorizontalChange);
            thumb.KeyDown += (_, e) => OnKey(thumb, e);
        }

        _canvas.MouseLeftButtonDown += Track_MouseLeftButtonDown;
        _canvas.SizeChanged += (_, _) => Layout();
    }

    public double Minimum { get; private set; }
    public double Maximum { get; private set; } = 1;
    public double Step { get; private set; } = 1;
    public double LowerCeiling { get; private set; } = 1;
    public double Lower { get; private set; }
    public double Upper { get; private set; } = 1;

    /// <summary>Raised when either value changes, by the user or by <see cref="SetValues"/>.</summary>
    public event EventHandler? ValueChanged;

    /// <summary>Sets the span and the low thumb's ceiling, and moves both thumbs inside them.</summary>
    public void Configure(double minimum, double maximum, double lowerCeiling, double step)
    {
        Minimum = minimum;
        Maximum = Math.Max(minimum + step, maximum);
        Step = step;
        LowerCeiling = Math.Clamp(lowerCeiling, Minimum, Maximum);
        SetValues(Lower, Upper);
    }

    public void SetValues(double lower, double upper)
    {
        double newUpper = Math.Clamp(Snap(upper), Minimum, Maximum);
        double newLower = Math.Clamp(Snap(lower), Minimum, Math.Min(LowerCeiling, newUpper));
        if (newLower == Lower && newUpper == Upper)
        {
            Layout();
            return;
        }

        Lower = newLower;
        Upper = newUpper;
        Layout();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _canvas;

    protected override Size MeasureOverride(Size constraint)
    {
        _canvas.Measure(constraint);
        return new Size(double.IsInfinity(constraint.Width) ? 160 : constraint.Width, _canvas.Height);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _canvas.Arrange(new Rect(arrangeBounds));
        return arrangeBounds;
    }

    private double Usable => Math.Max(1, _canvas.ActualWidth - ThumbSize);

    private double XOf(double value) => (value - Minimum) / (Maximum - Minimum) * Usable;

    private double ValueOf(Thumb thumb) => thumb == _low ? Lower : Upper;

    private double Snap(double value) => Minimum + Math.Round((value - Minimum) / Step) * Step;

    private void Move(Thumb thumb, double value)
    {
        if (thumb == _low)
            SetValues(value, Upper);
        else
            SetValues(Lower, value);
    }

    private void Drag(Thumb thumb, double pixels)
    {
        _dragValue += pixels / Usable * (Maximum - Minimum);
        Move(thumb, _dragValue);
    }

    private void OnKey(Thumb thumb, KeyEventArgs e)
    {
        double? to = e.Key switch
        {
            Key.Left or Key.Down => ValueOf(thumb) - Step,
            Key.Right or Key.Up => ValueOf(thumb) + Step,
            Key.Home => Minimum,
            Key.End => Maximum,
            _ => null,
        };
        if (to is not { } value)
            return;

        Move(thumb, value);
        e.Handled = true;
    }

    private void Track_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Thumb || e.OriginalSource is DependencyObject d && (_low.IsAncestorOf(d) || _high.IsAncestorOf(d)))
            return;

        double value = Minimum + (e.GetPosition(_canvas).X - ThumbSize / 2) / Usable * (Maximum - Minimum);
        Thumb nearer = Math.Abs(value - Lower) <= Math.Abs(value - Upper) && value <= LowerCeiling ? _low : _high;
        Move(nearer, value);
        nearer.Focus();
        e.Handled = true;
    }

    private void Layout()
    {
        double middle = _canvas.Height / 2;
        _track.Width = Usable;
        Canvas.SetLeft(_track, ThumbSize / 2);
        Canvas.SetTop(_track, middle - TrackHeight / 2);

        _range.Width = Math.Max(0, XOf(Upper) - XOf(Lower));
        Canvas.SetLeft(_range, ThumbSize / 2 + XOf(Lower));
        Canvas.SetTop(_range, middle - TrackHeight / 2);

        bool ceilingInside = LowerCeiling < Maximum;
        _ceilingTick.Visibility = ceilingInside ? Visibility.Visible : Visibility.Collapsed;
        Canvas.SetLeft(_ceilingTick, ThumbSize / 2 + XOf(LowerCeiling) - 1);
        Canvas.SetTop(_ceilingTick, middle - _ceilingTick.Height / 2);

        Canvas.SetLeft(_low, XOf(Lower));
        Canvas.SetTop(_low, middle - ThumbSize / 2);
        Canvas.SetLeft(_high, XOf(Upper));
        Canvas.SetTop(_high, middle - ThumbSize / 2);
    }

    private static Rectangle Bar(string brush)
    {
        var bar = new Rectangle { Height = TrackHeight, RadiusX = TrackHeight / 2, RadiusY = TrackHeight / 2, IsHitTestVisible = false };
        bar.SetResourceReference(Shape.FillProperty, brush);
        return bar;
    }

    /// <summary>A round thumb in the accent color, like the theme's slider thumb.</summary>
    private static Thumb RoundThumb()
    {
        var ellipse = new FrameworkElementFactory(typeof(Ellipse));
        ellipse.SetResourceReference(Shape.FillProperty, "AccentFillColorDefaultBrush");
        ellipse.SetResourceReference(Shape.StrokeProperty, "ControlSolidFillColorDefaultBrush");
        ellipse.SetValue(Shape.StrokeThicknessProperty, 3.0);

        return new Thumb
        {
            Width = ThumbSize,
            Height = ThumbSize,
            Focusable = true,
            Cursor = Cursors.Hand,
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = ellipse },
        };
    }
}
