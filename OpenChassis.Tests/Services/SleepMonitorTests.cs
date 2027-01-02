using System.Threading;
using System.Threading.Tasks;
using OpenChassis.Core.Power;
using OpenChassis.Services;
using Xunit;

namespace OpenChassis.Tests.Services;

public class SleepMonitorTests
{
    [Fact]
    public async Task AWakesToken_IsCancelled_WhenTheComputerSleepsAgain()
    {
        using var monitor = new SleepMonitor();
        var resumed = new TaskCompletionSource<CancellationToken>();
        monitor.Resumed += (_, token) => resumed.TrySetResult(token);

        monitor.Handle(SleepTracker.Suspend);
        monitor.Handle(SleepTracker.ResumeAutomatic);
        CancellationToken sleptAgain = await resumed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(sleptAgain.IsCancellationRequested);

        monitor.Handle(SleepTracker.Suspend);
        Assert.True(sleptAgain.IsCancellationRequested);
    }
}