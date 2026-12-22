using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// An Override switch in Adaptive Mode: off, the section shows the base preset and the game keeps
/// what it has; on, it starts from the base preset, or from the game's own values when it has some.
/// </summary>
public sealed class OverridePartTests
{
    private readonly BaseHalves _base = new(
        new CustomPreset { CpuSustained = 90 }, new CustomPreset { CpuSustained = 110 }, PresetCategory.Turbo);

    // Stands in for the section's editor: one number, as its control would show it.
    private double _control;

    [Fact]
    public void Off_ShowsTheBasePreset_AndWritesNothingToTheGame() => OnSta(() =>
    {
        var (part, game) = Section(savedOn: false, own: 60);

        Assert.Equal(90, _control);
        part.ShowVariant(CoolingVariant.Water);
        Assert.Equal(110, _control);

        part.WriteShownHalf();
        Assert.Equal((60, 60), (game.TuningAir.CpuSustained, game.TuningWater.CpuSustained));
    });

    [Fact]
    public void SwitchedOn_StartsBothHalvesFromTheBasePreset_AndKeepsAnEditOverOffAndOn() => OnSta(() =>
    {
        var (part, game) = Section(savedOn: false, own: 60);

        Turn(part, on: true);
        Assert.Equal((90, 110), (game.TuningAir.CpuSustained, game.TuningWater.CpuSustained));

        _control = 75;
        Turn(part, on: false);
        Assert.Equal(90, _control);
        Assert.Equal((90, 110), (_base.Air.CpuSustained, _base.Water.CpuSustained));

        Turn(part, on: true);
        Assert.Equal((75, 75), (_control, game.TuningAir.CpuSustained));
    });

    [Fact]
    public void SavedOn_ShowsTheGamesOwnValues() => OnSta(() =>
    {
        Section(savedOn: true, own: 60);
        Assert.Equal(60, _control);
    });

    private (HalfOverridePart Part, AdaptivePreset Game) Section(bool savedOn, double own)
    {
        var editor = new HalfEditor((half, _) => _control = half.CpuSustained, half => half.CpuSustained = _control);
        var part = new HalfOverridePart(new ToggleButton { IsChecked = savedOn }, new Border().EnableOrGrey,
            game => game.CpuTuningEnabled, editor, () => _base);

        var saved = new AdaptivePreset
        {
            CpuTuningEnabled = savedOn,
            TuningAir = new CustomPreset { CpuSustained = own },
            TuningWater = new CustomPreset { CpuSustained = own },
        };
        part.Begin(saved);
        part.Load(saved.TuningAir, saved.TuningWater, CoolingVariant.Air, _base.Category);
        return (part, saved);
    }

    private static void Turn(OverridePart part, bool on)
    {
        part.Switch.IsChecked = on;
        part.FollowSwitch();
    }

    private static void OnSta(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
