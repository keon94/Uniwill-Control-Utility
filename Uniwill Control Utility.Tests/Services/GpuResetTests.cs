using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using UCU.Contracts;
using UCU.Contracts.Capabilities;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>Settings' GPU resets, over a scripted engine: a test must never restart a real GPU.</summary>
public sealed class GpuResetTests
{
    private readonly List<string> _steps = new();

    [Theory]
    [InlineData(LaptopGpu.Dedicated, nameof(IDeviceCapability.RestartDgpuAsync))]
    [InlineData(LaptopGpu.Integrated, nameof(IDeviceCapability.RestartIgpuAsync))]
    public async Task ThePresetIsAppliedAgain_OnceTheGpuIsBack(LaptopGpu gpu, string restart)
    {
        Assert.True(await Reset(() => Task.FromResult(true)).RunAsync(gpu, () => _steps.Add("back")));

        Assert.Equal(new[] { "withdraw", restart, "back", "reapply" }, _steps);
    }

    [Fact]
    public async Task AGpuThatStaysAway_GetsNoPreset()
    {
        GpuReset reset = Reset(() => throw new InvalidOperationException("did not come back"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => reset.RunAsync(LaptopGpu.Dedicated, () => _steps.Add("back")));

        Assert.Equal(new[] { "withdraw", nameof(IDeviceCapability.RestartDgpuAsync) }, _steps);
    }

    [Fact]
    public async Task OnlyOneGpuRestartsAtATime()
    {
        var back = new TaskCompletionSource<bool>();
        GpuReset reset = Reset(() => back.Task);
        Task<bool> first = reset.RunAsync(LaptopGpu.Dedicated, () => { });

        Assert.False(await reset.RunAsync(LaptopGpu.Integrated, () => { }));

        back.SetResult(true);
        Assert.True(await first);
        Assert.DoesNotContain(nameof(IDeviceCapability.RestartIgpuAsync), _steps);
    }

    [Theory]
    [InlineData("OK", true)]
    [InlineData("Error", true)]
    [InlineData("Disable", false)]
    [InlineData(null, false)]
    public async Task ItNeedsAGpuThatIsOn(string? status, bool available)
    {
        GpuReset reset = Reset(() => Task.FromResult(true), status);

        Assert.Equal(available, await reset.IsAvailableAsync(LaptopGpu.Integrated));
    }

    private GpuReset Reset(Func<Task<bool>> restart, string? status = "OK")
    {
        IDeviceCapability engine = DispatchProxy.Create<IDeviceCapability, ScriptedEngine>();
        ((ScriptedEngine)(object)engine).Answer = verb =>
        {
            if (verb.StartsWith("Get", StringComparison.Ordinal))
                return Task.FromResult(status is null ? null : new PnpDeviceStateDto { Status = status, Present = true });

            _steps.Add(verb);
            return restart();
        };

        return new GpuReset(engine, monitoring: null, () => Step("withdraw"), () => Step("reapply"));
    }

    private Task Step(string name)
    {
        _steps.Add(name);
        return Task.CompletedTask;
    }

    public class ScriptedEngine : DispatchProxy
    {
        public Func<string, object?> Answer { get; set; } = _ => null;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Answer(targetMethod!.Name);
    }
}