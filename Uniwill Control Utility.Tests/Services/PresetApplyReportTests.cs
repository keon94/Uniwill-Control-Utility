using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UCU.Contracts;
using UCU.Contracts.Capabilities;
using UCU.GpuTuners;
using Uniwill_Control_Utility.Scripts.GPUs.NVIDIA;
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

    /// <summary>On battery UCU may turn the dGPU off itself, and a tuner then finds no GPU.</summary>
    [Fact]
    public async Task ATunerThatFindsNoGpu_IsNoProblem_WhileTheGpuIsTurnedOff()
    {
        IDeviceCapability? before = GpuPowerSaving.Devices;
        GpuPowerSaving.Devices = DispatchProxy.Create<IDeviceCapability, GpuTurnedOff>();
        try
        {
            await await Switch("Office (Low Power)", () => GpuTuner.ReportAsync(
                ExternalGpuTuners.Find("mvolt")!, "Office (Low Power)", new GpuTunerApplyResult(GpuTunerApplyStatus.Failed, "no GPU")));
        }
        finally
        {
            GpuPowerSaving.Devices = before;
        }

        Assert.Empty(PresetApplyReport.Latest.Problems);
    }

    public class GpuTurnedOff : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            Task.FromResult<PnpDeviceStateDto?>(new PnpDeviceStateDto { Present = true, Status = "Disable" });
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