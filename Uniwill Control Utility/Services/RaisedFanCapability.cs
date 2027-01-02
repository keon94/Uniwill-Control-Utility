using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UCU.Contracts;
using UCU.Contracts.Capabilities;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The app's way to the fans. It runs the CPU fan faster than its curve while
    /// <see cref="CpuThrottlingPreventionService"/> asks for it. Every curve passes here, whether a
    /// preset, the Fan Control page, a game or the Smart Fan loop writes it, so the increase sits on
    /// top of whichever runs, and setting it writes that one again. Each curve brings its own
    /// maximum per temperature; a curve without one, like the firmware's own table, is not raised.
    /// </summary>
    public sealed class RaisedFanCapability : IFanCapability
    {
        private const int DutyPerPercent = 2; // the smart tables hold 0-200

        private readonly IFanCapability _fan;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private int _percent;

        /// <summary>Writes the running curve with the increase of that moment; null while the firmware runs the fans.</summary>
        private Func<CancellationToken, Task>? _writeCurve;

        /// <summary>The running curve's duty and maximum at a temperature, in percent; null when not known.</summary>
        private Func<int, (int Duty, int Max)?> _curveAt = _ => null;

        public RaisedFanCapability(IFanCapability fan) => _fan = fan;

        /// <summary>How far the CPU fan's running curve is below its maximum at a temperature, in points of duty.</summary>
        public int CpuHeadroomAt(int celsius) => _curveAt(celsius) is { } at ? at.Max - at.Duty : 0;

        /// <summary>The CPU fan's duty at a temperature with an increase, in percent; null while no curve of ours runs.</summary>
        public int? CpuDutyAt(int celsius, int increase) => _curveAt(celsius) is { } at ? Math.Min(at.Duty + increase, at.Max) : null;

        /// <summary>
        /// The Smart Fan loop's maximum duty at the temperature it reads now, 0-200. Its tables hold
        /// one duty for all zones, so they cannot carry the maximum themselves.
        /// </summary>
        public int SmartFanCeiling { get; set; }

        /// <summary>Points of duty on top of the CPU fan's curve, up to its maximum; 0 is the curve itself.</summary>
        public async Task SetCpuIncreaseAsync(int percent, CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_percent == percent)
                    return;

                _percent = percent;
                if (_writeCurve is not null)
                    await _writeCurve(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public Task ApplyCurveAsync(FanCurveDto cpu, FanCurveDto gpu, int[]? cpuTemps = null, int[]? gpuTemps = null,
            CancellationToken cancellationToken = default) =>
            WriteAsync(ct => _fan.ApplyCurveAsync(Raise(cpu), gpu, cpuTemps, gpuTemps, ct), celsius => At(cpu, cpuTemps ?? EcFanCurve.CpuTemperatures, celsius), cancellationToken);

        public Task ApplySmartFanCurveAsync(SmartFanCurveDto curve, CancellationToken cancellationToken = default) =>
            WriteAsync(ct => _fan.ApplySmartFanCurveAsync(curve with { CpuDuty = Raise(curve.CpuDuty) }, ct), _ => At(curve.CpuDuty), cancellationToken);

        public Task ApplySmartFanDutyAsync(byte[] cpuDuty, byte[] gpuDuty, CancellationToken cancellationToken = default) =>
            WriteAsync(ct => _fan.ApplySmartFanDutyAsync(Raise(cpuDuty), gpuDuty, ct), _ => At(cpuDuty), cancellationToken);

        public Task RestoreAutoControlAsync(CancellationToken cancellationToken = default) =>
            LeaveCurveAsync(_fan.RestoreAutoControlAsync, cancellationToken);

        public Task ResetStateAsync(CancellationToken cancellationToken = default) =>
            LeaveCurveAsync(_fan.ResetStateAsync, cancellationToken);

        public Task<FanStatusDto> GetStatusAsync(CancellationToken cancellationToken = default) => _fan.GetStatusAsync(cancellationToken);

        public Task ToggleTurboAsync(CancellationToken cancellationToken = default) => _fan.ToggleTurboAsync(cancellationToken);

        public Task<bool> SetFanBoostAsync(bool enabled, CancellationToken cancellationToken = default) => _fan.SetFanBoostAsync(enabled, cancellationToken);

        public Task UnlockManualModeAsync(CancellationToken cancellationToken = default) => _fan.UnlockManualModeAsync(cancellationToken);

        private async Task WriteAsync(Func<CancellationToken, Task> write, Func<int, (int Duty, int Max)?> curveAt, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                (_writeCurve, _curveAt) = (write, curveAt);
                await write(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task LeaveCurveAsync(Func<CancellationToken, Task> leave, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                (_writeCurve, _curveAt) = (null, _ => null);
                await leave(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        private static (int Duty, int Max)? At(FanCurveDto curve, int[] temps, int celsius)
        {
            int zone = Array.FindLastIndex(temps, from => celsius >= from);
            if (zone < 0 || zone >= curve.DutyPercentByZone.Count)
                return null;

            int duty = curve.DutyPercentByZone[zone];
            bool hasMaximum = zone > 0 && zone < curve.MaxDutyPercentByZone.Count;
            return (duty, hasMaximum ? Math.Max(duty, curve.MaxDutyPercentByZone[zone]) : duty);
        }

        private (int Duty, int Max)? At(byte[] duty) => (duty[1] / DutyPerPercent, Math.Max(duty[1], SmartFanCeiling) / DutyPerPercent);

        private FanCurveDto Raise(FanCurveDto curve) => _percent == 0 || curve.MaxDutyPercentByZone.Count == 0
            ? curve
            : curve with { DutyPercentByZone = curve.DutyPercentByZone.Zip(curve.MaxDutyPercentByZone, (duty, max) => Math.Min(duty + _percent, Math.Max(duty, max))).ToArray() };

        // The first zone is the one where the fan stands still, and stays so.
        private byte[] Raise(byte[] duty) => _percent == 0
            ? duty
            : duty.Select((value, zone) => zone == 0 ? value : (byte)Math.Min(value + _percent * DutyPerPercent, Math.Max(value, SmartFanCeiling))).ToArray();
    }
}
