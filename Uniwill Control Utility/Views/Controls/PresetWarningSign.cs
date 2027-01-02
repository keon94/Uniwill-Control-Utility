using System;
using System.Collections.Generic;
using System.Linq;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// The title bar's warning sign: shown while the last preset switch left something not applied
    /// (<see cref="PresetApplyReport"/>), with the errors in its tooltip.
    /// </summary>
    public sealed class PresetWarningSign : TitleBarSign
    {
        public PresetWarningSign() : base(glyph: "\uE7BA", brush: "SystemFillColorCautionBrush")
        {
        }

        /// <summary>What the tooltip says about a switch; null when all of it applied.</summary>
        public static Notice? For(PresetApplyReport report)
        {
            IReadOnlyList<PresetProblem> problems = report.Problems;
            return problems.Count == 0
                ? null
                : new Notice(
                    LocalizationService.Format("{0}: not everything was applied", report.PresetName),
                    problems.Select(p => $"{NameOf(p.Part)}: {p.Message}").ToArray());
        }

        protected override Notice? Current => For(PresetApplyReport.Latest);

        protected override void Follow(EventHandler onChange) => PresetApplyReport.LatestChanged += onChange;

        protected override void Unfollow(EventHandler onChange) => PresetApplyReport.LatestChanged -= onChange;

        private static string NameOf(PresetPart part) => LocalizationService.Get(part switch
        {
            PresetPart.Cpu => "CPU",
            PresetPart.Gpu => "GPU",
            PresetPart.Fans => "Fans",
            PresetPart.Lighting => "Lighting",
            _ => "Preset",
        });
    }
}