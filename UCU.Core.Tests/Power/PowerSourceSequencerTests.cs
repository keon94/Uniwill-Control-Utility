using UCU.Core.Power;

namespace UCU.Core.Tests.Power;

/// <summary>
/// The charger-change sequencer. The field case it exists for (2026-12-10 22:57): unplug
/// at :33, replug at :37, and the battery handler's dGPU disable still landed at :41,
/// after the AC preset. A newer change of state must make every older handler's late
/// step stand down.
/// </summary>
public sealed class PowerSourceSequencerTests
{
    [Fact]
    public void FirstChange_IsCurrent_AndNotCancelled()
    {
        var sequencer = new PowerSourceSequencer();

        PowerSourceTicket battery = sequencer.Observe(PowerSourceKind.Battery);

        Assert.True(battery.IsCurrent);
        Assert.False(battery.Token.IsCancellationRequested);
        Assert.False(battery.OnAc);
        Assert.Same(battery, sequencer.Current);
    }

    [Fact]
    public void SameState_ReturnsTheSameTicket_SoTwoListenersDoNotCancelEachOther()
    {
        var sequencer = new PowerSourceSequencer();

        PowerSourceTicket automation = sequencer.Observe(PowerSourceKind.Ac);
        PowerSourceTicket watcher = sequencer.Observe(PowerSourceKind.Ac); // same StatusChange, or a battery-% one

        Assert.Same(automation, watcher);
        Assert.True(automation.IsCurrent);
        Assert.False(automation.Token.IsCancellationRequested);
    }

    [Fact]
    public void QuickReplug_SupersedesTheBatteryHandler()
    {
        var sequencer = new PowerSourceSequencer();

        PowerSourceTicket unplug = sequencer.Observe(PowerSourceKind.Battery);
        PowerSourceTicket replug = sequencer.Observe(PowerSourceKind.Ac);

        Assert.False(unplug.IsCurrent);
        Assert.True(unplug.Token.IsCancellationRequested);
        Assert.True(replug.IsCurrent);
        Assert.Equal(unplug.Generation + 1, replug.Generation);

        // The battery handler's late dGPU step asks before it runs: stale whatever the line says.
        Assert.False(unplug.Holds(liveOnAc: true));
        Assert.False(unplug.Holds(liveOnAc: false));
        Assert.True(replug.Holds(liveOnAc: true));
    }

    [Fact]
    public void QuickUnplug_SupersedesTheAcHandler_TheReverseCase()
    {
        var sequencer = new PowerSourceSequencer();

        PowerSourceTicket plug = sequencer.Observe(PowerSourceKind.Ac);
        PowerSourceTicket unplug = sequencer.Observe(PowerSourceKind.Battery);

        Assert.False(plug.Holds(liveOnAc: false));
        Assert.True(plug.Token.IsCancellationRequested);
        Assert.True(unplug.Holds(liveOnAc: false));
    }

    [Fact]
    public void Flapping_AcBatteryAc_LeavesOnlyTheNewestCurrent()
    {
        var sequencer = new PowerSourceSequencer();

        PowerSourceTicket first = sequencer.Observe(PowerSourceKind.Ac);
        PowerSourceTicket battery = sequencer.Observe(PowerSourceKind.Battery);
        PowerSourceTicket again = sequencer.Observe(PowerSourceKind.Ac);

        Assert.NotSame(first, again); // back to AC is a new change, not the old one revived
        Assert.False(first.IsCurrent);
        Assert.False(battery.IsCurrent);
        Assert.True(again.IsCurrent);
        Assert.True(first.Token.IsCancellationRequested);
        Assert.True(battery.Token.IsCancellationRequested);
        Assert.False(again.Token.IsCancellationRequested);
    }

    [Fact]
    public void ChargerSwap_SupersedesTheOlderCharger_ThoughTheLineStaysOnAc()
    {
        var sequencer = new PowerSourceSequencer();

        PowerSourceTicket adapter = sequencer.Observe(PowerSourceKind.Ac);
        PowerSourceTicket usbC = sequencer.Observe(PowerSourceKind.UsbC);

        Assert.True(usbC.OnAc);
        Assert.False(adapter.Holds(liveOnAc: true));
        Assert.True(adapter.Token.IsCancellationRequested);
        Assert.True(usbC.Holds(liveOnAc: true));
        Assert.Same(usbC, sequencer.Observe(PowerSourceKind.UsbC));
    }

    [Fact]
    public void CurrentTicket_DoesNotHold_WhenTheLiveLineDisagrees()
    {
        var sequencer = new PowerSourceSequencer();
        PowerSourceTicket ac = sequencer.Observe(PowerSourceKind.Ac);

        // 22:57:41: the line read battery while UCU still acted on the AC change. The step
        // belongs to the change the line is moving to.
        Assert.False(ac.Holds(liveOnAc: false));
        Assert.True(ac.Holds(liveOnAc: true));
        Assert.True(ac.Holds(liveOnAc: null)); // unreadable line: trust the ticket
    }

    [Fact]
    public void ConcurrentChanges_EndWithExactlyOneCurrentTicket()
    {
        var sequencer = new PowerSourceSequencer();
        var tickets = new System.Collections.Concurrent.ConcurrentBag<PowerSourceTicket>();

        Parallel.For(0, 1000, i => tickets.Add(sequencer.Observe(i % 2 == 0 ? PowerSourceKind.Ac : PowerSourceKind.Battery)));

        PowerSourceTicket[] current = tickets.Where(t => t.IsCurrent).Distinct().ToArray();
        Assert.Same(sequencer.Current, Assert.Single(current));
        Assert.All(tickets.Where(t => !t.IsCurrent), t => Assert.True(t.Token.IsCancellationRequested));
    }
}
