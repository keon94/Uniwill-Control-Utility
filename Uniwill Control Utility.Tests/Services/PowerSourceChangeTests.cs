using UCU.Core.Power;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class PowerSourceChangeTests
{
    private static PowerSourceChange Change(PowerSourceKind? previous, PowerSourceKind source) =>
        new(new PowerSourceSequencer().Observe(source), previous);

    [Fact]
    public void ALineEdge_IsBatteryToACharger_OrBack()
    {
        Assert.True(Change(PowerSourceKind.Battery, PowerSourceKind.Ac).IsLineEdge);
        Assert.True(Change(PowerSourceKind.Ac, PowerSourceKind.Battery).IsLineEdge);
        Assert.False(Change(PowerSourceKind.Ac, PowerSourceKind.Ac).IsLineEdge); // a battery-% StatusChange
        Assert.False(Change(null, PowerSourceKind.Ac).IsLineEdge); // the first reading has no edge
    }
}
