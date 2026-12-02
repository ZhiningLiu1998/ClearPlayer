using Larry.Appearance;
using Xunit;

namespace Larry.Appearance.Tests;

public sealed class GraphicsAdapterTests
{
    [Fact]
    public void BothObservedBasicRenderEntriesAreSoftwareEvenWithoutTheFlag()
    {
        // DXGI can expose WARP twice, with the software flag clear on the first entry.
        GraphicsAdapter[] adapters = [new(0x1414, 0x8C, 0, true), new(0x1414, 0x8C, 2, false)];

        Assert.All(adapters, adapter => Assert.True(GraphicsAdapters.IsSoftware(adapter)));
        Assert.Equal(GraphicsCapability.SoftwareOnly, GraphicsAdapters.Classify(adapters));
    }

    [Theory]
    [InlineData(2u)]
    [InlineData(3u)]
    public void TheSoftwareFlagDisqualifiesAnAdapterRegardlessOfVendor(uint flags)
    {
        var adapter = new GraphicsAdapter(0x10DE, 0x2684, flags, true);

        Assert.True(GraphicsAdapters.IsSoftware(adapter));
        Assert.Equal(GraphicsCapability.SoftwareOnly, GraphicsAdapters.Classify([adapter]));
    }

    [Theory]
    [InlineData(0x8086u, 0x9A49u)]
    [InlineData(0x10DEu, 0x2684u)]
    [InlineData(0x1002u, 0x73BFu)]
    public void IntegratedAndDiscreteHardwareRemainEligibleAlongsideWarp(uint vendor, uint device)
    {
        var hardware = new GraphicsAdapter(vendor, device, 0, true);

        Assert.False(GraphicsAdapters.IsSoftware(hardware));
        Assert.Equal(GraphicsCapability.Hardware, GraphicsAdapters.Classify([hardware]));
        Assert.Equal(GraphicsCapability.Hardware,
            GraphicsAdapters.Classify([new(0x1414, 0x8C, 0, false), new(0x1414, 0x8C, 2, false), hardware]));
    }

    [Theory]
    [InlineData(false, GraphicsCapability.SoftwareOnly)]
    [InlineData(true, GraphicsCapability.Hardware)]
    public void OnlyTheAdapterDrivingTheWindowsMonitorDeterminesEligibility(
        bool hardwareDrivesMonitor, GraphicsCapability expected)
    {
        // A compute GPU must not enable blur on a desktop driven by Basic Render Driver.
        GraphicsAdapter[] adapters =
        [
            new(0x10DE, 0x2684, 0, hardwareDrivesMonitor),
            new(0x1414, 0x8C, 0, !hardwareDrivesMonitor)
        ];

        Assert.Equal(expected, GraphicsAdapters.Classify(adapters));
    }

    [Fact]
    public void MissingOrEmptyEnumerationDoesNotAssertHardwareSupport()
    {
        Assert.Equal(GraphicsCapability.Unknown, GraphicsAdapters.Classify(null));
        Assert.Equal(GraphicsCapability.Unknown, GraphicsAdapters.Classify([]));
        Assert.Equal(GraphicsCapability.Unknown,
            GraphicsAdapters.Classify([new(0x10DE, 0x2684, 0, false)]));
    }
}
