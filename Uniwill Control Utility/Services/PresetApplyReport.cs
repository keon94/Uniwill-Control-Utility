using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>The parts of a preset, as a problem names them.</summary>
    public enum PresetPart
    {
        /// <summary>The switch itself: it stopped before the end.</summary>
        Preset,
        Cpu,
        Gpu,
        Fans,
        Lighting,
    }

    public sealed record PresetProblem(PresetPart Part, string Message);

    /// <summary>
    /// What went wrong in one preset switch. A failed part is logged and the rest still applies, so
    /// this is where the title bar's warning sign learns of it. The code that fails calls
    /// <see cref="Fail"/>, however deep or late: the report of the switch it works for travels with
    /// the async flow, also into the GPU tuner's background run. Work outside a switch reports nothing.
    /// </summary>
    public sealed class PresetApplyReport
    {
        private static readonly AsyncLocal<PresetApplyReport?> Current = new();

        private readonly object _lock = new();
        private readonly List<PresetProblem> _problems = new();

        private PresetApplyReport(string presetName) => PresetName = presetName;

        /// <summary>The last switch's. A late failure of an older switch does not show here.</summary>
        public static PresetApplyReport Latest { get; private set; } = new("");

        /// <summary>A switch began, or its problems changed. Raised on the thread that did it.</summary>
        public static event EventHandler? LatestChanged;

        public string PresetName { get; }

        public IReadOnlyList<PresetProblem> Problems
        {
            get
            {
                lock (_lock)
                    return _problems.ToArray();
            }
        }

        /// <summary>Starts the report of a switch to <paramref name="presetName"/>, for the calling method and all it calls.</summary>
        public static void Begin(string presetName)
        {
            Current.Value = Latest = new PresetApplyReport(presetName);
            LatestChanged?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Writes <paramref name="parts"/> of the running preset again, as a game's tuning does: what was wrong with them no longer counts.</summary>
        public static void BeginAgain(params PresetPart[] parts)
        {
            Current.Value = Latest;
            foreach (PresetPart part in parts)
                Clear(part);
        }

        public static void Fail(PresetPart part, string message) => Current.Value?.Change(problems =>
        {
            var problem = new PresetProblem(part, message);
            if (problems.Contains(problem))
                return false;
            problems.Add(problem);
            return true;
        });

        /// <summary>The part applied after all.</summary>
        public static void Clear(PresetPart part) =>
            Current.Value?.Change(problems => problems.RemoveAll(p => p.Part == part) > 0);

        private void Change(Func<List<PresetProblem>, bool> change)
        {
            bool changed;
            lock (_lock)
                changed = change(_problems);

            if (changed && this == Latest)
                LatestChanged?.Invoke(null, EventArgs.Empty);
        }
    }
}