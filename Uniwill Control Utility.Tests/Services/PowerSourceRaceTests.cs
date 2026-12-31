using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UCU.Core.Power;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The charger race of 2026-12-10 22:57: unplug at :33 (Office (Low Power), CO 0, 35 W),
/// replug at :37 (Turbo (Efficient), 125/150 W, CO −40/−25), then at :41 the battery
/// handler's dGPU disable and an EC write clamped to 40 W from a line that read battery.
/// Deep CO stayed live under the clamp and the machine hard-reset.
///
/// The decisions are unit-tested in UCU.Core (PowerSourceSequencer, PresetPowerPlan,
/// PresetArbiterPolicy). These tests cover the command the applier writes for a plan, and
/// pin the wiring in the WPF handlers that has no headless seam.
/// </summary>
public sealed class PowerSourceRaceTests
{
    private const long Mb = 1024L * 1024L;

    private static CpuTopology TwoByEight() =>
        CpuTopologyReader.Build(
            Enumerable.Range(0, 16).Select(i => (0b11UL << (i * 2), true)),
            new List<(ulong, long)> { (0x0000_FFFFUL, 96 * Mb), (0xFFFF_0000UL, 32 * Mb) });

    [Fact]
    public void BatteryFallback_WritesTheStockCurveBeforeTheClampedLimits()
    {
        PresetPowerPlan plan = PresetPowerPlan.For(125, 150, onBattery: false, 40).Recheck(liveOnBattery: true);

        string[] tokens = PresetProfileApplier.BuildBatteryFallbackCommand(plan, TwoByEight())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, tokens.Length);
        Assert.StartsWith("--set-coper-batch=", tokens[0], StringComparison.Ordinal);
        uint[] args = tokens[0].Substring("--set-coper-batch=".Length).Split(',').Select(uint.Parse).ToArray();
        Assert.Equal(16, args.Length);
        Assert.All(args, arg => Assert.Equal(0u, arg & 0xFFFFF)); // CO 0 on every core
        Assert.Equal("--slow-limit=40000", tokens[1]);
        Assert.Equal("--fast-limit=40000", tokens[2]);
    }

    [Fact]
    public void MoveCurveAheadOfLimits_PutsTheCurveFirst_AndKeepsTheRestInOrder()
    {
        var parts = new List<string>
        {
            "--NVIDIA-Clocks=0-0-0-95-0",
            "--slow-limit=35000", "--fast-limit=35000", "--tctl-temp=95", "--cHTC-temp=95",
            "--set-coall=0",
        };

        PresetProfileApplier.MoveCurveAheadOfLimits(parts, limitsAt: 1, curveAt: 5);

        Assert.Equal(new[]
        {
            "--NVIDIA-Clocks=0-0-0-95-0",
            "--set-coall=0",
            "--slow-limit=35000", "--fast-limit=35000", "--tctl-temp=95", "--cHTC-temp=95",
        }, parts);
    }

    [Fact]
    public void Applier_DecidesThePowerStateOnce_AndHandsThatPlanToTheEcWrite()
    {
        string applier = ReadAppFile("Services", "PresetProfileApplier.cs");
        string core = Section(applier, "private static async Task ApplyTuningCoreAsync", "/// <summary>");

        Assert.Contains("PlanFor(preset)", core, StringComparison.Ordinal);
        Assert.Contains("BuildTuningCommand(preset, plan, parts)", core, StringComparison.Ordinal);
        Assert.Contains("ApplyEcCpuLimitsAsync(plan)", core, StringComparison.Ordinal);

        // The EC write re-reads the line and resets the curve before a clamp the CO was not written for.
        string ec = Section(applier, "internal static async Task ApplyEcCpuLimitsAsync", "/// <summary>");
        int recheck = ec.IndexOf("applied.Recheck(", StringComparison.Ordinal);
        int reset = ec.IndexOf("BuildBatteryFallbackCommand(", StringComparison.Ordinal);
        int write = ec.IndexOf("ec.ApplyCpuPowerLimitsAsync(", StringComparison.Ordinal);
        Assert.True(recheck >= 0 && recheck < reset && reset < write);
        // No second, independent reading of the line inside the EC write.
        Assert.DoesNotContain("SystemInformation.PowerStatus", ec, StringComparison.Ordinal);
    }

    [Fact]
    public void ChargerHandler_ActsOnOneReadingAndOneTicket()
    {
        string handler = Section(
            ReadAppFile("Views", "Windows", "MainWindow.xaml.cs"),
            "private async void HandlePowerSourceChange",
            "static string lastAppliedState");

        // The monitor's ticket, not a reading of its own.
        Assert.Contains("PowerSourceTicket change = e.Ticket;", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("PowerSource.Changes.Observe(", handler, StringComparison.Ordinal);
        // The shared static is never re-read to choose a branch after an await, and the
        // source's choices are read once.
        Assert.DoesNotContain("statuscode ==", handler, StringComparison.Ordinal);
        Assert.Equal(1, Count(handler, "PowerStateSettings.For(change.Source)"));

        // Its steps: the preset queues with the change's token; the GPU step carries the guard.
        string steps = Section(
            ReadAppFile("Views", "Windows", "MainWindow.xaml.cs"),
            "private static async Task<bool> ApplyAutomationPresetAsync",
            "private static async Task<bool> ApplyRefreshRateAsync");
        Assert.Contains("TranslatePresetAsync(Settings.Default.CommandString, choices.Preset, intent, change.Token)", steps, StringComparison.Ordinal);
        Assert.Equal(1, Count(steps, "stillWanted: () => PowerSource.StillHolds(change, \"GPU power saving\")"));
        Assert.Equal(1, Count(steps, "catch (OperationCanceledException)"));
    }

    [Fact]
    public void WatcherReapply_SharesTheTicket()
    {
        string hub = ReadAppFile("Services", "WatcherHubService.cs");

        Assert.Contains("ReapplyPresetForPowerEdgeAsync(e.Ticket)", hub, StringComparison.Ordinal);
        Assert.Contains("change.Token).ConfigureAwait(false);", hub, StringComparison.Ordinal);
    }

    [Fact]
    public void DgpuToggle_AsksTheGuardAfterTheSlowStatusRead_BeforeTheMutation()
    {
        string source = ReadAppFile("Scripts", "GPUs", "NVIDIA", "GpuPowerSaving.cs");

        foreach (string handler in new[] { "DisableDgpuAsync", "EnableDgpuAsync" })
        {
            string body = Section(source, $"public static async Task<bool> {handler}", "\n        }");

            int read = body.IndexOf("GetDgpuPnpStatus()", StringComparison.Ordinal);
            int guard = body.IndexOf("StopIfNoLongerWanted(stillWanted", StringComparison.Ordinal);
            int mutation = body.IndexOf("Devices.SetDgpuEnabledAsync", StringComparison.Ordinal);

            Assert.True(read >= 0 && read < guard && guard < mutation, handler);
            // The cancellation must reach the caller, not end in the method's own catch-all.
            Assert.Contains("catch (Exception ex) when (ex is not OperationCanceledException)", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void GpuSwitches_RunOneAtATime_WaitOutTheCooldown_AndAskAgainBeforeThePrompt()
    {
        string source = ReadAppFile("Scripts", "GPUs", "NVIDIA", "GpuPowerSaving.cs");

        string apply = Section(source, "public static async Task ApplyAsync", "\n        }");
        int turn = apply.IndexOf("OneSwitchAtATime.WaitAsync()", StringComparison.Ordinal);
        int work = apply.IndexOf("ApplyInTurnAsync(mode, stillWanted)", StringComparison.Ordinal);
        Assert.True(turn >= 0 && turn < work && work < apply.IndexOf("OneSwitchAtATime.Release()", StringComparison.Ordinal));

        foreach (string handler in new[] { "DisableDgpuAsync", "EnableDgpuAsync" })
        {
            string body = Section(source, $"public static async Task<bool> {handler}", "\n        }");

            // Giving up during the cooldown left the dGPU off after a quick replug.
            Assert.Contains("await GpuInteropGuard.WaitUntilSettledAsync()", body, StringComparison.Ordinal);
            int engine = body.IndexOf("Devices.SetDgpuEnabledAsync", StringComparison.Ordinal);
            int guard = body.LastIndexOf("StopIfNoLongerWanted(stillWanted", StringComparison.Ordinal);
            Assert.True(engine < guard && guard < body.IndexOf("ElevatedProcess.", StringComparison.Ordinal), handler);
        }
    }

    private static int Count(string text, string value)
    {
        int count = 0;
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static string Section(string source, string start, string end)
    {
        int from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"Could not find {start}.");
        int to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, $"Could not find the end of {start}.");
        return source.Substring(from, to - from);
    }

    private static string ReadAppFile(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepositoryRoot(), "Uniwill Control Utility" }.Concat(parts).ToArray()));

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "Uniwill Control Utility")) &&
                File.Exists(Path.Combine(directory.FullName, "Uniwill Control Utility.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root not found from " + AppContext.BaseDirectory);
    }
}
