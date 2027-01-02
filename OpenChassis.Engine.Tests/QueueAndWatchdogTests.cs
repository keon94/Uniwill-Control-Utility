using Microsoft.Extensions.Logging.Abstractions;
using OpenChassis.Contracts;

namespace OpenChassis.Engine.Tests;

/// <summary>
/// The queueing guarantees the design rests on: FIFO order per domain, a hard depth
/// limit that answers Busy instead of growing, a caller timeout that releases the
/// client without cancelling the hardware write, and the watchdog that terminates a
/// process parked on a wedged call.
/// </summary>
public sealed class QueueAndWatchdogTests
{
    [Fact]
    public async Task RunAsync_ExecutesFifoInSingleFileOrder()
    {
        var options = new EngineRuntimeOptions();
        await using var queue = new SerialExecutor("test", options);

        var order = new List<int>();
        Task<int>[] tasks = Enumerable.Range(0, 20)
            .Select(i => queue.RunAsync($"item{i}", () => { lock (order) order.Add(i); return i; }, CancellationToken.None))
            .ToArray();

        int[] results = await Task.WhenAll(tasks);

        Assert.Equal(Enumerable.Range(0, 20), results);
        Assert.Equal(Enumerable.Range(0, 20), order);
    }

    [Fact]
    public async Task SaturatedQueueAnswersBusy_WithoutUnboundedGrowth()
    {
        var options = new EngineRuntimeOptions { MaxQueuedCallsPerDomain = 2 };
        await using var queue = new SerialExecutor("test", options);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task blocker = queue.RunAsync("blocker", () => BlockOn(gate.Task), CancellationToken.None);

        // The blocker is picked up (running, not queued); then exactly two calls fit.
        await WaitUntilAsync(() => queue.CurrentCall == "blocker");
        Task<int> second = queue.RunAsync("second", () => 1, CancellationToken.None);
        Task<int> third = queue.RunAsync("third", () => 2, CancellationToken.None);

        EngineException ex = await Assert.ThrowsAsync<EngineException>(
            () => queue.RunAsync("fourth", () => 3, CancellationToken.None));

        Assert.Equal(EngineErrorCode.Busy, ex.Code);

        gate.SetResult();
        await blocker;
        Assert.Equal(1, await second);
        Assert.Equal(2, await third);
    }

    [Fact]
    public async Task CallerBudgetReleasesTheClient_ButTheWorkFinishes()
    {
        var options = new EngineRuntimeOptions { HardwareCallBudget = TimeSpan.FromMilliseconds(100) };
        await using var queue = new SerialExecutor("test", options);

        int completed = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EngineException ex = await Assert.ThrowsAsync<EngineException>(() => queue.RunAsync("slow", () =>
        {
            BlockOn(gate.Task);
            return Interlocked.Increment(ref completed);
        }, CancellationToken.None));

        Assert.Equal(EngineErrorCode.Timeout, ex.Code);
        Assert.Equal(0, completed);

        // A timed-out caller does not cancel the hardware write; the queue drains it
        // (order preserved, register not abandoned half-written) and stays usable.
        gate.SetResult();
        await WaitUntilAsync(() => Volatile.Read(ref completed) == 1);
        _ = queue.RunAsync("next", () => Interlocked.Increment(ref completed), CancellationToken.None);
        await WaitUntilAsync(() => Volatile.Read(ref completed) == 2);
    }

    [Fact]
    public async Task Watchdog_TerminatesOnACallParkedPastTheThreshold()
    {
        var options = new EngineRuntimeOptions { StuckCallThreshold = TimeSpan.FromMilliseconds(100) };
        await using var queue = new SerialExecutor("fan", options);
        var blocked = new ManualResetEventSlim();

        string? terminated = null;
        var watchdog = new EngineWatchdog(
            new Dictionary<string, SerialExecutor> { ["fan"] = queue },
            options,
            NullLogger<EngineWatchdog>.Instance,
            message => terminated = message);

        Task<bool> work = queue.RunAsync("wedged-io", () => blocked.Wait(Patience), CancellationToken.None);

        // Park past the threshold, then check: the watchdog must name the domain and call.
        await WaitUntilAsync(() => queue.CurrentCallAge > options.StuckCallThreshold);
        watchdog.Check(CancellationToken.None);

        Assert.NotNull(terminated);
        Assert.Contains("fan", terminated);
        Assert.Contains("wedged-io", terminated);

        blocked.Set();
        await work;
    }

    [Fact]
    public async Task Watchdog_StaysSilentWhenQueuesAreHealthy()
    {
        var options = new EngineRuntimeOptions { StuckCallThreshold = TimeSpan.FromMinutes(2) };
        var queue = new SerialExecutor("fan", options);

        string? terminated = null;
        var watchdog = new EngineWatchdog(
            new Dictionary<string, SerialExecutor> { ["fan"] = queue },
            options,
            NullLogger<EngineWatchdog>.Instance,
            message => terminated = message);

        watchdog.Check(CancellationToken.None);

        Assert.Null(terminated);
        await queue.DisposeAsync();
    }

    /// <summary>
    /// Blocks the queue worker on a task, the way a synchronous EC write parks a
    /// queue thread. A helper (not a lambda in the test) because the blocking
    /// <em>is</em> the scenario: a queue call is a plain delegate, cancellable
    /// by nothing.
    /// </summary>
    private static object BlockOn(Task task)
    {
        task.GetAwaiter().GetResult();
        return 0;
    }

    [Fact]
    public async Task ShutdownAnswersQueuedCallsBusy_NotHanging()
    {
        var options = new EngineRuntimeOptions();
        var queue = new SerialExecutor("fan", options);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task blocker = queue.RunAsync("blocker", () => BlockOn(gate.Task), CancellationToken.None);
        await WaitUntilAsync(() => queue.CurrentCall == "blocker");
        Task<int> queued = queue.RunAsync("queued", () => 1, CancellationToken.None);

        await queue.DisposeAsync();
        gate.SetResult();

        // The in-flight blocker completes; anything that never ran is answered Busy,
        // so a service shutdown never leaves clients hanging until their own timeout.
        await blocker;
        EngineException ex = await Assert.ThrowsAsync<EngineException>(() => queued);
        Assert.Equal(EngineErrorCode.Busy, ex.Code);
    }

    /// <summary>Generous: a busy CI machine can take seconds to start a queue worker.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("condition never became true");
            await Task.Delay(20);
        }
    }
}
