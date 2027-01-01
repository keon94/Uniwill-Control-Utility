using System.Linq;
using System.Threading.Tasks;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>What the title bar's warning sign says about the last preset switch.</summary>
[Collection(nameof(PresetApplyReport))]
public sealed class PresetApplyReportTests
{
    [Fact]
    public async Task ALateFailure_BelongsToTheSwitchThatStartedIt()
    {
        var tunerRuns = new TaskCompletionSource();
        Task tuner = await Switch("Turbo", () => Task.Run(async () =>
        {
            await tunerRuns.Task;
            PresetApplyReport.Fail(PresetPart.Gpu, "voltage refused");
        }));
        PresetApplyReport turbo = PresetApplyReport.Latest;

        await Switch("Office", () => Task.CompletedTask);
        tunerRuns.SetResult();
        await tuner;

        Assert.Equal("voltage refused", Assert.Single(turbo.Problems).Message);
        Assert.Empty(PresetApplyReport.Latest.Problems);
    }

    [Fact]
    public async Task AGamesTuning_ClearsOnlyThePartsItWrites()
    {
        await Switch("Turbo", () =>
        {
            PresetApplyReport.Fail(PresetPart.Cpu, "busy");
            PresetApplyReport.Fail(PresetPart.Fans, "no answer");
            PresetApplyReport.Fail(PresetPart.Fans, "no answer"); // once per core, say
            return Task.CompletedTask;
        });

        await Task.Run(() => PresetApplyReport.BeginAgain(PresetPart.Cpu, PresetPart.Gpu));

        Assert.Equal(new[] { new PresetProblem(PresetPart.Fans, "no answer") }, PresetApplyReport.Latest.Problems);
    }

    [Fact]
    public async Task WorkOutsideASwitch_ReportsNothing()
    {
        await Switch("Turbo", () => Task.CompletedTask);

        PresetApplyReport.Fail(PresetPart.Lighting, "from the Keyboard page");

        Assert.Empty(PresetApplyReport.Latest.Problems);
    }

    [Fact]
    public async Task TheSign_NamesThePresetAndEachFailedPart()
    {
        await Switch("Turbo (Locked OC)", () =>
        {
            PresetApplyReport.Fail(PresetPart.Gpu, "mVolt+: voltage refused");
            return Task.CompletedTask;
        });
        PresetWarningSign.Warning? warning = PresetWarningSign.For(PresetApplyReport.Latest);

        Assert.Equal("Turbo (Locked OC): not everything was applied", warning?.Heading);
        Assert.Equal("GPU: mVolt+: voltage refused", warning?.Lines.Single());

        await Switch("Office", () => Task.CompletedTask);
        Assert.Null(PresetWarningSign.For(PresetApplyReport.Latest));
    }

    /// <summary>A switch as the applier runs it: what it starts may outlive it.</summary>
    private static async Task<Task> Switch(string preset, System.Func<Task> work)
    {
        await Task.Yield();
        PresetApplyReport.Begin(preset);
        return work();
    }
}

[CollectionDefinition(nameof(PresetApplyReport), DisableParallelization = true)]
public sealed class PresetApplyReportCollection;