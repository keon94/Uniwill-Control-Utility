using Uniwill_Control_Utility.Services.Hydro;

namespace Uniwill_Control_Utility.Tests.Services.Hydro;

public sealed class BleStepTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task ReturnsTheResultOfAStepThatFinishesInTime()
    {
        int result = await BleStep.RunAsync(_ => Task.FromResult(7), TimeSpan.FromSeconds(5), "step");

        Assert.Equal(7, result);
    }

    [Fact]
    public async Task ReleasesTheCallerAndCancelsAStepThatNeverFinishes()
    {
        // The field hang: a GATT call that never completes and ignores cancellation.
        CancellationToken seen = default;
        var never = new TaskCompletionSource<int>();

        var ex = await Assert.ThrowsAsync<TimeoutException>(() =>
            BleStep.RunAsync(ct => { seen = ct; return never.Task; }, Short, "Finding the UART service"));

        Assert.Contains("Finding the UART service", ex.Message);
        Assert.True(seen.IsCancellationRequested);
    }

    [Fact]
    public async Task DisposesAResultThatArrivesAfterTheDeadline()
    {
        // A late GattSession would otherwise hold the cooler's link with no owner.
        var late = new TaskCompletionSource<Handle>();

        await Assert.ThrowsAsync<TimeoutException>(() => BleStep.RunAsync(_ => late.Task, Short, "step"));

        var handle = new Handle();
        late.SetResult(handle);
        Assert.True(handle.Disposed);
    }

    [Fact]
    public async Task PassesAStepsOwnFailureThrough()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            BleStep.RunAsync<int>(_ => throw new InvalidOperationException("unreachable"), TimeSpan.FromSeconds(5), "step"));
    }

    private sealed class Handle : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
