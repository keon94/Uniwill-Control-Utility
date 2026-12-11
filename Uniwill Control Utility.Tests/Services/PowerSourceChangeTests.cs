using UCU.Core.Power;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class PowerSourceChangeTests
{
    private static PowerSourceChange Change(PowerSourceKind? previous, PowerSourceKind source) =>
        new(new PowerSourceSequencer().Observe(source), previous, PowerSourceTrigger.Charger);

    [Fact]
    public void ALineEdge_IsBatteryToACharger_OrBack_NotASwapBetweenChargers()
    {
        Assert.True(Change(PowerSourceKind.Battery, PowerSourceKind.UsbC).IsLineEdge);
        Assert.True(Change(PowerSourceKind.Ac, PowerSourceKind.Battery).IsLineEdge);
        Assert.False(Change(PowerSourceKind.Ac, PowerSourceKind.UsbC).IsLineEdge);
        Assert.False(Change(null, PowerSourceKind.Ac).IsLineEdge); // the first reading has no edge
    }

    [Fact]
    public void ANewSource_IsAnyChangeOfSource_IncludingTheFirstReading()
    {
        Assert.True(Change(PowerSourceKind.Ac, PowerSourceKind.UsbC).IsNewSource);
        Assert.True(Change(null, PowerSourceKind.Ac).IsNewSource);
        Assert.False(Change(PowerSourceKind.UsbC, PowerSourceKind.UsbC).IsNewSource);
    }
}
