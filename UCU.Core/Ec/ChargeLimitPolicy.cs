namespace UCU.Core.Ec
{
    /// <summary>
    /// A charge limit the owner picked: where charging stops, and how far the battery may
    /// fall below it before charging starts again.
    /// </summary>
    public sealed record ChargeLimit(int TargetPercent, int RestartDelta)
    {
        public const int StepPercent = 5;
        public const int DefaultRestartDelta = 5;

        /// <summary>The recharge hysteresis choices, in points below the limit.</summary>
        public static IReadOnlyList<int> RestartDeltaChoices { get; } = new[] { 2, 3, 5, 8, 10 };

        /// <summary>The firmware default: charge to 100 %.</summary>
        public static readonly ChargeLimit Full = new(EcBatteryCodec.MaxThresholdPercent, DefaultRestartDelta);

        /// <summary>Every limit the owner can pick, highest first: 100, 95, … 60.</summary>
        public static IReadOnlyList<int> Choices { get; } = Enumerable
            .Range(0, (EcBatteryCodec.MaxThresholdPercent - EcBatteryCodec.MinThresholdPercent) / StepPercent + 1)
            .Select(i => EcBatteryCodec.MaxThresholdPercent - i * StepPercent)
            .ToArray();

        /// <summary>Rejects a target off the 5 % grid or a restart gap that is not one of the choices.</summary>
        public void Validate()
        {
            if (!Choices.Contains(TargetPercent))
                throw new ArgumentOutOfRangeException(nameof(TargetPercent),
                    $"Charge limit must be one of {string.Join(", ", Choices)} %, got {TargetPercent}.");

            if (!RestartDeltaChoices.Contains(RestartDelta))
                throw new ArgumentOutOfRangeException(nameof(RestartDelta),
                    $"Recharge hysteresis must be one of {string.Join(", ", RestartDeltaChoices)} %, got {RestartDelta}.");
        }
    }

    /// <summary>
    /// Holds the battery at any 5 % limit with an EC that only knows three charging modes
    /// (100 / 80 / 60 %, <see cref="EcBatteryCodec"/>; no threshold registers on this
    /// family, read-only probe 2026-12-10).
    ///
    /// A limit the firmware has is simply that mode. Any other limit sits between two
    /// modes: below the limit the mode above it charges the battery; at the limit the
    /// mode below it stops charging. Above its ceiling a mode does not drain the battery
    /// (field, 2026-12-10: 100 % held for 22 h on the 80 % mode, charger powering the
    /// laptop), so that mode holds the charge where it is.
    /// </summary>
    public static class ChargeLimitPolicy
    {
        /// <summary>The firmware mode whose ceiling is exactly this limit, or null.</summary>
        public static int? FirmwareModeFor(int targetPercent)
        {
            int mode = Array.IndexOf(EcBatteryCodec.ModeCapacityCeiling, targetPercent);
            return mode < 0 ? null : mode;
        }

        /// <summary>
        /// The two modes around a limit: <c>Hold</c> has the highest ceiling below it,
        /// <c>Charge</c> the lowest ceiling above it. For a firmware limit both are that mode.
        /// </summary>
        public static (int Hold, int Charge) BracketModes(int targetPercent)
        {
            if (FirmwareModeFor(targetPercent) is int exact)
                return (exact, exact);

            int[] ceilings = EcBatteryCodec.ModeCapacityCeiling;
            int hold = Array.IndexOf(ceilings, ceilings.Where(c => c < targetPercent).Max());
            int charge = Array.IndexOf(ceilings, ceilings.Where(c => c > targetPercent).Min());
            return (hold, charge);
        }

        /// <summary>
        /// The mode to have on the EC now. At or above the limit, hold; at or below the
        /// restart point, charge; in between, keep doing what the current mode does, which
        /// is the hysteresis. An unknown charge level holds: the safe side.
        /// </summary>
        public static int ModeFor(ChargeLimit limit, int stateOfCharge, int currentMode)
        {
            (int hold, int charge) = BracketModes(limit.TargetPercent);
            if (hold == charge)
                return hold;

            if (stateOfCharge < 0 || stateOfCharge >= limit.TargetPercent)
                return hold;

            if (stateOfCharge <= limit.TargetPercent - limit.RestartDelta)
                return charge;

            return currentMode == charge ? charge : hold;
        }

        /// <summary>
        /// The mode to leave on the EC while nothing watches it (sleep, shutdown, a stopped
        /// service): the one that never charges past the limit.
        /// </summary>
        public static int ModeWhileAway(ChargeLimit limit) => BracketModes(limit.TargetPercent).Hold;

        /// <summary>
        /// Where charging stops and restarts, for display. A firmware limit restarts where
        /// its mode does (<see cref="EcBatteryCodec.ThresholdsForMode"/>).
        /// </summary>
        public static (int UpPercent, int DownPercent) Thresholds(ChargeLimit limit) =>
            FirmwareModeFor(limit.TargetPercent) is int mode
                ? EcBatteryCodec.ThresholdsForMode(mode)
                : (limit.TargetPercent, limit.TargetPercent - limit.RestartDelta);
    }
}
