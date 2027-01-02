using System.Text.Json;
using OpenChassis.Contracts;
using OpenChassis.Core.Ec;
using OpenChassis.Vendors.Uniwill.Ec;
using OpenChassis.Core.Ec.Generated;

namespace OpenChassis.Engine.Tests;

/// <summary>
/// What the engine refuses before the EC or the firmware is touched: values outside a codec's
/// range (InvalidValue), firmware variables outside the allowlist and malformed parameters
/// (BadRequest). Every refusal leaves the write log empty.
/// </summary>
[Collection("EngineHostTiming")]
public sealed class RefusedWriteTests
{
    /// <summary>
    /// Trigger the gate (driver open + Activate handshake) and clear the log,
    /// so the Empty assertions below cover only what the tested call itself wrote
    /// (same idiom as the golden curve test).
    /// </summary>
    private static async Task PrimeGateAsync(EngineHostFixture host)
    {
        await host.Fan.GetStatusAsync();
        host.Fake.ClearLog();
    }

    // ---- NVRAM GUID allowlist ----------------------------------------------

    [Fact]
    public async Task SetNvramValue_ForeignGuid_IsRefused_StoreUntouched()
    {
        var nvram = new FakeFwNvramService();
        await using var host = await EngineHostFixture.StartAsync(
            configure: o => o with { FwNvramOverride = nvram });

        EngineException ex = await Assert.ThrowsAsync<EngineException>(
            () => host.Device.SetNvramValueAsync("BootOrder",
                "{8BE4DF61-93CA-11D2-AA0D-00E098032B8C}", new byte[] { 0x01 }));

        Assert.Equal(EngineErrorCode.BadRequest, ex.Code);
        Assert.Null(nvram.Read("BootOrder", "{8BE4DF61-93CA-11D2-AA0D-00E098032B8C}"));
    }

    [Fact]
    public async Task SetNvramValue_OemMagicGuid_Applies()
    {
        var nvram = new FakeFwNvramService();
        await using var host = await EngineHostFixture.StartAsync(
            configure: o => o with { FwNvramOverride = nvram });

        bool ok = await host.Device.SetNvramValueAsync(
            "OemMagicVariable", NvramWritePolicy.OemMagicVariableGuid, new byte[] { 42 });

        Assert.True(ok);
        Assert.Equal((byte)42, Assert.Single(nvram.Read("OemMagicVariable", NvramWritePolicy.OemMagicVariableGuid)!));
    }

    // ---- the codec Validate* seam is wired (report, don't clamp) -----

    [Fact]
    public async Task SemanticVerbs_OutOfRangeValues_AreReportedNotClamped()
    {
        (string Verb, string Json, string Why)[] cases =
        {
            ("power.set_power_limit", "{\"kind\":0,\"watts\":300}", "PL > 255 W"),
            ("power.set_power_limit", "{\"kind\":3,\"watts\":100}", "PL5 is not a host limit (0x0788 = cTGP offset)"),
            ("power.set_mode", "{\"mode\":7}", "mode outside 0-3"),
            ("power.apply_stock_mode", "{\"modeCase\":5}", "stock outside 0-2"),
            ("battery.set_mode", "{\"mode\":5}", "battery mode outside 0-2"),
        };

        await using var host = await EngineHostFixture.StartAsync();
        await PrimeGateAsync(host);

        foreach ((string verb, string json, string why) in cases)
        {
            JsonElement parameters = JsonDocument.Parse(json).RootElement.Clone();

            EngineException ex = await Assert.ThrowsAsync<EngineException>(
                () => host.Client.InvokeAsync<object>(verb, parameters));

            // The value is rejected, the register keeps its previous byte: nothing moved.
            Assert.True(ex.Code == EngineErrorCode.InvalidValue,
                $"{verb} ({why}) must be reported as InvalidValue, got {ex.Code}: {ex.Message}");
            Assert.Empty(host.Fake.Writes);
        }
    }

    [Fact]
    public async Task TccOffsetVerbs_AreGone_RatherThanWritingAFanPwmRegister()
    {
        // 0x0786 is a CPU TCC-offset control only on universal-fan-control systems; on
        // the RamFan1 layout our models use it is L1_PWM_DEFAULT_MYFAN3, and writing it
        // locked the CPU to 20 W. The verbs were removed, so the wire answer is
        // UnsupportedVerb and the EC is untouched.
        await using var host = await EngineHostFixture.StartAsync();
        await PrimeGateAsync(host);

        JsonElement parameters = JsonDocument.Parse("{\"value\":10}").RootElement.Clone();
        EngineException set = await Assert.ThrowsAsync<EngineException>(
            () => host.Client.InvokeAsync<object>("power.set_tcc_offset", parameters));
        EngineException get = await Assert.ThrowsAsync<EngineException>(
            () => host.Client.InvokeAsync<object>("power.get_tcc_offset", parameters));

        Assert.Equal(EngineErrorCode.UnsupportedVerb, set.Code);
        Assert.Equal(EngineErrorCode.UnsupportedVerb, get.Code);
        Assert.Empty(host.Fake.Writes);
    }

    [Fact]
    public async Task ApplyCpuPowerLimits_BadPl2_IsReported_BeforeTheActivationSequence()
    {
        await using var host = await EngineHostFixture.StartAsync();
        await PrimeGateAsync(host);

        EngineException ex = await Assert.ThrowsAsync<EngineException>(
            () => host.Power.ApplyCpuPowerLimitsAsync(80, 300));

        Assert.Equal(EngineErrorCode.InvalidValue, ex.Code);
        // No 0x0726/0x0727/0x0751 activation writes, no PL writes: validation
        // precedes the whole sequence, the EC is exactly as it was.
        Assert.Empty(host.Fake.Writes);
    }

    [Fact]
    public async Task ApplyCurve_NonAscendingTempSteps_IsRefused_EcUntouched()
    {
        await using var host = await EngineHostFixture.StartAsync();
        await PrimeGateAsync(host);

        var curve = new FanCurveDto { Name = "Custom", DutyPercentByZone = new int[] { 0, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 } };

        // Zone 2 == zone 1: the EC walks the tables in ascending order, so the
        // codec refuses the plateau instead of clamping it into the EC.
        EngineException ex = await Assert.ThrowsAsync<EngineException>(
            () => host.Fan.ApplyCurveAsync(curve, curve,
                new int[] { 0, 40, 40, 60, 70, 80, 90, 95, 100, 105 },
                new int[] { 0, 40, 40, 60, 70, 80, 90, 95, 100, 105 }));

        Assert.Equal(EngineErrorCode.InvalidValue, ex.Code);
        Assert.Empty(host.Fake.Writes);
    }

    [Fact]
    public async Task ApplySmartFanDuty_DecreasingTable_IsRefused_EcUntouched()
    {
        await using var host = await EngineHostFixture.StartAsync();
        await PrimeGateAsync(host);

        byte[] descending = { 0, 100, 90, 90, 90, 90, 90, 90, 90, 90, 90, 90, 90, 90, 90, 90 };

        EngineException ex = await Assert.ThrowsAsync<EngineException>(
            () => host.Fan.ApplySmartFanDutyAsync(descending, descending));

        Assert.Equal(EngineErrorCode.InvalidValue, ex.Code);
        Assert.Empty(host.Fake.Writes);
    }

    // ---- param shape: schema failures are BadRequest, never Internal -----------

    [Fact]
    public async Task MalformedParams_AreBadRequest()
    {
        (string Verb, string Json)[] cases =
        {
            ("power.set_mode", "{\"mode\":\"hot\"}"),              // wrong type
            ("fan.apply_smart_duty", "{\"cpuDuty\":{}}"),          // wrong shape
            ("device.set_nvram_value", "{\"guid\":{}}"),            // nested junk
        };

        await using var host = await EngineHostFixture.StartAsync();

        foreach ((string verb, string json) in cases)
        {
            JsonElement parameters = JsonDocument.Parse(json).RootElement.Clone();

            EngineException ex = await Assert.ThrowsAsync<EngineException>(
                () => host.Client.InvokeAsync<object>(verb, parameters));

            Assert.True(ex.Code == EngineErrorCode.BadRequest,
                $"{verb} with {json} must be BadRequest, got {ex.Code}");
        }
    }

    // ---- the field-debugging escape valve --------------------------------------

    [Fact]
    public async Task ReportOnlyGate_LogsAndAllows()
    {
        var nvram = new FakeFwNvramService();
        await using var reportOnly = await EngineHostFixture.StartAsync(
            configure: o => o with { NvramWriteGate = NvramWriteGateMode.ReportOnly, FwNvramOverride = nvram });

        const string foreignGuid = "{8BE4DF61-93CA-11D2-AA0D-00E098032B8C}";
        await reportOnly.Device.SetNvramValueAsync("Test", foreignGuid, new byte[] { 0x01 });
        Assert.Equal(new byte[] { 0x01 }, nvram.Read("Test", foreignGuid));
    }
}
