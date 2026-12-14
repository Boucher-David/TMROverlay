namespace TmrOverlay.App.Overlays.GapToLeader;

internal static class GapToLeaderPresentationRules
{
    public const double SameLapReferenceBoundaryLaps = 0.95d;
    private static readonly double[] ScaleSteps = [1d, 1.5d, 2d, 3d, 5d, 7.5d, 10d];

    public static double ScaleCeiling(double seconds)
    {
        if (!IsFinite(seconds) || seconds <= 1d)
        {
            return 1d;
        }

        var magnitude = Math.Pow(10d, Math.Floor(Math.Log10(seconds)));
        return ScaleSteps.First(step => seconds <= step * magnitude) * magnitude;
    }

    public static IEnumerable<T> LatestVisibleSegment<T>(
        IReadOnlyList<T> points,
        double startSeconds,
        double endSeconds,
        Func<T, double> timeOf,
        Func<T, bool> startsSegment)
    {
        for (var i = points.Count - 1; i >= 0; i--)
        {
            var point = points[i];
            var time = timeOf(point);
            if (time > endSeconds)
            {
                continue;
            }

            if (time < startSeconds)
            {
                yield break;
            }

            yield return point;
            if (startsSegment(point))
            {
                yield break;
            }
        }
    }

    public static int? CompletedLapFromCurrentLap(int? currentLap)
    {
        return currentLap is > 0 ? currentLap.Value - 1 : null;
    }

    public static bool HasCompletedLapHistory(
        int? earliestCompletedLap,
        int? latestCompletedLap,
        double? targetLaps)
    {
        if (targetLaps is not { } laps
            || laps <= 0d
            || earliestCompletedLap is not { } earliest
            || latestCompletedLap is not { } latest)
        {
            return false;
        }

        return latest - earliest >= laps;
    }

    public static string? PositionLabel(int? classPosition)
    {
        return classPosition is > 0 ? $"P{classPosition.Value}" : null;
    }

    public static double FocusScaleTriggerSeconds(
        double? lapReferenceSeconds,
        double secondsCap,
        double lapFraction)
    {
        if (IsValidLapReference(lapReferenceSeconds))
        {
            return Math.Min(secondsCap, lapReferenceSeconds!.Value * lapFraction);
        }

        return secondsCap;
    }

    public static bool ShouldUseForFocusScale(
        bool isReference,
        bool isClassLeader,
        bool isStale,
        bool isStickyExit,
        bool isCurrentlyDesired,
        double? deltaSecondsToReference,
        double rangeSeconds)
    {
        if (isReference || isClassLeader)
        {
            return true;
        }

        if (isStale || isStickyExit || !isCurrentlyDesired)
        {
            return false;
        }

        // A selected comparison can have a gap to the scored leader while
        // the focus has no comparable gap of its own.
        return deltaSecondsToReference is not { } delta
            || (IsFinite(delta) && Math.Abs(delta) <= Math.Max(1d, rangeSeconds));
    }

    private static bool IsValidLapReference(double? seconds)
    {
        return seconds is { } value && value is > 20d and < 1800d && IsFinite(value);
    }

    private static bool IsFinite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
