using System;
using System.Diagnostics;
using System.Threading;
using Uniwill_Control_Utility.Services;
using Xunit;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class ProcessExitWatchTests
{
    [Fact]
    public void Tells_when_the_process_ends_and_not_before()
    {
        using Process process = Process.Start(new ProcessStartInfo("cmd.exe", "/c pause")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
        using var exited = new ManualResetEventSlim();
        using ProcessExitWatch? watch = ProcessExitWatch.Start(process.Id, exited.Set);

        Assert.NotNull(watch);
        Assert.False(exited.Wait(TimeSpan.FromMilliseconds(200)));

        process.Kill();
        Assert.True(exited.Wait(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void A_process_that_is_not_there_is_not_watched() =>
        Assert.Null(ProcessExitWatch.Start(int.MaxValue, () => { }));
}
