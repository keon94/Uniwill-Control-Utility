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
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan WellAfterSettle = TimeSpan.FromMilliseconds(400);

    [Fact]
    public async Task AttachingTheCooler_ReappliesOnce_AfterTheLinkSettles()
    {
        var cooler = new FakeCooler();
        var requests = new List<PresetIntentSource>();
        using var reapplier = Start(cooler, requests, lastApplied: CoolingVariant.Air);

        cooler.Set(true);
        cooler.Set(false);
        cooler.Set(true);
        await Task.Delay(WellAfterSettle);

        Assert.Equal(new[] { PresetIntentSource.CoolerChanged }, requests);
    }

    [Fact]
    public async Task ALinkThatComesBack_ToTheAppliedHalf_ReappliesNothing()
    {
        var cooler = new FakeCooler { IsAttached = true };
        var requests = new List<PresetIntentSource>();
        using var reapplier = Start(cooler, requests, lastApplied: CoolingVariant.Water);

        cooler.Set(false);
        cooler.Set(true);
        await Task.Delay(WellAfterSettle);

        Assert.Empty(requests);
    }

    /// <summary>The cooler connected during startup, before this service listened, after the restore applied Air.</summary>
    [Fact]
    public async Task ACoolerAttachedBeforeStart_StillReappliesOnce()
    {
        var cooler = new FakeCooler { IsAttached = true };
        var requests = new List<PresetIntentSource>();
        using var reapplier = Start(cooler, requests, lastApplied: CoolingVariant.Air);

        await Task.Delay(WellAfterSettle);

        Assert.Equal(new[] { PresetIntentSource.CoolerChanged }, requests);
    }

    private static PresetReapplier Start(FakeCooler cooler, List<PresetIntentSource> requests, CoolingVariant lastApplied)
    {
        var reapplier = new PresetReapplier(
            new[] { cooler },
            source => { lock (requests) requests.Add(source); return Task.CompletedTask; },
            () => lastApplied,
            Settle);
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
