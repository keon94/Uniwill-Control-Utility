using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>Whose curves a <see cref="CurveRow"/> lists.</summary>
public enum CurveKind
{
    /// <summary>The Fan Control page's curves for one cooling, run on both fans.</summary>
    Fan,

    /// <summary>The Hydro UI page's curves, run on the liquid cooler in Smart Mode.</summary>
    Cooling,
}

/// <summary>
/// One named curve as a preset or a game picks it, from the lists its page keeps (read again
/// on each show, as the page may have changed them). With the switch, off names none and the
/// page's own choice runs; without it, a name gone shows the curve the page runs.
/// </summary>
public partial class CurveRow : UserControl
{
    private CoolingVariant _cooling;
    private bool _shown;
    private bool _loading;

    public CurveRow()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true && _shown) Show(Selected, _cooling); };

        // The row may hold the old name, unsaved or not, while the curve is renamed on its page.
        PresetCurves.FanCurveRenamed += (cooling, from, to) =>
        {
            if (Kind == CurveKind.Fan && cooling == _cooling)
                Rename(from, to);
        };
        PresetCurves.CoolingCurveRenamed += (from, to) =>
        {
            if (Kind == CurveKind.Cooling)
                Rename(from, to);
        };
    }

    /// <summary>Raised when the user changes the switch or the curve.</summary>
    public event EventHandler? Edited;

    public CurveKind Kind { get; set; }

    public string Title
    {
        get => tbTitle.Text;
        set => tbTitle.Text = value;
    }

    public string Caption
    {
        get => tbCaption.Text;
        set => tbCaption.Text = value;
    }

    /// <summary>Whether the row can name none (a preset's choice), or always names one (a game's card).</summary>
    public bool HasSwitch
    {
        get => Use.Visibility == Visibility.Visible;
        set
        {
            Use.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            ShowPicker();
        }
    }

    /// <summary>The curve chosen; null with the switch off.</summary>
    public string? Selected => HasSwitch && Use.IsChecked != true ? null : Picker.Selected;

    /// <summary>
    /// Shows its page's curves for <paramref name="cooling"/>, <paramref name="name"/> chosen.
    /// False, showing nothing, when there are none to pick: no liquid cooler for a cooling curve.
    /// </summary>
    public bool Show(string? name, CoolingVariant cooling)
    {
        _cooling = cooling;
        if (Curves(cooling) is not { } curves)
            return false;

        bool named = curves.Defaults.Contains(name) || curves.Customs.Contains(name);
        _loading = true;
        Use.IsChecked = named;
        Picker.Show(curves.Defaults, curves.Customs, named ? name : curves.PageRuns);
        ShowPicker();
        _loading = false;
        _shown = true;
        return true;
    }

    private (string[] Defaults, string[] Customs, string? PageRuns)? Curves(CoolingVariant cooling)
    {
        if (Kind == CurveKind.Fan)
        {
            FanControlSettings fans = FanControlSettingsService.Load(cooling);
            return (EcFanCurve.DefaultNames.ToArray(), fans.CustomCurves.Select(c => c.Name).ToArray(), fans.UnifiedPreset);
        }

        if (App.GetService<HydroUIService>()?.GetSettings() is not { } pump)
            return null;
        return (new[] { WaterCoolerSettings.DefaultCurveProfile },
                pump.SmartModeCurveProfiles.Select(p => p.Name).ToArray(),
                pump.SmartModeCurveProfile);
    }

    private void Rename(string from, string to)
    {
        if (_shown)
            Show(Selected == from ? to : Selected, _cooling);
    }

    /// <summary>Off, the hidden picker waits on the curve its page runs: the first choice once switched on.</summary>
    private void ShowPicker() =>
        Picker.Visibility = !HasSwitch || Use.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private void Use_Toggled(object sender, RoutedEventArgs e)
    {
        ShowPicker();
        RaiseEdited();
    }

    private void Picker_Selected(object? sender, string name) => RaiseEdited();

    private void RaiseEdited()
    {
        if (!_loading)
            Edited?.Invoke(this, EventArgs.Empty);
    }
}
