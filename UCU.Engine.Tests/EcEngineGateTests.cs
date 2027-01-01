using UCU.Contracts;
using UCU.Contracts.Capabilities;
using UCU.Core.Ec;
using UCU.Core.Ec.Generated;
using UCU.Vendors.Uniwill.Ec;

namespace UCU.Engine.Tests;

/// <summary>
/// The gate activates the EC once, again when told to (after a resume, or when the EC dropped
/// manual control; EcSupervisionPolicyTests covers when), and closes it with the engine.
/// </summary>
public sealed class EcEngineGateTests
{
    [Fact]
    public void Invalidate_ReRunsTheActivationHandshake_AndOnlyThen()
    {
        var transport = new FakeEcTransport();
        using var gate = new EcEngineGate(() => new UniwillEc(transport, EcPlatform.Amd));
        gate.Acquire();
        int afterFirst = transport.WritesAt(EcVault.REG_FAN_CURVE_PARAM_7C7).Count;
        Assert.True(afterFirst > 0, "the first Acquire must run the handshake");

        gate.Acquire();
        Assert.Equal(afterFirst, transport.WritesAt(EcVault.REG_FAN_CURVE_PARAM_7C7).Count);

        gate.Invalidate();
        gate.Acquire();

        Assert.Equal(afterFirst * 2, transport.WritesAt(EcVault.REG_FAN_CURVE_PARAM_7C7).Count);
    }

    [Fact]
    public async Task StoppingTheEngine_ClosesTheEc()
    {
        var transport = new FakeEcTransport();
        await using (var host = await EngineHostFixture.StartAsync(transport: transport))
            await host.Fan.GetStatusAsync();

        Assert.True(transport.Disposed);
    }
}
