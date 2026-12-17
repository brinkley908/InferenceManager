using InferenceManager.UI.Controls;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Regression tests for the ContextOccupancyCard occupancy indicator's
/// proportional fill-width computation. The indicator is rendered locally
/// (independent of any theme ProgressBar template); the fill width must be an
/// exact proportional representation of the 0–100 occupancy percentage against
/// the laid-out track width, and must degrade safely for unavailable or
/// not-yet-laid-out geometry.
/// </summary>
public sealed class ContextOccupancyIndicatorTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    [InlineData(50)]
    [InlineData(80)]
    [InlineData(90)]
    [InlineData(95)]
    [InlineData(100)]
    public void FillWidthIsExactlyProportionalToTheOccupancyPercent(double percent)
    {
        const double trackWidth = 200;

        // 200 px track: every percentage maps to exactly percent/100 of the width.
        Assert.Equal(trackWidth * percent / 100.0, ContextOccupancyCard.CalculateFillWidth(percent, trackWidth));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-25)]
    public void FillWidthIsZeroForANonPositivePercent(double percent)
    {
        Assert.Equal(0, ContextOccupancyCard.CalculateFillWidth(percent, 200));
    }

    [Fact]
    public void FillWidthClampsAnOverfullPercentToTheTrackWidth()
    {
        const double trackWidth = 200;

        Assert.Equal(trackWidth, ContextOccupancyCard.CalculateFillWidth(150, trackWidth));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void FillWidthIsZeroUntilTheTrackIsLaidOut(double trackWidth)
    {
        // Before the first layout pass the track width is 0; the fill must stay 0
        // rather than producing NaN or an unbounded width.
        foreach (var percent in new[] { 0, 25, 50, 80, 90, 95, 100 })
        {
            Assert.Equal(0, ContextOccupancyCard.CalculateFillWidth(percent, trackWidth));
        }
    }

    [Fact]
    public void FillWidthIsZeroForUnavailableMeasurements()
    {
        Assert.Equal(0, ContextOccupancyCard.CalculateFillWidth(double.NaN, 200));
        Assert.Equal(0, ContextOccupancyCard.CalculateFillWidth(50, double.NaN));
        Assert.Equal(0, ContextOccupancyCard.CalculateFillWidth(50, double.PositiveInfinity));
        Assert.Equal(0, ContextOccupancyCard.CalculateFillWidth(double.NaN, double.NaN));
    }
}