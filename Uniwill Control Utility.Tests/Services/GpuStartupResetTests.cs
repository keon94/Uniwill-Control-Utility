using System.IO;
using UCU.Storage;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>Apply, reset, apply again: in that order, and once per boot whatever goes wrong.</summary>
public sealed class GpuStartupResetTests
{
    private readonly IConfigStore _store = new SqliteConfigStore(Path.Combine(Path.GetTempPath(), $"ucu-{Guid.NewGuid():N}.db"));
    private readonly List<string> _steps = new();
    private bool _applied = true;
    private Exception? _resetError;

    [Fact]
    public async Task TheReset_RunsBetweenTwoApplies_OncePerBoot()
    {
        GpuStartupReset boot1 = Boot("1");
        Assert.False(boot1.DoneThisBoot);
        await RunAsync(boot1);

        Assert.Equal(new[] { "apply", "reset", "apply again" }, _steps);
        Assert.True(Boot("1").DoneThisBoot); // the app restarted
        Assert.False(Boot("2").DoneThisBoot);
    }

    [Fact]
    public async Task TheBootIsMarked_BeforeTheReset_SoACrashCannotLoop()
    {
        GpuStartupReset reset = Boot("1");
        bool marked = false;
        await reset.RunAsync(
            () => Task.FromResult(true),
            () => { marked = Boot("1").DoneThisBoot; return Task.CompletedTask; },
            () => Task.CompletedTask);

        Assert.True(marked);
    }

    [Fact]
    public async Task WithoutAFirstApply_NothingIsReset()
    {
        _applied = false;
        await RunAsync(Boot("1"));

        Assert.Equal(new[] { "apply" }, _steps);
    }

    [Fact]
    public async Task AFailedReset_StillAppliesAgain()
    {
        _resetError = new InvalidOperationException("no adapter");
        await RunAsync(Boot("1"));

        Assert.Equal(new[] { "apply", "reset", "apply again" }, _steps);
    }

    private GpuStartupReset Boot(string id) => new(_store, () => id);

    private Task RunAsync(GpuStartupReset reset) => reset.RunAsync(
        () => { _steps.Add("apply"); return Task.FromResult(_applied); },
        () => { _steps.Add("reset"); return _resetError is null ? Task.CompletedTask : Task.FromException(_resetError); },
        () => { _steps.Add("apply again"); return Task.CompletedTask; });
}