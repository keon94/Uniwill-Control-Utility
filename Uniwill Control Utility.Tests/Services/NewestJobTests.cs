using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>Only the newest job runs, and never beside one that is still finishing.</summary>
public sealed class NewestJobTests
{
    private readonly NewestJob _jobs = new();

    [Fact]
    public async Task OfTheJobsQueuedBehindARunningOne_OnlyTheNewestRuns()
    {
        var finish = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var ran = new List<string>();
        _jobs.Start(async () =>
        {
            started.SetResult();
            await finish.Task;
            ran.Add("running");
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var newest = new TaskCompletionSource();
        _jobs.Start(() =>
        {
            ran.Add("older");
            return Task.CompletedTask;
        });
        _jobs.Start(() =>
        {
            ran.Add("newest");
            newest.SetResult();
            return Task.CompletedTask;
        });
        finish.SetResult();
        await newest.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new[] { "running", "newest" }, ran);
    }

    [Fact]
    public async Task Withdraw_LetsARunningJobFinish()
    {
        var started = new TaskCompletionSource();
        var finish = new TaskCompletionSource();
        _jobs.Start(async () =>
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
        _jobs.Start(() => throw new InvalidOperationException("the tool broke"));
        await _jobs.WithdrawAsync().WaitAsync(TimeSpan.FromSeconds(10));

        var ran = new TaskCompletionSource();
        _jobs.Start(() =>
        {
            ran.SetResult();
            return Task.CompletedTask;
        });

        await ran.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
