using UCU.Core.Supervision;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Services.Cooling;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The preset follows the cooler: once the link settles in a state whose half differs from
/// the one last applied, the preset is re-applied once; a link that drops and comes back
/// within the settle time applies nothing.
/// </summary>
public sealed class PresetReapplierTests
{
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);

    private readonly ManualTimeProvider _clock = new(DateTimeOffset.UnixEpoch);

    [Fact]
    public void AttachingTheCooler_ReappliesOnce_AfterTheLinkSettles()
    {
        var cooler = new FakeCooler();
        var requests = new List<PresetIntentSource>();
        using var reapplier = Start(cooler, requests, lastApplied: CoolingVariant.Air);

        cooler.Set(true);
        cooler.Set(false);
        cooler.Set(true);
        Assert.Empty(requests); // still settling
        _clock.Advance(Settle);

        Assert.Equal(new[] { PresetIntentSource.CoolerChanged }, requests);
    }

    [Fact]
    public void ALinkThatComesBack_ToTheAppliedHalf_ReappliesNothing()
    {
        var cooler = new FakeCooler { IsAttached = true };
        var requests = new List<PresetIntentSource>();
        using var reapplier = Start(cooler, requests, lastApplied: CoolingVariant.Water);

        cooler.Set(false);
        cooler.Set(true);
        _clock.Advance(Settle);

        Assert.Empty(requests);
    }

    /// <summary>The cooler connected during startup, before this service listened, after the restore applied Air.</summary>
    [Fact]
    public void ACoolerAttachedBeforeStart_StillReappliesOnce()
    {
        var cooler = new FakeCooler { IsAttached = true };
        var requests = new List<PresetIntentSource>();
        using var reapplier = Start(cooler, requests, lastApplied: CoolingVariant.Air);
        Assert.False(reapplier.StartupChecked.IsCompleted);

        _clock.Advance(Settle);

        Assert.Equal(new[] { PresetIntentSource.CoolerChanged }, requests);
        Assert.True(reapplier.StartupChecked.IsCompleted);
    }

    /// <summary>The GPU startup reset waits for the check, so it must end without a re-apply too.</summary>
    [Fact]
    public void WithNothingToReapply_TheStartupCheckStillCompletes()
    {
        var requests = new List<PresetIntentSource>();
        using var reapplier = Start(new FakeCooler(), requests, lastApplied: CoolingVariant.Air);

        _clock.Advance(Settle);

        Assert.Empty(requests);
        Assert.True(reapplier.StartupChecked.IsCompleted);
    }

    private PresetReapplier Start(FakeCooler cooler, List<PresetIntentSource> requests, CoolingVariant lastApplied)
    {
        var reapplier = new PresetReapplier(
            new[] { cooler },
            source => { requests.Add(source); return Task.CompletedTask; },
            () => lastApplied,
            Settle,
            _clock);
        reapplier.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        return reapplier;
    }

    private sealed class FakeCooler : ILiquidCooler
    {
        public string Name => "test cooler";
        public bool IsAttached { get; set; }
        public event EventHandler? AttachedChanged;

        public void Set(bool attached)
        {
            IsAttached = attached;
            AttachedChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
