using System.Text.Json;
using TmrOverlay.App.Overlays.TrackMap;
using TmrOverlay.Core.TrackMaps;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class TrackMapPitRejoinRenderingTests
{
    [Fact]
    public void SharedCircleFixtureRendersAWrappedRangeAndKeepsItSeparateFromActualCars()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "fixtures", "screenshot-scenarios", "track-map-pit-rejoin.json");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var fixture = JsonSerializer.Deserialize<TrackMapPitRejoinRenderModel>(File.ReadAllText(path), options)!;
        var view = TrackMapOverlayViewModel.Empty with
        {
            IsAvailable = true,
            Markers = [new(42, 0.96d, IsFocus: true, ClassColorHex: "#00E8FF", Position: 4, TrackSurface: 3)],
            PitRejoin = fixture.Evidence
        };
        var model = TrackMapRenderModel.FromViewModel(view);
        Assert.Single(model.Markers);
        Assert.Equal(42, model.Markers[0].CarIdx);

        var actual = Assert.IsType<TrackMapPitRejoinRenderModel>(model.PitRejoin);
        Assert.Equal(4, actual.Primitives.Count);
        Assert.Equal(fixture.Evidence, actual.Evidence);
        for (var i = 0; i < fixture.Primitives.Count; i++)
        {
            var expected = fixture.Primitives[i];
            var primitive = actual.Primitives[i];
            Assert.Equal(expected.Kind, primitive.Kind);
            Assert.Equal(expected.Closed, primitive.Closed);
            Assert.Equal(expected.StrokeWidth, primitive.StrokeWidth);
            Assert.Equal(expected.Stroke, primitive.Stroke);
            Assert.Equal(expected.Fill, primitive.Fill);
            Assert.Equal(expected.Points.Count, primitive.Points.Count);
            foreach (var (expectedPoint, actualPoint) in expected.Points.Zip(primitive.Points))
            {
                Assert.Equal(expectedPoint.X, actualPoint.X, 6);
                Assert.Equal(expectedPoint.Y, actualPoint.Y, 6);
            }
        }

        var range = actual.Primitives[1].Points;
        Assert.True(range[0].X < 180d && range[^1].X > 180d);
        Assert.All(range, point => Assert.InRange(point.Y, 19d, 29d));
        Assert.Null(TrackMapRenderModel.FromViewModel(view with { IsAvailable = false }).PitRejoin);
        Assert.Null(TrackMapRenderModel.FromViewModel(view with { PitRejoin = null }).PitRejoin);
        Assert.Null(TrackMapRenderModel.FromViewModel(view with { Mode = TrackMapModes.Rings }).PitRejoin);
    }

    [Fact]
    public void SingleEvidencePointRendersOnlyTheDiamond()
    {
        var projection = new TrackMapPitRejoinProjection(0.5d, null, null, 5d, 5d, 30d, "measured fixture");
        var model = TrackMapPitRejoinRenderModel.From(projection,
            progress => new TrackMapRenderPoint(progress * 100d, 100d));
        Assert.NotNull(model);
        Assert.Equal(2, model.Primitives.Count);
        Assert.All(model.Primitives, primitive => Assert.True(primitive.Closed));
    }
}
