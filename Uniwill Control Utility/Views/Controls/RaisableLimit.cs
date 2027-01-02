using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Uniwill_Control_Utility.Properties;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>
/// A CPU limit with its value beside it. While CPU Throttling Prevention is on, the track has a
/// second thumb: how far the limit may be raised for a while. Off, it is a plain slider, and a
/// maximum set earlier is kept.
/// </summary>
public sealed class RaisableLimit : StackPanel
{
    private const double Step = 1; // the limits are whole watts and degrees

    private readonly TextBlock _label = new() { Width = 92, Margin = new Thickness(0, 0, 8, 0), TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _single = new() { Width = 140, TickFrequency = Step, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly RangeSlider _both = new() { Width = 140, VerticalAlignment = VerticalAlignment.Center };
    private double _ceiling;
    private bool _showing;

    public RaisableLimit()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_label);
        Children.Add(_single);
        Children.Add(_both);

        _single.TouchDown += (_, e) => e.Handled = true; // or the page scrolls instead
        _single.ValueChanged += (_, _) => TakeEdit(_single.Value, _ceiling);
        _both.ValueChanged += (_, _) => TakeEdit(_both.Lower, _both.Upper);
        Loaded += (_, _) => Show(Limit, _ceiling); // the setting may have changed meanwhile
    }

    public double Minimum { get; set; }
    public double Maximum { get; set; }
    public string Unit { get; set; } = "";

    /// <summary>The limit itself.</summary>
    public double Limit { get; private set; }

    /// <summary>How far it may be raised; 0 when not above the limit.</summary>
    public double Ceiling => _ceiling > Limit ? _ceiling : 0;

    /// <summary>The highest value that can come into force as things stand.</summary>
    public double Highest => IsRaisable ? Math.Max(Limit, _ceiling) : Limit;

    /// <summary>Raised when the user moves a thumb.</summary>
    public event EventHandler? Edited;

    public static bool IsRaisable => Settings.Default.CpuThrottlingPrevention;

    /// <summary>Shows values without raising <see cref="Edited"/>.</summary>
    public void Show(double limit, double ceiling)
    {
        (Limit, _ceiling) = (limit, ceiling);
        _showing = true;
        try
        {
            (_single.Minimum, _single.Maximum) = (Minimum, Maximum);
            _both.Configure(Minimum, Maximum, Maximum, Step);
            _single.Value = limit;
            _both.SetValues(limit, Math.Max(limit, ceiling));
        }
        finally
        {
            _showing = false;
        }

        _single.Visibility = IsRaisable ? Visibility.Collapsed : Visibility.Visible;
        _both.Visibility = IsRaisable ? Visibility.Visible : Visibility.Collapsed;
        ShowLabel();
    }

    private void TakeEdit(double limit, double ceiling)
    {
        if (_showing)
            return;

        (Limit, _ceiling) = (limit, ceiling);
        ShowLabel();
        Edited?.Invoke(this, EventArgs.Empty);
    }

    private void ShowLabel() => _label.Text = Highest > Limit ? $"{Limit:F0}–{Highest:F0} {Unit}" : $"{Limit:F0} {Unit}";
}
