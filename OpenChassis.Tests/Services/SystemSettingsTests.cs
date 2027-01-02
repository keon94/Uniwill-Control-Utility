using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenChassis.Contracts.Capabilities;
using OpenChassis.Storage;
using OpenChassis.Services;

namespace OpenChassis.Tests.Services;

/// <summary>The machine's own settings: read once per boot, and never mistaken for OpenChassis'.</summary>
public sealed class SystemSettingsTests
{
    private const long Mb = 1024L * 1024L;

    private static readonly CpuTopology TwoByTwo = CpuTopologyReader.Build(
        Enumerable.Range(0, 4).Select(i => (0b11UL << (i * 2), true)),
        new List<(ulong, long)> { (0x0FUL, 96 * Mb), (0xF0UL, 32 * Mb) });

    private readonly IConfigStore _store = new SqliteConfigStore(Path.Combine(Path.GetTempPath(), $"openchassis-{Guid.NewGuid():N}.db"));
    private string? _hardware;

    [Fact]
    public void AFreshInstall_TakesWhatItFinds_AndKeepsItForTheBoot()
    {
        _hardware = "-20";
        SystemSettings first = Start("1", firstRun: true);
        Assert.Equal("-20", first["x"]);

        Write(first, "-30");
        Assert.Equal("-20", Start("1")["x"]); // the app restarted
    }

    [Fact]
    public void AnUpdate_WaitsForTheNextBoot_AsTheValueMayBeOpenChassiss()
    {
        _hardware = "-30";
        SystemSettings updated = Start("1");
        Assert.Null(updated["x"]);
        Write(updated, "0");

        _hardware = "-20"; // the BIOS's again
        Assert.Equal("-20", Start("2")["x"]);
    }

    [Fact]
    public void AValueOfOpenChassissThatOutlivedTheReboot_IsNotTheSystems()
    {
        _hardware = "5";
        Write(Start("1", firstRun: true), "100");
        Assert.Equal("5", Start("2")["x"]);

        _hardware = "10"; // changed outside OpenChassis
        Assert.Equal("10", Start("3")["x"]);

        _hardware = null; // unreadable: the last known stays
        Assert.Equal("10", Start("4")["x"]);
    }

    [Fact]
    public void TheCurveReadsBack_RelativeToFactory_InTheCustomFormat()
    {
        Assert.Equal("0,0,0,0", SystemCurve.Read(new Cpu(), TwoByTwo));

        string? bios = SystemCurve.Read(new Cpu { [0x10000000] = 0xFFFFFFEC, [0x10100000] = 0xFFFEC }, TwoByTwo); // sign-extended, and 20 bits
        Assert.Equal("0,0,-20,-20", bios);
        Assert.Equal("0 | -20 (System)", Describe(bios));
        Assert.Equal("-5..+3 (System)", Describe("0,-5,3,0"));

        Assert.Null(SystemCurve.Read(new Cpu { [0x00100000] = 0x7FFF }, TwoByTwo)); // no offset
        Assert.Equal("0 | 0 (System)", Describe(null));
        Assert.Equal("0 | 0 (System)", Describe("-20,-20")); // another layout's
    }

    private static string Describe(string? stored) => SystemCurve.Describe(SystemCurve.Parse(stored, TwoByTwo), TwoByTwo);

    private SystemSettings Start(string boot, bool firstRun = false)
    {
        var settings = new SystemSettings(_store, () => boot, new Dictionary<string, Func<string?>> { ["x"] = () => _hardware }) { FirstRun = firstRun };
        settings.EnsureCaptured();
        return settings;
    }

    private void Write(SystemSettings settings, string value)
    {
        settings.NoteWrite("x", value);
        _hardware = value;
    }

    /// <summary>Answers each core's query with its entry, or 0.</summary>
    private sealed class Cpu : Dictionary<uint, uint>, IAmdSmuCapability
    {
        public Task<uint[]> ReadCommandAsync(string name, uint value, CancellationToken cancellationToken = default)
        {
            Assert.Equal("get-coper-options", name);
            return Task.FromResult(new[] { this.GetValueOrDefault(value), 0u, 0u, 0u, 0u, 0u });
        }

        public Task<int> ExecuteCommandAsync(string name, uint value, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> ExecuteCoperBatchAsync(IReadOnlyList<uint> values, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}