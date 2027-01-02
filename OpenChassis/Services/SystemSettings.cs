using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using OpenChassis.Storage;
using OpenChassis.Scripts.Misc;

namespace OpenChassis.Services;

/// <summary>
/// What this machine runs without OpenChassis: the values the BIOS, Windows and the user gave the settings
/// OpenChassis tunes. Read once per boot, before OpenChassis' first write, and kept in the config store; a preset
/// that leaves a setting to the system writes them back.
/// <para>
/// Some settings outlive a reboot (the power plan does), so a boot can start with OpenChassis' own last
/// value. That one is recorded too (<see cref="NoteWrite"/>) and never taken for the system's.
/// </para>
/// Nothing here throws: a store that fails must not keep a preset from putting a safe value back.
/// </summary>
internal sealed class SystemSettings
{
    public const string Section = "system-settings";
    private const string BootKey = "boot";
    private const string WrittenSuffix = ".written";

    private readonly IConfigStore _store;
    private readonly Func<string> _boot;
    private readonly IReadOnlyDictionary<string, Func<string?>> _readers;
    private readonly Lazy<IReadOnlyDictionary<string, string>> _values;

    /// <param name="boot">Names the running boot.</param>
    /// <param name="readers">Each setting's reader; null when it can't be read now.</param>
    public SystemSettings(IConfigStore store, Func<string> boot, IReadOnlyDictionary<string, Func<string?>> readers)
    {
        _store = store;
        _boot = boot;
        _readers = readers;
        _values = new(Capture, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>This machine's.</summary>
    public static SystemSettings Current { get; } = new(ConfigDatabase.Store, CurrentBoot, new Dictionary<string, Func<string?>>
    {
        [SystemCurve.Setting] = SystemCurve.Read,
        [Scripts.WindowsProcessorPower.MaxFrequencySetting] = Scripts.WindowsProcessorPower.ReadMaxFrequency,
        [Scripts.WindowsProcessorPower.MinStateSetting] = Scripts.WindowsProcessorPower.ReadMinState,
    });

    /// <summary>OpenChassis has never run here, so nothing on this machine can be its own. Set before the first read.</summary>
    public bool FirstRun { get; set; }

    /// <summary>The system's value, or null when it isn't known. The first call of a boot reads the hardware.</summary>
    public string? this[string setting] => _values.Value.GetValueOrDefault(setting);

    /// <summary>Reads this boot's values now, unless that was done.</summary>
    public void EnsureCaptured() => _ = _values.Value;

    /// <summary>Call before OpenChassis writes <paramref name="value"/> to a setting, in its reader's format.</summary>
    public void NoteWrite(string setting, string value)
    {
        EnsureCaptured();
        try
        {
            _store.Write(Section, new Dictionary<string, string?> { [setting + WrittenSuffix] = value });
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogError(ex, $"[System settings] could not note that OpenChassis writes {setting}");
        }
    }

    private IReadOnlyDictionary<string, string> Capture()
    {
        try
        {
            return ReadOncePerBoot();
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogError(ex, "[System settings] could not be read; using defaults");
            return new Dictionary<string, string>();
        }
    }

    private IReadOnlyDictionary<string, string> ReadOncePerBoot()
    {
        IReadOnlyDictionary<string, string> stored = _store.Read(Section);
        string boot = _boot();
        if (stored.GetValueOrDefault(BootKey) == boot)
            return stored;

        var found = new Dictionary<string, string?> { [BootKey] = boot };
        foreach ((string setting, Func<string?> read) in _readers)
        {
            // With no record of OpenChassis' own writes, a build before this one may have left the value.
            string? written = stored.GetValueOrDefault(setting + WrittenSuffix);
            if (written is null && !FirstRun)
                continue;

            if (read() is { } value && value != written)
                found[setting] = value;
        }

        _store.Write(Section, found);
        IReadOnlyDictionary<string, string> values = _store.Read(Section);
        foreach (string setting in _readers.Keys)
            DiagnosticLogger.LogInfo($"[System settings] {setting}: {values.GetValueOrDefault(setting) ?? "not known yet, using defaults"}");
        return values;
    }

    /// <summary>KUSER_SHARED_DATA.BootId: Windows maps it into every process and counts it up on each boot.</summary>
    private static string CurrentBoot() =>
        Marshal.ReadInt32(new IntPtr(0x7FFE02C4)).ToString(System.Globalization.CultureInfo.InvariantCulture);
}