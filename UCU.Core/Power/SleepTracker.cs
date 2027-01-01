namespace UCU.Core.Power
{
    /// <summary>What a Windows suspend/resume notice means for the app.</summary>
    public enum SleepChange
    {
        None,
        Suspending,
        Resumed,
    }

    /// <summary>
    /// Turns Windows' suspend/resume notices (the PBT_APM codes) into one
    /// <see cref="SleepChange.Resumed"/> per wake. A wake sends RESUMEAUTOMATIC, and
    /// RESUMESUSPEND as well once Windows sees a user.
    /// </summary>
    public sealed class SleepTracker
    {
        public const uint Suspend = 0x4;
        public const uint ResumeSuspend = 0x7;
        public const uint ResumeAutomatic = 0x12;

        private readonly object _lock = new();
        private bool _resumeReported;

        /// <summary>True from a suspend notice to the next resume.</summary>
        public bool IsAsleep { get; private set; }

        public SleepChange Observe(uint notice)
        {
            lock (_lock)
            {
                switch (notice)
                {
                    case Suspend:
                        IsAsleep = true;
                        _resumeReported = false;
                        return SleepChange.Suspending;

                    case ResumeAutomatic:
                    case ResumeSuspend when !_resumeReported:
                        IsAsleep = false;
                        _resumeReported = true;
                        return SleepChange.Resumed;

                    default:
                        return SleepChange.None;
                }
            }
        }
    }
}
