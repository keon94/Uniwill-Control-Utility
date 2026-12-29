using UCU.Core.Ec;
using UCU.Hardware.Ec;

namespace UCU.Hardware.Tests;

/// <summary>
/// Who runs the fans survives a repeated handshake. After a resume the engine writes the
/// handshake again, and with it default fan tables: the fans then ran those until the next preset
/// apply (field, 2026-12-29).
/// </summary>
public sealed class EcEngineFanOwnerTests
{
    private const byte CustomTables = EcEngine.ENABLE_UNIVERSAL_FAN_CTRL;
    private static readonly EcFanCurveSpec Curve = new("Quiet", new[] { 0, 25, 25, 25, 25, 25, 28, 39, 65, 100, 100 });

    private static (EcEngine Engine, FakeEcTransport Transport) CreateEngine()
    {
        var transport = new FakeEcTransport();
        var engine = new EcEngine(transport, EcPlatform.Amd);
        engine.Initialize();
        engine.InitializeEc();
        transport.ClearLog();
        return (engine, transport);
    }

    private static void Resume(EcEngine engine, FakeEcTransport transport)
    {
        engine.ResetActivation();
        transport.ClearLog();
        engine.InitializeEc();
    }

    [Fact]
    public void HandingBack_StopsTheTablesBeforeTheSplit_AndKeepsThePerformanceMode()
    {
        var (engine, transport) = CreateEngine();
        transport.Preset(EcEngine.REG_MANUAL_FAN_CTRL, (byte)(EcEngine.FAN_PROFILE_OFFICE | EcEngine.FAN_MODE_BOOST));

        engine.RestoreAutoFanControl();

        Assert.Equal(0, transport.Read(EcEngine.REG_AP_OEM_6) & CustomTables);
        Assert.Equal(0, transport.Read(EcEngine.REG_UNIVERSAL_FAN_CTRL) & EcEngine.SPLIT_TABLES);
        Assert.True(transport.LastWriteIndex(EcEngine.REG_AP_OEM_6) < transport.FirstWriteIndex(EcEngine.REG_UNIVERSAL_FAN_CTRL));
        Assert.Equal(EcEngine.FAN_PROFILE_OFFICE, transport.Read(EcEngine.REG_MANUAL_FAN_CTRL));
    }

    [Fact]
    public void AfterAResume_TheFirmwareStillRunsTheFans()
    {
        var (engine, transport) = CreateEngine();
        engine.RestoreAutoFanControl();

        Resume(engine, transport);

        Assert.Equal(0, transport.Read(EcEngine.REG_AP_OEM_6) & CustomTables);
    }

    [Fact]
    public void AfterAResume_TheCurveRunsAgain()
    {
        var (engine, transport) = CreateEngine();
        engine.ApplyFanCurve(Curve, Curve);
        byte[] duties = transport.TableAt(EcEngine.REG_CPU_FAN_SPEED_TABLE);

        Resume(engine, transport);

        Assert.Equal(duties, transport.TableAt(EcEngine.REG_CPU_FAN_SPEED_TABLE));
        Assert.Equal(CustomTables, transport.Read(EcEngine.REG_AP_OEM_6) & CustomTables);
    }

    [Fact]
    public void ACurveAfterTheFirmware_TurnsTheTablesOnAgain()
    {
        var (engine, transport) = CreateEngine();
        engine.RestoreAutoFanControl();

        engine.ApplyFanCurve(Curve, Curve);

        Assert.Equal(CustomTables, transport.Read(EcEngine.REG_AP_OEM_6) & CustomTables);
        Assert.Equal(EcEngine.SPLIT_TABLES, transport.Read(EcEngine.REG_UNIVERSAL_FAN_CTRL) & EcEngine.SPLIT_TABLES);
    }
}