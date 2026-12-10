using Microsoft.Win32.TaskScheduler;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// A one-shot task's wait must last until the run ends, not until the task stops being
/// Running: before its trigger fires it is Ready with the "has not run" result.
/// </summary>
public sealed class ScheduledTaskOneShotTests
{
    private const int HasNotRun = 0x41303;
    private const int StillRunning = 0x41301;

    [Theory]
    [InlineData(TaskState.Ready, HasNotRun, false)]      // registered, trigger not fired yet
    [InlineData(TaskState.Running, StillRunning, false)]
    [InlineData(TaskState.Queued, HasNotRun, false)]
    [InlineData(TaskState.Ready, 0, true)]               // ran, exit code 0
    [InlineData(TaskState.Ready, 1, true)]               // ran, failed
    public void TheWaitEnds_OnlyAfterTheRun(TaskState state, int lastResult, bool finished) =>
        Assert.Equal(finished, ScheduledTaskService.HasFinished(state, lastResult));
}
