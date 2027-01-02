using System;
using System.Collections.Generic;
using UCU.Core.Supervision;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>The title bar's sign that CPU Throttling Prevention runs the CPU above the preset's own limits.</summary>
    public sealed class CpuRaisedSign : TitleBarSign
    {
        private readonly CpuThrottlingPreventionService? _service = App.GetService<CpuThrottlingPreventionService>();

        public CpuRaisedSign() : base(glyph: "\uE74A", brush: "AccentTextFillColorPrimaryBrush")
        {
        }

        /// <summary>What the tooltip says: the state, what is raised, and the next move. Null while the preset's own limits run.</summary>
        public static Notice? For(CpuRaisedStatus? status)
        {
            if (status is not { Normal: var normal, Now: var now })
                return null;

            string heading = LocalizationService.Get("CPU Throttling Prevention");
            var lines = new List<string>();
            if (now.SustainedWatts != normal.SustainedWatts)
                lines.Add(LocalizationService.Format("Sustained power: {0} W instead of {1} W", now.SustainedWatts, normal.SustainedWatts));
            if (now.TjMaxCelsius != normal.TjMaxCelsius)
                lines.Add(LocalizationService.Format("TjMax: {0} °C instead of {1} °C", now.TjMaxCelsius, normal.TjMaxCelsius));
            if (now.FanPercent > 0)
                lines.Add(AboveItsCurve(now.FanPercent));
            if (status.Outlook is not { } outlook)
                return new Notice(heading, lines);

            lines.Add(NextMove(now, outlook, status.NextFanDuty));
            return new Notice($"{heading}: {NameOf(outlook.Phase)}", lines);
        }

        private static string NextMove(CpuRelief now, CpuChokeOutlook outlook, int? fanDuty)
        {
            CpuRelief next = outlook.Next;
            if (next == now)
                return LocalizationService.Get("No room left to raise");

            var moves = new List<string>();
            if (next.TjMaxCelsius != now.TjMaxCelsius)
                moves.Add(LocalizationService.Format("TjMax to {0} °C", next.TjMaxCelsius));
            if (next.FanPercent != now.FanPercent)
                moves.Add(fanDuty is { } duty ? LocalizationService.Format("CPU fan to {0} %", duty) : AboveItsCurve(next.FanPercent));
            if (next.SustainedWatts != now.SustainedWatts)
                moves.Add(LocalizationService.Format("Sustained power to {0} W", next.SustainedWatts));

            string move = string.Join(", ", moves);
            if (outlook.IsTooHot)
                return LocalizationService.Format("Next, once the CPU is below {0} °C: {1}", next.TjMaxCelsius, move);

            // The next sample is a second away, so nothing happens sooner.
            int seconds = Math.Max(1, (int)Math.Round(outlook.DueIn.TotalSeconds));
            return LocalizationService.Format(
                outlook.Phase == CpuChokePhase.Throttling ? "Next, if it goes on: {0} in {1} s" : "Next, if the clock holds: {0} in {1} s",
                move, seconds);
        }

        private static string AboveItsCurve(int percent) => LocalizationService.Format("CPU fan: up to {0} % above its curve", percent);

        private static string NameOf(CpuChokePhase phase) => LocalizationService.Get(phase switch
        {
            CpuChokePhase.Throttling => "Throttling",
            CpuChokePhase.Stabilizing => "Stabilizing",
            _ => "Cooling off",
        });

        protected override Notice? Current => For(_service?.Raised);

        protected override void Follow(EventHandler onChange)
        {
            if (_service is not null)
                _service.RaisedChanged += onChange;
        }

        protected override void Unfollow(EventHandler onChange)
        {
            if (_service is not null)
                _service.RaisedChanged -= onChange;
        }
    }
}
