using InferenceManager.Core;

namespace InferenceManager.Tests;

public class MetricFormatTests
{
    [Fact]
    public void NullMeasurementsRenderAsPlaceholder()
    {
        Assert.Equal("—", MetricFormat.FormatPercent(null));
        Assert.Equal("—", MetricFormat.FormatRate(null));
        Assert.Equal("—", MetricFormat.FormatMegabytes(null));
        Assert.Equal("—", MetricFormat.FormatMemoryPair(null, null));
        Assert.Equal("—", MetricFormat.FormatTokenPair(null, null));
        Assert.Equal("—", MetricFormat.FormatSlotPair(null, null));
        Assert.Equal("—", MetricFormat.FormatState(ServerState.Unknown));
        Assert.Equal("—", MetricFormat.OrNotAvailable(null));
        Assert.Equal("—", MetricFormat.OrNotAvailable("   "));
    }

    [Fact]
    public void FormatPercentFormatsInvariantly()
    {
        Assert.Equal("42.3 %", MetricFormat.FormatPercent(42.34));
        Assert.Equal("0 %", MetricFormat.FormatPercent(0));
    }

    [Fact]
    public void FormatMegabytesScalesToGigabytes()
    {
        Assert.Equal("512 MB", MetricFormat.FormatMegabytes(512));
        Assert.Equal("12 GB", MetricFormat.FormatMegabytes(12 * 1024));
        Assert.Equal("1.5 GB", MetricFormat.FormatMegabytes(1536));
    }

    [Fact]
    public void FormatMemoryPairShowsUsedAndTotal()
    {
        Assert.Equal("5.2 GB / 12 GB", MetricFormat.FormatMemoryPair(5.2 * 1024, 12 * 1024));
        Assert.Equal("512 MB / —", MetricFormat.FormatMemoryPair(512, null));
    }

    [Fact]
    public void FormatRateAppendsUnits()
    {
        Assert.Equal("58.9 tok/s", MetricFormat.FormatRate(58.9));
    }

    [Fact]
    public void FormatTokenPairShowsUsedAndCapacity()
    {
        Assert.Equal("19,459 / 98,304 tokens", MetricFormat.FormatTokenPair(19459, 98304));
        Assert.Equal("—", MetricFormat.FormatTokenPair(null, 0));
    }

    [Fact]
    public void FormatSlotPairShowsActiveAndTotal()
    {
        Assert.Equal("2 / 4", MetricFormat.FormatSlotPair(2, 4));
    }

    [Fact]
    public void FormatStateMapsLifecycleStates()
    {
        Assert.Equal("Stopped", MetricFormat.FormatState(ServerState.Stopped));
        Assert.Equal("Running", MetricFormat.FormatState(ServerState.Running));
        Assert.Equal("Failed", MetricFormat.FormatState(ServerState.Failed));
    }
}