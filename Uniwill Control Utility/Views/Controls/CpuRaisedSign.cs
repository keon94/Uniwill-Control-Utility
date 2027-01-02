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

        /// <summary>What the tooltip says; null while the preset's own limits run.</summary>
        public static Notice? For((CpuRelief Normal, CpuRelief Now)? raised)
        {
            if (raised is not { } r)
                return null;

            var lines = new List<string>();
            if (r.Now.SustainedWatts != r.Normal.SustainedWatts)
                lines.Add(LocalizationService.Format("Sustained power: {0} W instead of {1} W", r.Now.SustainedWatts, r.Normal.SustainedWatts));
            if (r.Now.TjMaxCelsius != r.Normal.TjMaxCelsius)
                lines.Add(LocalizationService.Format("TjMax: {0} °C instead of {1} °C", r.Now.TjMaxCelsius, r.Normal.TjMaxCelsius));
            if (r.Now.FanPercent > 0)
                lines.Add(LocalizationService.Format("CPU fan: up to {0} % above its curve", r.Now.FanPercent));
            return new Notice(LocalizationService.Get("CPU Throttling Prevention is at work"), lines);
        }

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
