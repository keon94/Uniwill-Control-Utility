using System;
using System.Buffers.Binary;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class DiskMonitorTests
{
    [Fact]
    public void Parse_ReadsTheNvmeHealthLog()
    {
        byte[] log = new byte[DiskHealth.LogSize];
        BinaryPrimitives.WriteUInt16LittleEndian(log.AsSpan(1), 323);
        log[3] = 100;
        log[5] = 1;
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(48), 76_953_125);
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(128), 863);
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(144), 176);

        DiskHealth health = DiskHealth.Parse(log);

        Assert.Equal((50, 100, 99, false), (health.Temperature, health.SparePercent, health.RemainingPercent, health.HasWarning));
        Assert.Equal(39.4, health.WrittenTerabytes, 3);
        Assert.Equal((863, 176, 0), (health.PowerOnHours, health.UnsafeShutdowns, health.MediaErrors));
    }

    [Fact]
    public void Parse_PastItsRatedEndurance_HasNothingLeft()
    {
        byte[] log = new byte[DiskHealth.LogSize];
        log[0] = 0b100;
        log[5] = 130;

        DiskHealth health = DiskHealth.Parse(log);

        Assert.Equal(0, health.RemainingPercent);
        Assert.True(health.HasWarning);
    }

    [Fact]
    public void LoadBetween_GivesTheRatesSinceTheLastReading()
    {
        var last = new DiskCounters(BytesRead: 1000, BytesWritten: 500, IdleTime: 0, QueryTime: 0);
        var now = new DiskCounters(5000, 1500, IdleTime: 15_000_000, QueryTime: 2 * TimeSpan.TicksPerSecond);

        Assert.Equal(new DiskLoad(2000, 500, 25), DiskMonitor.LoadBetween(last, now));
    }

    [Fact]
    public void LoadBetween_AfterAPauseOrAReset_IsNoLoad()
    {
        var last = new DiskCounters(1000, 1000, 0, 0);

        Assert.Equal(default, DiskMonitor.LoadBetween(last, last with { BytesRead = 9000, QueryTime = TimeSpan.TicksPerMinute }));
        Assert.Equal(default, DiskMonitor.LoadBetween(last, last with { BytesRead = 0, QueryTime = TimeSpan.TicksPerSecond }));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1e7, 50)]
    [InlineData(1.4e10, 100)]
    public void SpeedOnBar_GivesEachTenfoldTheSameLength(double speed, double expected) =>
        Assert.Equal(expected, DiskControl.SpeedOnBar(speed), 3);
}