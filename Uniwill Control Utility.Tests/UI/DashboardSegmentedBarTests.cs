using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Tests.UI;

public sealed class DashboardSegmentedBarTests
{
    [Theory]
    [InlineData(0, 100, 20, 0)]
    [InlineData(1, 100, 20, 0)]
    [InlineData(5, 100, 20, 1)]
    [InlineData(35, 100, 20, 7)]
    [InlineData(50, 100, 20, 10)]
    [InlineData(100, 100, 20, 20)]
    [InlineData(120, 100, 20, 20)]
    [InlineData(-5, 100, 20, 0)]
    [InlineData(1, 9, 9, 1)] // GPU power states, one segment each
    [InlineData(4, 9, 9, 4)]
    [InlineData(5, 9, 9, 5)]
    [InlineData(7, 9, 9, 7)]
    [InlineData(9, 9, 9, 9)]
    public void CalculateActiveSegments_ClampsAndFloorsProportion(
        double value,
        double maximum,
        int segments,
        int expected)
    {
        Assert.Equal(expected, SegmentedBar.CalculateActiveSegments(value, maximum, segments));
    }

    [Fact]
    public void CalculateActiveSegments_InvalidScale_ReturnsZero()
    {
        Assert.Equal(0, SegmentedBar.CalculateActiveSegments(50, 0, 20));
        Assert.Equal(0, SegmentedBar.CalculateActiveSegments(50, 100, 0));
    }
}
