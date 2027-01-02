using OpenChassis.Core.Ec;
using OpenChassis.Hardware.Ec;using OpenChassis.Vendors.Uniwill.Ec; using OpenChassis.Core.Ec.Generated;

namespace OpenChassis.Hardware.Tests;

/// <summary>
/// Who runs the fans survives a repeated handshake. After a resume the engine writes the
/// handshake again, and with it default fan tables: the fans then ran those until the next preset
/// apply (field, 2026-12-29).
/// </summary>
public sealed class UniwillEcFanOwnerTests
{
    private const byte CustomTables = EcVault.ENABLE_UNIVERSAL_FAN_CTRL;
    private static readonly EcFanCurveSpec Curve = new("Quiet", new[] { 0, 25, 25, 25, 25, 25, 28, 39, 65, 100, 100 });

    private static (UniwillEc Engine, FakeEcTransport Transport) CreateEngine()
    {
        var transport = new FakeEcTransport();
        var engine = new UniwillEc(transport, EcPlatform.Amd);
        engine.Open();
        engine.Activate();
        transport.ClearLog();
        return (engine, transport);
    }

    private static void Resume(UniwillEc engine, FakeEcTransport transport)
    {
        engine.ResetActivation();
        transport.ClearLog();
        engine.Activate();
    }

    [Fact]
    public void HandingBack_StopsTheTablesBeforeTheSplit_AndKeepsThePerformanceMode()
    {
        var (engine, transport) = CreateEngine();
        transport.Preset(EcVault.REG_MANUAL_FAN_CTRL, (byte)(EcVault.FAN_PROFILE_OFFICE | EcVault.FAN_MODE_BOOST));

        engine.RestoreAutoFanControl();

        Assert.Equal(0, transport.Read(EcVault.REG_AP_OEM_6) & CustomTables);
        Assert.Equal(0, transport.Read(EcVault.REG_UNIVERSAL_FAN_CTRL) & EcVault.SPLIT_TABLES);
        Assert.True(transport.LastWriteIndex(EcVault.REG_AP_OEM_6) < transport.FirstWriteIndex(EcVault.REG_UNIVERSAL_FAN_CTRL));
        Assert.Equal(EcVault.FAN_PROFILE_OFFICE, transport.Read(EcVault.REG_MANUAL_FAN_CTRL));
    }

    [Fact]
    public void AfterAResume_TheFirmwareStillRunsTheFans()
    {
        var (engine, transport) = CreateEngine();
        engine.RestoreAutoFanControl();

        Resume(engine, transport);

        Assert.Equal(0, transport.Read(EcVault.REG_AP_OEM_6) & CustomTables);
    }

    [Fact]
    public void AfterAResume_TheCurveRunsAgain()
    {
        var (engine, transport) = CreateEngine();
        engine.ApplyFanCurve(Curve, Curve);
        byte[] duties = transport.TableAt(EcVault.REG_CPU_FAN_SPEED_TABLE);

        Resume(engine, transport);

        Assert.Equal(duties, transport.TableAt(EcVault.REG_CPU_FAN_SPEED_TABLE));
        Assert.Equal(CustomTables, transport.Read(EcVault.REG_AP_OEM_6) & CustomTables);
    }

    [Fact]
    public void ACurveAfterTheFirmware_TurnsTheTablesOnAgain()
    {
        var (engine, transport) = CreateEngine();
        engine.RestoreAutoFanControl();

        engine.ApplyFanCurve(Curve, Curve);

        Assert.Equal(CustomTables, transport.Read(EcVault.REG_AP_OEM_6) & CustomTables);
        Assert.Equal(EcVault.SPLIT_TABLES, transport.Read(EcVault.REG_UNIVERSAL_FAN_CTRL) & EcVault.SPLIT_TABLES);
    }
}