using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>Whose profiles a <see cref="ProfileRow"/> lists.</summary>
public enum ProfileKind
{
    /// <summary>The Fan Control page's curves for one cooling, run on both fans.</summary>
    Fan,

    /// <summary>The Hydro UI page's curves, run on the liquid cooler in Smart Mode.</summary>
    Cooling,

    /// <summary>The Keyboard page's profiles.</summary>
    Keyboard,

    /// <summary>The Light Bar page's profiles.</summary>
    LightBar,
}

/// <summary>
/// One named curve or lighting profile as a preset or a game picks it, from the lists its page
/// keeps (read again on each show, as the page may have changed them). With the switch, off
/// names none; without it, a name gone shows the one the user runs.
/// </summary>
public partial class ProfileRow : UserControl
{
    private CoolingVariant _cooling;
    private bool _shown;
    private bool _loading;

    public ProfileRow()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true && _shown) Show(Selected, _cooling); };

        // The row may hold the old name, unsaved or not, while the profile is renamed on its page.
        PresetCurves.FanCurveRenamed += (cooling, from, to) =>
        {
            if (cooling == _cooling)
                Rename(ProfileKind.Fan, from, to);
        };
        PresetCurves.CoolingCurveRenamed += (from, to) => Rename(ProfileKind.Cooling, from, to);
        LightingProfiles.Keyboard.Renamed += (from, to) => Rename(ProfileKind.Keyboard, from, to);
        LightingProfiles.LightBar.Renamed += (from, to) => Rename(ProfileKind.LightBar, from, to);
    }

    /// <summary>Raised when the user changes the switch or the profile.</summary>
    public event EventHandler? Edited;

    public ProfileKind Kind { get; set; }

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

    /// <summary>The profile chosen; null with the switch off.</summary>
    public string? Selected => HasSwitch && Use.IsChecked != true ? null : Picker.Selected;

    /// <summary>
    /// Shows its page's profiles (curves are kept per <paramref name="cooling"/>), <paramref name="name"/>
    /// chosen. False, showing nothing, when there are none to pick: no liquid cooler for a cooling curve.
    /// </summary>
    public bool Show(string? name, CoolingVariant cooling = CoolingVariant.Air)
    {
        _cooling = cooling;
        if (Profiles(cooling) is not { } profiles)
            return false;

        bool named = profiles.Defaults.Contains(name) || profiles.Customs.Contains(name);
        _loading = true;
        Use.IsChecked = named;
        Picker.Show(profiles.Defaults, profiles.Customs, named ? name : profiles.UserRuns);
        ShowPicker();
        _loading = false;
        _shown = true;
        return true;
    }

    private (string[] Defaults, string[] Customs, string? UserRuns)? Profiles(CoolingVariant cooling)
    {
        switch (Kind)
        {
            case ProfileKind.Fan:
                FanControlSettings fans = FanControlSettingsService.Load(cooling);
                return (EcFanCurve.DefaultNames.ToArray(), fans.CustomCurves.Select(c => c.Name).ToArray(), fans.UnifiedPreset);

            case ProfileKind.Keyboard:
                return (Array.Empty<string>(), LightingProfiles.Keyboard.Names.ToArray(), LightingProfiles.UserKeyboard);

            case ProfileKind.LightBar:
                return (Array.Empty<string>(), LightingProfiles.LightBar.Names.ToArray(), LightingProfiles.UserLightBar);

            default:
                if (App.GetService<HydroUIService>()?.GetSettings() is not { } pump)
                    return null;
                return (new[] { WaterCoolerSettings.DefaultCurveProfile },
                        pump.SmartModeCurveProfiles.Select(p => p.Name).ToArray(),
                        pump.SmartModeCurveProfile);
        }
    }

    private void Rename(ProfileKind kind, string from, string to)
    {
        if (_shown && kind == Kind)
            Show(Selected == from ? to : Selected, _cooling);
    }

    /// <summary>Off, the hidden picker waits on the profile the user runs: the first choice once switched on.</summary>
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
