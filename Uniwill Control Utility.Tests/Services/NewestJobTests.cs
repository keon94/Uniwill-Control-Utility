using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>Only the newest job runs, and never beside one that is still finishing.</summary>
public sealed class NewestJobTests
{
    private readonly NewestJob _jobs = new();

    [Fact]
    public async Task ANewerJob_ReplacesOneThatStillWaits()
    {
        var ran = new TaskCompletionSource<string>();
        _jobs.Start(async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            ran.TrySetResult("older");
        });

        _jobs.Start(_ =>
        {
            ran.TrySetResult("newer");
            return Task.CompletedTask;
        });

        Assert.Equal("newer", await ran.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Withdraw_LetsARunningJobFinish()
    {
        var started = new TaskCompletionSource();
        var finish = new TaskCompletionSource();
        _jobs.Start(async _ =>
        {
            started.SetResult();
            await finish.Task;
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Task withdrawn = _jobs.WithdrawAsync();
        Assert.False(withdrawn.IsCompleted);

        finish.SetResult();
        await withdrawn.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task AFailedJob_DoesNotBlockTheNext()
    {
        _jobs.Start(_ => throw new InvalidOperationException("the tool broke"));
        await _jobs.WithdrawAsync().WaitAsync(TimeSpan.FromSeconds(10));

        var ran = new TaskCompletionSource();
        _jobs.Start(_ =>
        {
            ran.SetResult();
            return Task.CompletedTask;
        });

        await ran.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
