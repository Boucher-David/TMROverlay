using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.PitWall;

internal sealed record PitWallCompetitorStrategy(
    int Epoch, double SessionSeconds, IReadOnlyList<PitWallCompetitorRow> Field, PitWallCompetitorTimeline? Timeline)
{
    public const int EventsPerPage = 24;

    public static PitWallCompetitorStrategy? From(CompetitorStintSnapshot snapshot, int? selectedCar, int page = 0)
    {
        if (snapshot.Entries.Count == 0) return null;

        var entry = snapshot.Entries.FirstOrDefault(item => item.CarIdx == selectedCar)
            ?? snapshot.Entries.FirstOrDefault(item => item.Current)
            ?? snapshot.Entries[0];
        var pages = Math.Max(1, (entry.Events.Count + EventsPerPage - 1) / EventsPerPage);
        var currentPage = Math.Clamp(page, 0, pages - 1);
        var end = entry.Events.Count - currentPage * EventsPerPage;
        var start = Math.Max(0, end - EventsPerPage);
        var events = new CompetitorStintEvent[end - start];
        for (var i = 0; i < events.Length; i++) events[i] = entry.Events[end - 1 - i];

        return new PitWallCompetitorStrategy(snapshot.Epoch, snapshot.SessionSeconds,
            snapshot.Entries.Select(item => new PitWallCompetitorRow(item.CarIdx, item.Current, item.Checkered,
                item.OnPitRoad, item.TrackSurface, item.StintSeconds, item.ObservedStintLaps, item.ObservedEntries, item.CompleteVisits,
                item.CoverageGaps)).ToArray(),
            new PitWallCompetitorTimeline(entry.CarIdx, currentPage, pages, entry.ObservedGreenSeconds,
                entry.ObservedCautionSeconds, entry.PitSeenSinceSeconds, events));
    }
}

internal sealed record PitWallCompetitorRow(int CarIdx, bool Current, bool Checkered, bool? OnPitRoad, int? TrackSurface,
    double? StintSeconds,
    int ObservedStintLaps, int ObservedEntries, int CompleteVisits, int CoverageGaps);

internal sealed record PitWallCompetitorTimeline(int CarIdx, int Page, int Pages, double ObservedGreenSeconds,
    double ObservedCautionSeconds, double? PitSeenSinceSeconds, IReadOnlyList<CompetitorStintEvent> Events);
