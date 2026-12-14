using TmrOverlay.App.History;
using TmrOverlay.App.Overlays.BrowserSources;
using TmrOverlay.App.Overlays.Content;
using TmrOverlay.App.Overlays.Relative;
using TmrOverlay.App.Overlays.Standings;
using TmrOverlay.App.Overlays.DesignV2;
using TmrOverlay.App.Overlays.TrackMap;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Settings;
using TmrOverlay.Core.Telemetry.Live;
using TmrOverlay.Core.TrackMaps;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class TrackMapMarkerPolicyTests
{
    [Fact]
    public void ShouldRenderTimingMarker_HidesRaceOpponentUntilItHasTakenGrid()
    {
        var pending = Row(carIdx: 12, hasTakenGrid: false);
        var racing = pending with { HasTakenGrid = true };

        Assert.False(TrackMapMarkerPolicy.ShouldRenderTimingMarker(pending, isFocus: false, OverlaySessionKind.Race));
        Assert.True(TrackMapMarkerPolicy.ShouldRenderTimingMarker(racing, isFocus: false, OverlaySessionKind.Race));
    }

    [Theory]
    [InlineData("Practice")]
    [InlineData("Qualifying")]
    [InlineData("Offline Testing")]
    public void ShouldRenderTimingMarker_AllowsOpenSessionOpponentWithoutTakenGrid(string sessionType)
    {
        Assert.True(TrackMapMarkerPolicy.ShouldRenderTimingMarker(
            Row(carIdx: 12, hasTakenGrid: false),
            isFocus: false,
            OverlayAvailabilityEvaluator.ClassifySession(sessionType)));
    }

    [Fact]
    public void ShouldRenderTimingMarker_KeepsFocusMarkerWhenLocalProgressIsReal()
    {
        Assert.True(TrackMapMarkerPolicy.ShouldRenderTimingMarker(
            Row(carIdx: 10, hasTakenGrid: false),
            isFocus: true,
            OverlaySessionKind.Race));
    }

    [Fact]
    public void TrackMapMarkers_HideRaceOpponentBeforeGrid()
    {
        var snapshot = TimingSnapshot("Race", [Row(carIdx: 12, hasTakenGrid: false)]);

        Assert.Empty(TrackMapOverlayViewModel.BuildMarkers(snapshot));
    }

    [Fact]
    public void TrackMapMarkers_RenderPracticeOpponentWithoutTakenGrid()
    {
        var marker = Assert.Single(TrackMapOverlayViewModel.BuildMarkers(
            TimingSnapshot("Practice", [Row(carIdx: 12, hasTakenGrid: false)])));

        Assert.Equal(12, marker.CarIdx);
        Assert.False(marker.IsFocus);
    }

    [Fact]
    public void ShouldRenderFocusSampleMarker_HidesLocalPitRoadFallbackButAllowsRemoteFocus()
    {
        var localPit = Sample(focusCarIdx: 10, playerCarIdx: 10, onPitRoad: true, playerTrackSurface: 1);
        var remoteFocus = Sample(focusCarIdx: 12, playerCarIdx: 10, onPitRoad: true, playerTrackSurface: 1);
        var localOnTrack = Sample(focusCarIdx: 10, playerCarIdx: 10, onPitRoad: false, playerTrackSurface: 3);

        Assert.False(TrackMapMarkerPolicy.ShouldRenderFocusSampleMarker(localPit));
        Assert.True(TrackMapMarkerPolicy.ShouldRenderFocusSampleMarker(remoteFocus));
        Assert.True(TrackMapMarkerPolicy.ShouldRenderFocusSampleMarker(localOnTrack));
    }

    [Fact]
    public void DesignV2TrackMapMarkers_DoNotInventScoringOnlyStartingGridDots()
    {
        var snapshot = LiveTelemetrySnapshot.Empty with
        {
            Models = LiveRaceModels.Empty with
            {
                Scoring = LiveScoringModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Partial,
                    Source = LiveScoringSource.StartingGrid,
                    Rows =
                    [
                        ScoringRow(carIdx: 10, position: 1, isFocus: true),
                        ScoringRow(carIdx: 11, position: 2, isFocus: false)
                    ]
                }
            }
        };

        var markers = DesignV2LiveOverlayForm.BuildTrackMapMarkers(snapshot);

        Assert.Empty(markers);
    }

    [Fact]
    public void TrackMapRenderModel_UsesGeneratedGeometryAndNativeFocusLabel()
    {
        var viewModel = new TrackMapOverlayViewModel(
            Title: "Track Map",
            Status: "live",
            Source: "source: live position telemetry",
            IsAvailable: true,
            Markers:
            [
                new TrackMapOverlayMarker(10, 0.25d, IsFocus: true, ClassColorHex: null, Position: 5),
                new TrackMapOverlayMarker(11, 0.50d, IsFocus: false, ClassColorHex: "#FFDA59", Position: 12)
            ],
            Sectors:
            [
                new LiveTrackSectorSegment(0, 0d, 0.5d, LiveTrackSectorHighlights.PersonalBest),
                new LiveTrackSectorSegment(1, 0.5d, 1d, LiveTrackSectorHighlights.None)
            ],
            ShowSectorBoundaries: true,
            InternalOpacity: 0.88d,
            IncludeUserMaps: true,
            TrackMap: TestTrackMapDocument());

        var renderModel = TrackMapRenderModel.FromViewModel(viewModel);

        Assert.Equal("generated", renderModel.MapKind);
        Assert.Contains(renderModel.Primitives, primitive => primitive.Kind == "path" && primitive.Fill is not null);
        Assert.True(renderModel.Primitives.Count(primitive => primitive.Kind == "line") >= 4);

        var focus = Assert.Single(renderModel.Markers, marker => marker.IsFocus);
        Assert.Equal("5", focus.Label);

        var opponent = Assert.Single(renderModel.Markers, marker => !marker.IsFocus);
        Assert.Equal(255, opponent.Fill.Red);
        Assert.Equal(218, opponent.Fill.Green);
        Assert.Equal(89, opponent.Fill.Blue);
        Assert.Equal(245, opponent.Fill.Alpha);
        Assert.Equal("12", opponent.Label);
        Assert.True(opponent.LabelFontSize < focus.LabelFontSize);
        Assert.True(opponent.Radius < focus.Radius);
    }

    [Fact]
    public void TrackMapMarkers_CompleteV2ReferenceFromLatestSampleWhenTimingRowsAreUnavailable()
    {
        var snapshot = LiveTelemetrySnapshot.Empty with
        {
            LatestSample = Sample(
                focusCarIdx: 10,
                playerCarIdx: 10,
                onPitRoad: false,
                playerTrackSurface: 3)
        };

        var marker = Assert.Single(TrackMapOverlayViewModel.BuildMarkers(snapshot));

        Assert.Equal(10, marker.CarIdx);
        Assert.True(marker.IsFocus);
        Assert.Equal(0.20d, marker.LapDistPct, precision: 6);
        Assert.Equal(3, marker.TrackSurface);
    }

    [Fact]
    public void TrackMapMarkers_PreserveSpectatedFocusClassColorAndPosition()
    {
        var snapshot = LiveTelemetrySnapshot.Empty with
        {
            Models = LiveRaceModels.Empty with
            {
                Reference = LiveReferenceModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    PlayerCarIdx = 10,
                    FocusCarIdx = 12,
                    FocusIsPlayer = false,
                    HasExplicitNonPlayerFocus = true,
                    LapDistPct = 0.58d,
                    TrackSurface = 3
                },
                Timing = LiveTimingModel.Empty with
                {
                    FocusCarIdx = 12,
                    FocusRow = Row(carIdx: 12, hasTakenGrid: false) with
                    {
                        IsPlayer = false,
                        IsFocus = true,
                        LapDistPct = 0.58d,
                        CarClassColorHex = "#FFDA59",
                        ClassPosition = 7,
                        OverallPosition = 13,
                        TrackSurface = 3
                    },
                    OverallRows =
                    [
                        Row(carIdx: 12, hasTakenGrid: false) with
                        {
                            IsPlayer = false,
                            IsFocus = true,
                            LapDistPct = 0.58d,
                            CarClassColorHex = "#FFDA59",
                            ClassPosition = 7,
                            OverallPosition = 13,
                            TrackSurface = 3
                        }
                    ]
                }
            }
        };

        var marker = Assert.Single(TrackMapOverlayViewModel.BuildMarkers(snapshot));

        Assert.True(marker.IsFocus);
        Assert.False(marker.IsPlayerFocus);
        Assert.Equal("#FFDA59", marker.ClassColorHex);
        Assert.Equal(7, marker.Position);
        Assert.Equal(0.58d, marker.LapDistPct, precision: 6);
    }

    [Fact]
    public void TrackMapMarkers_PreserveSpectatedFocusWhenPositionsAreUnavailable()
    {
        var playerRow = Row(carIdx: 10, hasTakenGrid: true) with
        {
            IsFocus = false,
            CarClassColorHex = "#00AEEF",
            ClassPosition = null,
            OverallPosition = null,
            CarClass = 2523,
            LapDistPct = 0.40d,
            TrackSurface = 3
        };
        var focusRow = Row(carIdx: 12, hasTakenGrid: false) with
        {
            IsPlayer = false,
            IsFocus = true,
            LapDistPct = 0.58d,
            CarClassColorHex = "#FFDA59",
            ClassPosition = null,
            OverallPosition = null,
            CarClass = 4011,
            TrackSurface = 3
        };
        var snapshot = LiveTelemetrySnapshot.Empty with
        {
            Models = LiveRaceModels.Empty with
            {
                Reference = LiveReferenceModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    PlayerCarIdx = 10,
                    FocusCarIdx = 12,
                    FocusIsPlayer = false,
                    HasExplicitNonPlayerFocus = true,
                    LapDistPct = 0.58d,
                    TrackSurface = 3
                },
                Timing = LiveTimingModel.Empty with
                {
                    FocusCarIdx = 12,
                    FocusRow = focusRow,
                    OverallRows = [playerRow, focusRow]
                }
            }
        };

        var markers = TrackMapOverlayViewModel.BuildMarkers(snapshot);

        var focus = Assert.Single(markers, marker => marker.IsFocus);
        Assert.Equal(12, focus.CarIdx);
        Assert.False(focus.IsPlayerFocus);
        Assert.Equal("#FFDA59", focus.ClassColorHex);
        Assert.Null(focus.Position);

        var renderModel = TrackMapRenderModel.FromViewModel(ViewModel(markers, Sectors: []));
        var renderedFocus = Assert.Single(renderModel.Markers, marker => marker.IsFocus);
        var renderedPlayer = Assert.Single(renderModel.Markers, marker => marker.CarIdx == 10);
        Assert.True(renderedFocus.Radius > renderedPlayer.Radius);
        Assert.True(IsColor(renderedFocus.Fill, red: 255, green: 218, blue: 89));
    }

    [Fact]
    public void TrackMapMarkers_DoNotBorrowStaleTimingFocusForReferenceMarker()
    {
        var snapshot = LiveTelemetrySnapshot.Empty with
        {
            Models = LiveRaceModels.Empty with
            {
                Reference = LiveReferenceModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    PlayerCarIdx = 10,
                    FocusCarIdx = 12,
                    FocusIsPlayer = false,
                    HasExplicitNonPlayerFocus = true,
                    LapDistPct = 0.58d,
                    TrackSurface = 3
                },
                Timing = LiveTimingModel.Empty with
                {
                    FocusCarIdx = 10,
                    FocusRow = Row(carIdx: 10, hasTakenGrid: true) with
                    {
                        CarClassColorHex = "#00AEEF",
                        ClassPosition = 2,
                        OverallPosition = 4
                    }
                }
            }
        };

        var marker = Assert.Single(TrackMapOverlayViewModel.BuildMarkers(snapshot));

        Assert.Equal(12, marker.CarIdx);
        Assert.True(marker.IsFocus);
        Assert.Null(marker.ClassColorHex);
        Assert.Null(marker.Position);
    }

    [Fact]
    public void TrackMapMarkers_MakeReferenceFocusAuthoritativeOverStaleTimingAndScoringRows()
    {
        var staleLmp2 = Row(carIdx: 21, hasTakenGrid: true) with
        {
            IsPlayer = false,
            IsFocus = true,
            CarClassName = "LMP2",
            CarClassColorHex = "#A66CFF",
            OverallPosition = 5,
            ClassPosition = 3,
            CarClass = 2002,
            LapDistPct = 0.20d
        };
        var focusGt3 = Row(carIdx: 12, hasTakenGrid: true) with
        {
            IsPlayer = false,
            IsFocus = false,
            CarClassName = "GT3",
            CarClassColorHex = "#FFDA59",
            OverallPosition = 13,
            ClassPosition = 7,
            CarClass = 4098,
            LapDistPct = 0.58d
        };
        var snapshot = LiveTelemetrySnapshot.Empty with
        {
            Models = LiveRaceModels.Empty with
            {
                Reference = LiveReferenceModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    PlayerCarIdx = 10,
                    FocusCarIdx = 12,
                    FocusIsPlayer = false,
                    HasExplicitNonPlayerFocus = true,
                    LapDistPct = 0.58d,
                    TrackSurface = 3
                },
                Scoring = LiveScoringModel.Empty with
                {
                    Rows =
                    [
                        ScoringRow(carIdx: 21, position: 5, isFocus: true),
                        ScoringRow(carIdx: 12, position: 13, isFocus: false)
                    ]
                },
                Timing = LiveTimingModel.Empty with
                {
                    FocusCarIdx = 21,
                    FocusRow = staleLmp2,
                    OverallRows = [staleLmp2, focusGt3]
                }
            }
        };

        var markers = TrackMapOverlayViewModel.BuildMarkers(snapshot);

        var focus = Assert.Single(markers, marker => marker.IsFocus);
        var stale = Assert.Single(markers, marker => marker.CarIdx == 21);
        Assert.Equal(12, focus.CarIdx);
        Assert.False(stale.IsFocus);

        var rendered = TrackMapRenderModel.FromViewModel(ViewModel(markers, Sectors: [])).Markers;
        var renderedFocus = Assert.Single(rendered, marker => marker.CarIdx == 12);
        var renderedStale = Assert.Single(rendered, marker => marker.CarIdx == 21);
        Assert.True(renderedFocus.Radius > renderedStale.Radius);
    }

    [Fact]
    public void TrackMapRenderModel_UsesClassColorForSpectatedFocus()
    {
        var viewModel = ViewModel(
            Markers:
            [
                new TrackMapOverlayMarker(
                    12,
                    0.58d,
                    IsFocus: true,
                    ClassColorHex: "#FFDA59",
                    Position: 7,
                    TrackSurface: 3,
                    IsPlayerFocus: false)
            ],
            Sectors: []);

        var marker = Assert.Single(TrackMapRenderModel.FromViewModel(viewModel).Markers);

        Assert.True(marker.IsFocus);
        Assert.False(marker.IsPlayerFocus);
        Assert.Equal("7", marker.Label);
        Assert.True(IsColor(marker.Fill, red: 255, green: 218, blue: 89));
        Assert.Equal(245, marker.Fill.Alpha);
    }

    [Fact]
    public void TrackMapRenderModel_UsesClassColorForPlayerFocusAndWhiteFallback()
    {
        var viewModel = ViewModel(
            Markers:
            [
                new TrackMapOverlayMarker(
                    3,
                    0.58d,
                    IsFocus: true,
                    ClassColorHex: "#FFFFFF",
                    Position: 1,
                    TrackSurface: 3,
                    IsPlayerFocus: true),
                new TrackMapOverlayMarker(
                    4,
                    0.62d,
                    IsFocus: false,
                    ClassColorHex: null,
                    Position: 2,
                    TrackSurface: 3,
                    IsPlayerFocus: false)
            ],
            Sectors: []);

        var markers = TrackMapRenderModel.FromViewModel(viewModel).Markers;
        var playerFocus = Assert.Single(markers, marker => marker.CarIdx == 3);
        var fallback = Assert.Single(markers, marker => marker.CarIdx == 4);

        Assert.True(playerFocus.IsFocus);
        Assert.True(playerFocus.IsPlayerFocus);
        Assert.True(IsColor(playerFocus.Fill, red: 255, green: 255, blue: 255));
        Assert.Equal(245, playerFocus.Fill.Alpha);
        Assert.True(IsColor(fallback.Fill, red: 255, green: 255, blue: 255));
        Assert.Equal(245, fallback.Fill.Alpha);
    }

    [Fact]
    public void TrackMapRenderModel_UsesUniformNonFocusLabelRadius()
    {
        var viewModel = ViewModel(
            Markers:
            [
                new TrackMapOverlayMarker(10, 0.25d, IsFocus: true, ClassColorHex: null, Position: 5),
                new TrackMapOverlayMarker(11, 0.50d, IsFocus: false, ClassColorHex: "#FFDA59", Position: 4),
                new TrackMapOverlayMarker(12, 0.75d, IsFocus: false, ClassColorHex: "#A66CFF", Position: 12)
            ],
            Sectors: []);

        var renderModel = TrackMapRenderModel.FromViewModel(viewModel);

        var focus = Assert.Single(renderModel.Markers, marker => marker.IsFocus);
        var singleDigit = Assert.Single(renderModel.Markers, marker => marker.CarIdx == 11);
        var doubleDigit = Assert.Single(renderModel.Markers, marker => marker.CarIdx == 12);
        Assert.Equal(singleDigit.Radius, doubleDigit.Radius, precision: 6);
        Assert.True(focus.Radius > singleDigit.Radius);
    }

    [Fact]
    public void TrackMapRenderModel_KeepsUnpositionedNonFocusMarkersReadable()
    {
        var viewModel = ViewModel(
            Markers:
            [
                new TrackMapOverlayMarker(10, 0.25d, IsFocus: true, ClassColorHex: null, Position: null),
                new TrackMapOverlayMarker(11, 0.50d, IsFocus: false, ClassColorHex: "#FFDA59", Position: null),
                new TrackMapOverlayMarker(12, 0.75d, IsFocus: false, ClassColorHex: "#A66CFF", Position: 12)
            ],
            Sectors: []);

        var renderModel = TrackMapRenderModel.FromViewModel(viewModel);

        var focus = Assert.Single(renderModel.Markers, marker => marker.IsFocus);
        var unpositioned = Assert.Single(renderModel.Markers, marker => marker.CarIdx == 11);
        var positioned = Assert.Single(renderModel.Markers, marker => marker.CarIdx == 12);
        Assert.Null(unpositioned.Label);
        Assert.True(unpositioned.Radius > 4d);
        Assert.True(positioned.Radius >= unpositioned.Radius);
        Assert.True(focus.Radius > unpositioned.Radius);
    }

    [Fact]
    public void TrackMapRenderModel_ColorsBoundaryOnlyFromIndividualSectorHighlight()
    {
        var viewModel = ViewModel(
            Markers: [],
            Sectors:
            [
                new LiveTrackSectorSegment(
                    0,
                    0d,
                    0.33d,
                    LiveTrackSectorHighlights.BestLap,
                    BoundaryHighlight: LiveTrackSectorHighlights.PersonalBest),
                new LiveTrackSectorSegment(
                    1,
                    0.33d,
                    0.66d,
                    LiveTrackSectorHighlights.BestLap),
                new LiveTrackSectorSegment(
                    2,
                    0.66d,
                    1d,
                    LiveTrackSectorHighlights.BestLap)
            ]);

        var renderModel = TrackMapRenderModel.FromViewModel(viewModel);
        var boundaryLines = renderModel.Primitives
            .Where(primitive => primitive.Kind == "line" && Math.Abs(primitive.StrokeWidth - 2.2d) < 0.001d)
            .ToArray();

        Assert.Contains(boundaryLines, primitive => IsColor(primitive.Stroke, red: 80, green: 214, blue: 124));
        Assert.Contains(boundaryLines, primitive => IsColor(primitive.Stroke, red: 0, green: 232, blue: 255));
        Assert.DoesNotContain(boundaryLines, primitive => IsColor(primitive.Stroke, red: 182, green: 92, blue: 255));
    }

    [Fact]
    public void TrackMapRenderModelBuilder_FlashesNonFocusMarkerOnOffTrackTransition()
    {
        var builder = new TrackMapRenderModelBuilder();
        var startedAt = DateTimeOffset.Parse("2026-05-14T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

        _ = builder.Build(ViewModel(
            Markers:
            [
                new TrackMapOverlayMarker(10, 0.25d, IsFocus: true, ClassColorHex: null, Position: 5, TrackSurface: 3),
                new TrackMapOverlayMarker(11, 0.50d, IsFocus: false, ClassColorHex: "#62C7FF", Position: 12, TrackSurface: 3)
            ],
            Sectors: []), startedAt);

        var flashing = builder.Build(ViewModel(
            Markers:
            [
                new TrackMapOverlayMarker(10, 0.25d, IsFocus: true, ClassColorHex: null, Position: 5, TrackSurface: 0),
                new TrackMapOverlayMarker(11, 0.50d, IsFocus: false, ClassColorHex: "#62C7FF", Position: 12, TrackSurface: 0)
            ],
            Sectors: []), startedAt.AddMilliseconds(100));

        var focus = Assert.Single(flashing.Markers, marker => marker.IsFocus);
        Assert.False(IsColor(focus.Fill, red: 255, green: 218, blue: 89));
        var opponent = Assert.Single(flashing.Markers, marker => !marker.IsFocus);
        Assert.True(IsColor(opponent.Fill, red: 255, green: 218, blue: 89));
        Assert.Equal("off-track", opponent.AlertKind);
        Assert.NotNull(opponent.AlertRingStroke);
        Assert.True(opponent.AlertRingRadius > opponent.Radius);

        var expired = builder.Build(ViewModel(
            Markers:
            [
                new TrackMapOverlayMarker(10, 0.25d, IsFocus: true, ClassColorHex: null, Position: 5, TrackSurface: 0),
                new TrackMapOverlayMarker(11, 0.50d, IsFocus: false, ClassColorHex: "#62C7FF", Position: 12, TrackSurface: 0)
            ],
            Sectors: []), startedAt.AddSeconds(3));

        opponent = Assert.Single(expired.Markers, marker => !marker.IsFocus);
        Assert.False(IsColor(opponent.Fill, red: 255, green: 218, blue: 89));
        Assert.Null(opponent.AlertKind);
        Assert.Null(opponent.AlertRingStroke);
    }

    [Fact]
    public void LapGroups_UseSameClassProgressAcrossStartFinish()
    {
        var models = TimingSnapshot("Race",
        [
            Row(1, hasTakenGrid: true) with { LapCompleted = 6, LapDistPct = 0.02d },
            Row(71, hasTakenGrid: true) with { LapCompleted = 5, LapDistPct = 0.98d },
            Row(4, hasTakenGrid: true) with { LapCompleted = 4, LapDistPct = 0.75d },
            Row(5, hasTakenGrid: true) with { LapCompleted = 3, LapDistPct = 0.75d },
            Row(6, hasTakenGrid: true) with { OnPitRoad = true, TrackSurface = 2, LapCompleted = -1 },
            Row(7, hasTakenGrid: true) with { CarClass = 40, OnPitRoad = true, TrackSurface = 2 },
            Row(8, hasTakenGrid: false)
        ]).Models with
        {
            Reference = LiveReferenceModel.Empty with { FocusCarIdx = 71, ReferenceCarClass = 4098 },
            Scoring = LiveScoringModel.Empty with
            {
                Rows = [ScoringRow(1, position: 1, isFocus: false), ScoringRow(71, position: 3, isFocus: true)]
            }
        };

        var groups = LiveTrackMapLapGroups.From(models, OverlaySessionKind.Race);

        Assert.Equal(LiveTrackMapLapGroups.Ready, groups.State);
        Assert.Equal(1, groups.ClassLeaderCarIdx);
        Assert.Collection(groups.Cars!,
            car => Assert.Equal((1, 0, false, true), (car.CarIdx, car.LapsDown, car.IsFocus, car.IsClassLeader)),
            car => Assert.Equal((71, 0, true, false), (car.CarIdx, car.LapsDown, car.IsFocus, car.IsClassLeader)),
            car => Assert.Equal((4, 1, false, false), (car.CarIdx, car.LapsDown, car.IsFocus, car.IsClassLeader)));
        Assert.Equal(1, groups.TwoOrMoreLapsDownCount);
        Assert.Equal(1, groups.PitRoadCount);
    }

    [Fact]
    public void LapGroups_KeepPitRoadEvidenceWhenLeaderProgressIsUnknown()
    {
        var models = TimingSnapshot("Race",
        [
            Row(1, hasTakenGrid: true) with { LapCompleted = -1 },
            Row(10, hasTakenGrid: true) with { OnPitRoad = true, TrackSurface = 2 }
        ]).Models with
        {
            Reference = LiveReferenceModel.Empty with { FocusCarIdx = 10, ReferenceCarClass = 4098 },
            Scoring = LiveScoringModel.Empty with { Rows = [ScoringRow(1, position: 1, isFocus: false)] }
        };

        var groups = LiveTrackMapLapGroups.From(models, OverlaySessionKind.Race);

        Assert.Equal(LiveTrackMapLapGroups.WaitingForClassLeader, groups.State);
        Assert.Null(groups.Cars);
        Assert.True(groups.HasPitRoadEvidence);
        Assert.Equal(1, groups.PitRoadCount);
        Assert.True(groups.FocusOnPitRoad);
    }

    [Fact]
    public void RaceProgress_RejectsSplitStartFinishUpdateUntilLapCounterCatchesUp()
    {
        var tracker = new TrackMapRaceProgressTracker();
        var sample = Sample(focusCarIdx: 8, playerCarIdx: 63, onPitRoad: false, playerTrackSurface: -1);
        var car = Row(8, hasTakenGrid: true) with { LapCompleted = 0, LapDistPct = 0.966d };

        Assert.Null(tracker.Update(sample, [car]));

        var crossing = sample with
        {
            CapturedAtUtc = sample.CapturedAtUtc.AddMilliseconds(17),
            SessionTime = sample.SessionTime + 0.017d
        };
        var afterLine = car with { LapDistPct = 0.0025d };
        Assert.Equal(8, Assert.Single(tracker.Update(crossing, [afterLine])!));

        var confirmed = crossing with
        {
            CapturedAtUtc = crossing.CapturedAtUtc.AddMilliseconds(17),
            SessionTime = crossing.SessionTime + 0.017d
        };
        Assert.Null(tracker.Update(confirmed, [afterLine with { LapCompleted = 1 }]));
    }

    [Theory]
    [InlineData(TrackMapModes.Rings, "rings")]
    [InlineData(TrackMapModes.Rows, "rows")]
    public void AlternateMapLayouts_PreserveLapGroupLabelsAndShowFocusBeyondTwoLaps(string mode, string mapKind)
    {
        var groups = new LiveTrackMapLapGroups(LiveTrackMapLapGroups.Ready, IsRace: true,
            FocusCarIdx: 71, ClassLeaderCarIdx: 1, ClassName: "GT3", ClassLeaderCarNumber: "1",
            Cars:
            [
                new LiveTrackMapLapCar(1, 0.15d, 0, false, true, "1", null),
                new LiveTrackMapLapCar(2, 0.45d, 1, false, false, "2", null)
            ],
            PitRoadCount: 2, TwoOrMoreLapsDownCount: 1, FocusCarNumber: "71",
            FocusTwoOrMoreLapsDown: true, HasPitRoadEvidence: true);
        var view = ViewModel(Markers: [], Sectors: []) with { Mode = mode, LapGroups = groups };

        var render = TrackMapRenderModel.FromViewModel(view);

        Assert.Equal(mapKind, render.MapKind);
        Assert.Equal(new[] { 1, 2 }, render.Markers.Select(marker => marker.CarIdx).Order());
        Assert.DoesNotContain(render.Labels!, label => label.Text.Contains("Class leader", StringComparison.Ordinal));
        Assert.Contains(render.Labels!, label => label.Text == "Lead lap");
        Assert.Contains(render.Labels!, label => label.Text == "1 lap down");
        Assert.Contains(render.Labels!, label => label.Text == "Pit road · 2 cars");
        Assert.Contains(render.Labels!, label => label.Text == "2+ laps down · 1 car · Focus #71");
    }

    [Theory]
    [InlineData(TrackMapModes.Rings)]
    [InlineData(TrackMapModes.Rows)]
    public void AlternateMapLayouts_UseTheSameCarDotAsTrackMode(string mode)
    {
        var snapshot = PenaltySnapshot(0x00100000);
        var now = snapshot.LastUpdatedAtUtc!.Value;
        var settings = new OverlaySettings { Id = "track-map" };
        settings.SetBooleanOption(OverlayOptionKeys.TrackMapPenaltyBadgesEnabled, true);
        var track = TrackMapRenderModel.FromViewModel(TrackMapOverlayViewModel.From(snapshot, now, settings, null));
        TrackMapModes.Save(settings, mode);
        var alternate = TrackMapRenderModel.FromViewModel(TrackMapOverlayViewModel.From(snapshot, now, settings, null));

        var expected = Assert.Single(track.Markers, marker => marker.CarIdx == 10);
        var actual = Assert.Single(alternate.Markers, marker => marker.CarIdx == 10);
        Assert.Equal(expected with { X = actual.X, Y = actual.Y, PenaltyBadge = null }, actual with { PenaltyBadge = null });
        Assert.Equal(expected.PenaltyBadge?.Penalty, actual.PenaltyBadge!.Penalty);
    }

    [Theory]
    [InlineData(0x00100000, "repair", "Meatball", "R")]
    [InlineData(0x00010000, "black-flag", "Black flag", "B")]
    [InlineData(0x00020000, "disqualified", "Disqualified", "X")]
    [InlineData(0x00080000, "warning", "Warning", "!")]
    [InlineData(0x00110000, "repair", "Meatball", "R")]
    [InlineData(0x001A0000, "disqualified", "Disqualified", "X")]
    [InlineData(0x00000004, null, null, null)]
    [InlineData(0x00040000, null, null, null)]
    [InlineData(0, null, null, null)]
    [InlineData(null, null, null, null)]
    public void CurrentPerCarFlags_DecodeOnlyConfirmedPenaltyBits(int? flags, string? kind, string? label, string? symbol)
    {
        var snapshot = PenaltySnapshot(flags);
        var now = snapshot.LastUpdatedAtUtc!.Value;
        var penalty = CarRaceControlPenalty.ReadCurrent(snapshot, now, enabled: true)?.GetValueOrDefault(10);

        Assert.Equal(kind, penalty?.Kind);
        Assert.Equal(label, penalty?.Label);
        Assert.Equal(symbol, penalty?.Symbol);
        if (penalty is not null)
        {
            Assert.Equal(flags, penalty.SessionFlags);
            Assert.Equal("CarIdxSessionFlags", penalty.Source);
        }

        Assert.Null(CarRaceControlPenalty.ReadCurrent(snapshot, now, enabled: false));
        Assert.Null(CarRaceControlPenalty.ReadCurrent(snapshot with { HasFrameForCurrentContext = false }, now, enabled: true));
        Assert.Null(CarRaceControlPenalty.ReadCurrent(snapshot, now.AddSeconds(3), enabled: true));
    }

    [Theory]
    [InlineData(TrackMapModes.Track)]
    [InlineData(TrackMapModes.Rings)]
    [InlineData(TrackMapModes.Rows)]
    public void TrackMap_RendersOptInBadgeBesideClassColoredMarker(string mode)
    {
        var snapshot = PenaltySnapshot(0x00100000);
        var now = snapshot.LastUpdatedAtUtc!.Value;
        var settings = new OverlaySettings { Id = "track-map" };
        TrackMapModes.Save(settings, mode);
        var withoutBadges = TrackMapRenderModel.FromViewModel(TrackMapOverlayViewModel.From(snapshot, now, settings, null));
        var plain = Assert.Single(withoutBadges.Markers, marker => marker.CarIdx == 10);

        settings.SetBooleanOption(OverlayOptionKeys.TrackMapPenaltyBadgesEnabled, true);
        var withBadges = TrackMapRenderModel.FromViewModel(TrackMapOverlayViewModel.From(snapshot, now, settings, null));
        var marked = Assert.Single(withBadges.Markers, marker => marker.CarIdx == 10);
        var badge = Assert.IsType<TrackMapPenaltyBadge>(marked.PenaltyBadge);

        Assert.Equal("Meatball", badge.Penalty.Label);
        Assert.Equal(10, badge.Penalty.CarIdx);
        Assert.True(badge.Bounds.X > marked.X + marked.Radius);
        Assert.Equal(plain, marked with { PenaltyBadge = null });
        Assert.Null(Assert.Single(withBadges.Markers, marker => marker.CarIdx == 12).PenaltyBadge);
    }

    [Theory]
    [InlineData("standings")]
    [InlineData("relative")]
    public void PenaltyColumn_UsesOptInSettingsAndPreservesSourceInBrowserAndNativeModels(string overlayId)
    {
        var snapshot = PenaltySnapshot(0x00100000);
        var now = snapshot.LastUpdatedAtUtc!.Value;
        var settings = new ApplicationSettings();
        var overlay = settings.GetOrAddOverlay(overlayId, 800, 400);
        overlay.Enabled = true;
        var factory = new BrowserOverlayModelFactory(new SessionHistoryQueryService(new SessionHistoryOptions
        {
            Enabled = false,
            ResolvedUserHistoryRoot = Path.GetTempPath(),
            ResolvedBaselineHistoryRoot = Path.GetTempPath()
        }));

        Assert.True(factory.TryBuild(overlayId, snapshot, settings, now, out var disabled));
        Assert.DoesNotContain(disabled.Model.Columns, column => column.DataKey == OverlayContentColumnSettings.DataPenalty);

        var definition = overlayId == "standings" ? OverlayContentColumnSettings.Standings : OverlayContentColumnSettings.Relative;
        overlay.SetBooleanOption($"{overlayId}.content.{overlayId}.penalty.enabled", true);
        Assert.True(factory.TryBuild(overlayId, snapshot, settings, now, out var enabled));
        var browserColumn = Assert.Single(enabled.Model.Columns, column => column.DataKey == OverlayContentColumnSettings.DataPenalty);
        var browserColumnIndex = Array.IndexOf(enabled.Model.Columns.ToArray(), browserColumn);
        var browserRow = Assert.Single(enabled.Model.Rows, row => row.IsReference);
        Assert.Equal("Meatball", browserRow.Cells[browserColumnIndex]);
        Assert.Equal("CarIdxSessionFlags", browserRow.Penalty?.Source);

        var columns = OverlayContentColumnSettings.VisibleColumnsFor(overlay, definition, OverlaySessionKind.Practice);
        var table = overlayId == "standings"
            ? DesignV2LiveOverlayForm.StandingsTableBodyFrom(
                StandingsOverlayViewModel.From(snapshot, now, showPenalties: true), columns)
            : DesignV2LiveOverlayForm.RelativeTableBodyFrom(
                RelativeOverlayViewModel.From(snapshot, now, 2, 2, showPenalties: true), columns, 2, 2);
        var nativeRow = Assert.Single(table.Rows, row => row.IsReference);
        Assert.Equal(browserRow.Penalty, nativeRow.Penalty);
        Assert.Contains("Meatball", nativeRow.Values);

        var missing = snapshot with { LatestSample = snapshot.LatestSample! with { AllCars = null } };
        Assert.True(factory.TryBuild(overlayId, missing, settings, now, out var missingEvidence));
        Assert.All(missingEvidence.Model.Rows.Where(row => !row.IsClassHeader), row =>
        {
            Assert.Null(row.Penalty);
            Assert.Empty(row.Cells[browserColumnIndex]);
        });
    }

    private static LiveTelemetrySnapshot PenaltySnapshot(int? flags)
    {
        var snapshot = TimingSnapshot("Practice",
        [
            Row(10, hasTakenGrid: true) with { LapDistPct = 0.3d, ClassPosition = 1, OverallPosition = 1, BestLapTimeSeconds = 90d },
            Row(12, hasTakenGrid: true) with { LapDistPct = 0.7d, ClassPosition = 2, OverallPosition = 2, BestLapTimeSeconds = 92d }
        ]);
        var sample = Sample(10, 10, onPitRoad: false, playerTrackSurface: 3) with
        {
            SessionFlags = 0x00020000,
            AllCars =
            [
                new(10, 0, 0.3d, 25d, 25d, 1, 1, 4098, 3, false, SessionFlags: flags),
                new(12, 0, 0.7d, 34d, 34d, 2, 2, 4098, 3, false, SessionFlags: null)
            ]
        };
        return snapshot with
        {
            IsConnected = true,
            IsCollecting = true,
            LastUpdatedAtUtc = sample.CapturedAtUtc,
            HasFrameForCurrentContext = true,
            LatestSample = sample,
            Models = snapshot.Models with
            {
                IsLiveSampleModel = true,
                Reference = LiveReferenceModel.Empty with { FocusCarIdx = 10, ReferenceCarClass = 4098 }
            }
        };
    }

    private static LiveTimingRow Row(int carIdx, bool hasTakenGrid)
    {
        return new LiveTimingRow(
            CarIdx: carIdx,
            Quality: LiveModelQuality.Reliable,
            Source: "test",
            IsPlayer: carIdx == 10,
            IsFocus: carIdx == 10,
            IsOverallLeader: false,
            IsClassLeader: false,
            HasTiming: true,
            HasSpatialProgress: true,
            CanUseForRadarPlacement: hasTakenGrid,
            TimingEvidence: LiveSignalEvidence.Reliable("test"),
            SpatialEvidence: LiveSignalEvidence.Reliable("test"),
            RadarPlacementEvidence: LiveSignalEvidence.Reliable("test"),
            GapEvidence: LiveSignalEvidence.Reliable("test"),
            DriverName: $"Driver {carIdx}",
            TeamName: null,
            CarNumber: carIdx.ToString(),
            CarClassName: "GT3",
            CarClassColorHex: "#FFDA59",
            OverallPosition: carIdx,
            ClassPosition: carIdx,
            CarClass: 4098,
            LapCompleted: 0,
            LapDistPct: 0.25d,
            ProgressLaps: 0.25d,
            F2TimeSeconds: 25d,
            EstimatedTimeSeconds: 25d,
            LastLapTimeSeconds: null,
            BestLapTimeSeconds: null,
            GapSecondsToClassLeader: null,
            GapLapsToClassLeader: null,
            IntervalSecondsToPreviousClassRow: null,
            IntervalLapsToPreviousClassRow: null,
            DeltaSecondsToFocus: null,
            TrackSurface: 3,
            OnPitRoad: false,
            HasTakenGrid: hasTakenGrid);
    }

    private static LiveTelemetrySnapshot TimingSnapshot(string sessionType, IReadOnlyList<LiveTimingRow> rows)
    {
        return LiveTelemetrySnapshot.Empty with
        {
            Models = LiveRaceModels.Empty with
            {
                Session = LiveSessionModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    SessionType = sessionType
                },
                Timing = LiveTimingModel.Empty with
                {
                    HasData = true,
                    Quality = LiveModelQuality.Reliable,
                    OverallRows = rows
                }
            }
        };
    }

    private static LiveScoringRow ScoringRow(int carIdx, int position, bool isFocus)
    {
        return new LiveScoringRow(
            CarIdx: carIdx,
            OverallPositionRaw: position,
            ClassPositionRaw: position,
            OverallPosition: position,
            ClassPosition: position,
            CarClass: 4098,
            DriverName: $"Driver {carIdx}",
            TeamName: null,
            CarNumber: carIdx.ToString(),
            CarClassName: "GT3",
            CarClassColorHex: "#FFDA59",
            IsPlayer: isFocus,
            IsFocus: isFocus,
            IsReferenceClass: true,
            Lap: null,
            LapsComplete: null,
            LastLapTimeSeconds: null,
            BestLapTimeSeconds: null,
            ReasonOut: null,
            HasTakenGrid: false);
    }

    private static HistoricalTelemetrySample Sample(
        int focusCarIdx,
        int playerCarIdx,
        bool onPitRoad,
        int playerTrackSurface)
    {
        return new HistoricalTelemetrySample(
            CapturedAtUtc: DateTimeOffset.UtcNow,
            SessionTime: 10d,
            SessionTick: 1,
            SessionInfoUpdate: 1,
            IsOnTrack: true,
            IsInGarage: false,
            OnPitRoad: onPitRoad,
            PitstopActive: false,
            PlayerCarInPitStall: onPitRoad,
            FuelLevelLiters: 0d,
            FuelLevelPercent: 0d,
            FuelUsePerHourKg: 0d,
            SpeedMetersPerSecond: 0d,
            Lap: 0,
            LapCompleted: 0,
            LapDistPct: 0.20d,
            LapLastLapTimeSeconds: null,
            LapBestLapTimeSeconds: null,
            AirTempC: 20d,
            TrackTempCrewC: 24d,
            TrackWetness: 1,
            WeatherDeclaredWet: false,
            PlayerTireCompound: 0,
            PlayerCarIdx: playerCarIdx,
            FocusCarIdx: focusCarIdx,
            FocusLapCompleted: 0,
            FocusLapDistPct: 0.20d,
            PlayerTrackSurface: playerTrackSurface);
    }

    private static TrackMapOverlayViewModel ViewModel(
        IReadOnlyList<TrackMapOverlayMarker> Markers,
        IReadOnlyList<LiveTrackSectorSegment> Sectors,
        TrackMapDocument? TrackMap = null)
    {
        return new TrackMapOverlayViewModel(
            Title: "Track Map",
            Status: "live",
            Source: "source: live position telemetry",
            IsAvailable: true,
            Markers,
            Sectors,
            ShowSectorBoundaries: true,
            InternalOpacity: 0.88d,
            IncludeUserMaps: true,
            TrackMap);
    }

    private static bool IsColor(TrackMapRenderColor? color, int red, int green, int blue)
    {
        return color is { } actual
            && actual.Red == red
            && actual.Green == green
            && actual.Blue == blue;
    }

    private static TrackMapDocument TestTrackMapDocument()
    {
        return new TrackMapDocument(
            SchemaVersion: TrackMapDocument.CurrentSchemaVersion,
            GenerationVersion: TrackMapDocument.CurrentGenerationVersion,
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            Identity: new TrackMapIdentity(
                Key: "unit-test",
                TrackId: 1,
                TrackName: "Unit Test",
                TrackDisplayName: "Unit Test",
                TrackConfigName: "Road",
                TrackLengthKm: 4d,
                TrackVersion: null),
            RacingLine: new TrackMapGeometry(
                [
                    new TrackMapPoint(0d, 0d, 0d),
                    new TrackMapPoint(0.25d, 100d, 0d),
                    new TrackMapPoint(0.5d, 100d, 100d),
                    new TrackMapPoint(0.75d, 0d, 100d)
                ],
                Closed: true),
            PitLane: new TrackMapGeometry(
                [
                    new TrackMapPoint(0.1d, 10d, 10d),
                    new TrackMapPoint(0.2d, 40d, 10d)
                ],
                Closed: false),
            Quality: new TrackMapQuality(
                Confidence: TrackMapConfidence.High,
                CompleteLapCount: 2,
                SelectedPointCount: 4,
                BinCount: 4,
                MissingBinCount: 0,
                MissingBinPercent: 0d,
                ClosureMeters: 1d,
                LengthDeltaPercent: 0d,
                RepeatabilityMedianMeters: 0.5d,
                RepeatabilityP95Meters: 1d,
                PitLaneSampleCount: 2,
                PitLanePassCount: 1,
                PitLaneRepeatabilityP95Meters: 1d,
                Reasons: []),
            Provenance: new TrackMapProvenance("unit-test", null, null, null, null));
    }
}
