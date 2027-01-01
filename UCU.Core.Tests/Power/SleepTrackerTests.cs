using UCU.Core.Power;
using Xunit;

namespace UCU.Core.Tests.Power;

public class SleepTrackerTests
{
    private readonly SleepTracker _tracker = new();

    [Fact]
    public void AWake_IsReportedOnce_ForEachSleep()
    {
        for (int sleep = 0; sleep < 2; sleep++)
        {
            Assert.Equal(SleepChange.Suspending, _tracker.Observe(SleepTracker.Suspend));
            Assert.True(_tracker.IsAsleep);

            Assert.Equal(SleepChange.Resumed, _tracker.Observe(SleepTracker.ResumeAutomatic));
            Assert.Equal(SleepChange.None, _tracker.Observe(SleepTracker.ResumeSuspend));
            Assert.False(_tracker.IsAsleep);
        }
    }

    [Theory]
    [InlineData(SleepTracker.ResumeSuspend)]
    [InlineData(SleepTracker.ResumeAutomatic)]
    public void EitherResumeNotice_CountsAlone(uint notice)
    {
        _tracker.Observe(SleepTracker.Suspend);

        Assert.Equal(SleepChange.Resumed, _tracker.Observe(notice));
    }

    [Fact]
    public void OtherPowerNotices_ChangeNothing()
    {
        const uint powerStatusChange = 0xA;
        _tracker.Observe(SleepTracker.Suspend);

        Assert.Equal(SleepChange.None, _tracker.Observe(powerStatusChange));
        Assert.True(_tracker.IsAsleep);
    }
}
