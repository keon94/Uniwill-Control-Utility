using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UCU.Storage;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services;

/// <summary>
/// Settings' "Reset GPU on startup": once per Windows startup, after the external tuner's
/// profile was applied, resets the GPU and applies the preset again.
/// <para>
/// A workaround: after Windows starts, the GPU can stay slower than it should be until it is
/// reset. The cause is unknown. Apply, reset, apply again is the order that was measured to
/// help; a reset before the first apply did not.
/// </para>
/// A reset under open GPU handles crashes the app, so the app runs without its window and
/// without hardware monitoring until this is done (see <c>App.OnStartup</c>).
/// </summary>
internal sealed class GpuStartupReset
{
    public const string Section = "gpu-startup-reset";
    private const string BootKey = "boot";

    private readonly IConfigStore _store;
    private readonly Func<string> _boot;

    /// <param name="boot">Names the running boot.</param>
    public GpuStartupReset(IConfigStore store, Func<string> boot)
    {
        _store = store;
        _boot = boot;
    }

    /// <summary>This machine's.</summary>
    public static GpuStartupReset Current { get; } = new(ConfigDatabase.Store, WindowsBoot.Id);

    /// <summary>Whether this start of the app has to reset the GPU. Reads nothing while the setting is off.</summary>
    public static bool IsDue => Settings.Default.ResetGpuOnStartup && GpuTuner.IsExternal && !Current.DoneThisBoot;

    /// <summary>
    /// Turns the setting on or off. On counts from the next Windows startup, so an app restart
    /// later in this one does not reset the GPU under the user's work.
    /// </summary>
    public static void Enable(bool enabled)
    {
        if (enabled)
            Current.MarkDone();

        Settings.Default.ResetGpuOnStartup = enabled;
        Settings.Default.Save();
    }

    /// <summary>Whether this boot had its reset; true too when that can't be read, as a reset must never repeat.</summary>
    public bool DoneThisBoot
    {
        get
        {
            try
            {
                return _store.Read(Section).GetValueOrDefault(BootKey) == _boot();
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "[GPU reset] could not read whether this boot had its reset; skipping it");
                return true;
            }
        }
    }

    public void MarkDone() => _store.Write(Section, new Dictionary<string, string?> { [BootKey] = _boot() });

    /// <summary>
    /// Runs the sequence. Never throws: the app opens its window afterwards, whatever happened.
    /// </summary>
    /// <param name="firstApply">Completes when the startup apply is over: whether it set a tuner profile.</param>
    /// <param name="reset">Resets the GPU, which drops its tuning.</param>
    /// <param name="applyAgain">Applies the preset again and waits for it.</param>
    public async Task RunAsync(Func<Task<bool>> firstApply, Func<Task> reset, Func<Task> applyAgain)
    {
        try
        {
            // Before anything else: should the app die on the way, its next start must not reset again.
            MarkDone();

            if (!await firstApply().ConfigureAwait(false))
            {
                DiagnosticLogger.LogWarning("[GPU reset] skipped: no tuner profile was applied");
                return;
            }

            try
            {
                DiagnosticLogger.LogInfo("[GPU reset] resetting the GPU once for this Windows startup");
                await reset().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "[GPU reset] failed; applying the preset again in case it got halfway");
            }

            await applyAgain().ConfigureAwait(false);
            DiagnosticLogger.LogInfo("[GPU reset] done");
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogError(ex, "[GPU reset] did not finish");
        }
    }
}