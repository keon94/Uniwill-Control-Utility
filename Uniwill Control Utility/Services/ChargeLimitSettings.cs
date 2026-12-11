using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UCU.Contracts;
using UCU.Contracts.Capabilities;
using UCU.Core.Ec;
using Uniwill_Control_Utility.Properties;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The owner's charge limit as the app keeps it, and the one way to hand it to the
    /// engine. The engine stores it too and holds it from boot; the app sends it again at
    /// startup and after a resume so a reinstalled or reset engine catches up.
    /// </summary>
    internal static class ChargeLimitSettings
    {
        public static ChargeLimit Current => FromSettings(
            Settings.Default.ChargeLimitPercent,
            Settings.Default.ChargeRestartDelta,
            Settings.Default.BatteryMode);

        /// <summary>
        /// Reads the stored values. Before custom limits there was only the firmware mode
        /// (0 / 1 / 2 = 100 / 80 / 60 %), so an unset percent comes from that mode. A value
        /// off its list (a hand-edited file) falls back on its own: to 100 %, or to the
        /// default hysteresis.
        /// </summary>
        internal static ChargeLimit FromSettings(int percent, int restartDelta, int legacyMode)
        {
            if (percent == 0)
                percent = legacyMode >= 0 && legacyMode < EcBatteryCodec.ModeCount
                    ? EcBatteryCodec.ModeCapacityCeiling[legacyMode]
                    : EcBatteryCodec.MaxThresholdPercent;

            return new ChargeLimit(
                ChargeLimit.Choices.Contains(percent) ? percent : ChargeLimit.Full.TargetPercent,
                ChargeLimit.RestartDeltaChoices.Contains(restartDelta) ? restartDelta : ChargeLimit.DefaultRestartDelta);
        }

        public static void Save(ChargeLimit limit)
        {
            limit.Validate();
            Settings.Default.ChargeLimitPercent = limit.TargetPercent;
            Settings.Default.ChargeRestartDelta = limit.RestartDelta;
            Settings.Default.Save();
        }

        /// <summary>
        /// Sends the current limit. An engine from before custom limits only knows the
        /// three modes: it gets the one that never charges past the limit.
        /// </summary>
        public static async Task ApplyAsync(IBatteryCapability battery, CancellationToken cancellationToken = default)
        {
            ChargeLimit limit = Current;
            try
            {
                await battery.SetChargeLimitAsync(
                    new ChargeLimitDto { TargetPercent = limit.TargetPercent, RestartDelta = limit.RestartDelta },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (EngineException ex) when (ex.Code == EngineErrorCode.UnsupportedVerb)
            {
                await battery.SetModeAsync(ChargeLimitPolicy.ModeWhileAway(limit), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
