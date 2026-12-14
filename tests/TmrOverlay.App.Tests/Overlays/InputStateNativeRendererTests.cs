using System.Drawing;
using TmrOverlay.App.Overlays.DesignV2;
using TmrOverlay.App.Overlays.InputState;
using Xunit;
using InputGeometry = TmrOverlay.App.Overlays.OverlayGeometryContractValues.InputState;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class InputStateNativeRendererTests
{
    [Theory]
    [InlineData(520, 260)]
    [InlineData(312, 156)]
    public void BuildLayout_GraphAndRailFitAtNormalAndCompactSizes(int width, int height)
    {
        var content = InputStateNativeRenderer.ContentBounds(new RectangleF(0, 0, width, height));
        var layout = LayoutFor(content, hasGraph: true, hasRail: true);
        var graph = Assert.IsType<DesignV2LayoutRect>(layout.Graph);
        var rail = Assert.IsType<DesignV2LayoutRect>(layout.Rail);

        Assert.Equal(content.Left, graph.X);
        Assert.Equal(content.Right, rail.X + rail.Width, precision: 3);
        Assert.Equal(InputGeometry.GraphRailGap, rail.X - (graph.X + graph.Width), precision: 3);
        Assert.All(layout.Items, item =>
        {
            Assert.InRange(item.Bounds.X, rail.X, rail.X + rail.Width - item.Bounds.Width + 0.001f);
            Assert.InRange(item.Bounds.Y, rail.Y, rail.Y + rail.Height - item.Bounds.Height + 0.001f);
        });
        Assert.Equal(
            ["Throttle", "Brake", "Clutch", "SteeringWheel", "Gear", "Speed"],
            layout.Items.Select(item => item.Kind));
        var brake = Assert.Single(layout.Items, item => item.Kind == "Brake");
        Assert.Equal("ABS 66%", brake.Text);
        Assert.Equal(
            ["throttle", "brake", "clutch", "brake-abs"],
            layout.TraceSeries.Select(series => series.Kind));
    }

    [Fact]
    public void BuildLayout_GraphOnlyUsesContentWidthWithoutRailItems()
    {
        var content = InputStateNativeRenderer.ContentBounds(new RectangleF(0, 0, 380, 260));
        var layout = LayoutFor(content, hasGraph: true, hasRail: false);

        Assert.Equal(
            new DesignV2LayoutRect(content.X, content.Y, content.Width, content.Height),
            Assert.IsType<DesignV2LayoutRect>(layout.Graph));
        Assert.Null(layout.Rail);
        Assert.Empty(layout.Items);
        Assert.Equal(3, layout.GridLines.Count);
    }

    [Fact]
    public void BuildLayout_RailOnlyCentersControlsWithoutTraceGeometry()
    {
        var content = InputStateNativeRenderer.ContentBounds(new RectangleF(0, 0, 276, 260));
        var layout = LayoutFor(content, hasGraph: false, hasRail: true);
        var rail = Assert.IsType<DesignV2LayoutRect>(layout.Rail);

        Assert.Equal(content.Left + content.Width / 2f, rail.X + rail.Width / 2f, precision: 3);
        Assert.Null(layout.Graph);
        Assert.Equal(6, layout.Items.Count);
        Assert.Empty(layout.TraceSeries);
        Assert.Empty(layout.GridLines);
    }

    private static DesignV2LayoutInputs LayoutFor(RectangleF content, bool hasGraph, bool hasRail)
    {
        var body = new DesignV2InputsBody(
            Throttle: 0.35d,
            Brake: 0.66d,
            Clutch: 0.1d,
            SteeringWheelAngle: 0.2d,
            SpeedMetersPerSecond: 25d,
            Gear: 3,
            SpeedText: "90 km/h",
            GearText: "3",
            SteeringText: "+11 deg",
            BrakeAbsActive: true,
            ShowThrottleTrace: hasGraph,
            ShowBrakeTrace: hasGraph,
            ShowClutchTrace: hasGraph,
            IsAvailable: true,
            ShowThrottle: hasRail,
            ShowBrake: hasRail,
            ShowClutch: hasRail,
            ShowSteering: hasRail,
            ShowGear: hasRail,
            ShowSpeed: hasRail,
            HasGraph: hasGraph,
            HasRail: hasRail,
            HasContent: hasGraph || hasRail,
            Trace:
            [
                new InputStateTracePoint(0.16d, 0.27d, 0.11d, false),
                new InputStateTracePoint(0.35d, 0.66d, 0.10d, true)
            ]);

        return Assert.IsType<DesignV2LayoutInputs>(InputStateNativeRenderer.BuildLayout(content, body).Inputs);
    }
}
