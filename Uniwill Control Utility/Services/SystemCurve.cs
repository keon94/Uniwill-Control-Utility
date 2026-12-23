using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UCU.Contracts.Capabilities;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services;

/// <summary>
/// The Curve Optimizer offsets of <see cref="CpuCoMode.System"/>: the ones the BIOS started this CPU
/// with, relative to its factory curve like every offset. 0 on every core while they aren't known.
/// </summary>
internal static class SystemCurve
{
    /// <summary>The offsets' name in <see cref="SystemSettings"/>: one per core, in the topology's order.</summary>
    public const string Setting = "cpu-curve";

    private const string ReadCommand = "get-coper-options";
    private const int LargestOffset = 100;

    public static int[] Offsets(CpuTopology topology) => Parse(SystemSettings.Current[Setting], topology);

    /// <summary>A stored list as offsets; zeros when it isn't one for this layout.</summary>
    internal static int[] Parse(string? stored, CpuTopology topology)
    {
        int?[] offsets = (stored ?? "").Split(',')
            .Select(text => int.TryParse(text, out int offset) && IsOffset(offset) ? (int?)offset : null)
            .ToArray();
        return offsets.Length == topology.CoreCount && offsets.All(offset => offset is not null)
            ? offsets.Select(offset => offset!.Value).ToArray()
            : new int[topology.CoreCount];
    }

    /// <summary>Offsets as a custom curve's are shown, marked: "0 | -5 (System)", or "-5..0 (System)" when a CCD's cores differ.</summary>
    public static string Describe(IReadOnlyList<int> offsets, CpuTopology topology)
    {
        var ccds = topology.Cores.Zip(offsets, (core, offset) => (core.CcdIndex, offset))
            .GroupBy(x => x.CcdIndex, x => x.offset)
            .ToList();

        string text = ccds.Count == 0 ? "0"
            : ccds.All(ccd => ccd.Distinct().Count() == 1) ? string.Join(" | ", ccds.Select(ccd => $"{ccd.First():+0;-0;0}"))
            : $"{offsets.Min():+0;-0;0}..{offsets.Max():+0;-0;0}";
        return $"{text} ({LocalizationService.Get("System")})";
    }

    /// <summary>Records the offsets UCU is about to write, given as packed per-core arguments.</summary>
    public static void NoteWrite(IEnumerable<uint> coperArguments) =>
        SystemSettings.Current.NoteWrite(Setting, string.Join(",", coperArguments.Select(OffsetOf)));

    /// <summary>Records the one offset UCU is about to write to every core.</summary>
    public static void NoteWriteAll(uint coallArgument) =>
        SystemSettings.Current.NoteWrite(Setting,
            string.Join(",", Enumerable.Repeat(OffsetOf(coallArgument), MachineTopology.Current.CoreCount)));

    /// <summary>The offsets the CPU runs now; null when it can't say.</summary>
    public static string? Read() =>
        Family.TYPE == Family.ProcessorType.Amd_Apu && SmuAccess.Cpu is { } cpu ? Read(cpu, MachineTopology.Current) : null;

    internal static string? Read(IAmdSmuCapability cpu, CpuTopology topology)
    {
        try
        {
            return topology.CoreCount == 0
                ? null
                : string.Join(",", topology.Cores.Select(core =>
                    Answer(cpu.ReadCommandAsync(ReadCommand, PresetProfileApplier.BuildCoperArg(core.CcdIndex, core.IndexInCcd, 0)).GetAwaiter().GetResult())));
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogWarning($"[Curve Optimizer] the CPU's offsets could not be read: {ex.Message}");
            return null;
        }
    }

    /// <summary>The answer's first word: a signed offset, whose low 16 bits hold it in every width firmware uses.</summary>
    private static int Answer(uint[] words) =>
        words.Length > 0 && OffsetOf(words[0]) is var offset && IsOffset(offset)
            ? offset
            : throw new InvalidDataException($"unexpected answer [{string.Join(", ", words.Select(word => $"0x{word:X}"))}]");

    private static int OffsetOf(uint word) => unchecked((short)word);

    private static bool IsOffset(int value) => value is >= -LargestOffset and <= LargestOffset;
}