using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed class LiveTeamDriverChangeTracker
{
    public static readonly TimeSpan DisplayDuration = TimeSpan.FromMinutes(5);

    private readonly Dictionary<int, (int TeamId, int UserId)> _drivers = [];
    private IReadOnlyDictionary<int, DateTimeOffset>? _changes;
    private HistoricalSessionContext? _lastContext;

    public void Reset()
    {
        _drivers.Clear();
        _changes = null;
        _lastContext = null;
    }

    public IReadOnlyDictionary<int, DateTimeOffset>? Observe(
        HistoricalSessionContext context,
        DateTimeOffset capturedAtUtc)
    {
        if (ReferenceEquals(context, _lastContext))
        {
            return _changes;
        }

        _lastContext = context;
        if (context.Session.TeamRacing != true)
        {
            _drivers.Clear();
            _changes = null;
            return null;
        }

        var changes = _changes?
            .Where(change => capturedAtUtc - change.Value < DisplayDuration)
            .ToDictionary(change => change.Key, change => change.Value) ?? [];
        var entries = context.Drivers
            .Where(driver => driver.CarIdx is >= 0 && driver.TeamId is not (null or 0)
                && driver.UserId is > 0 && driver.IsSpectator != true)
            .GroupBy(driver => driver.CarIdx!.Value);
        foreach (var entry in entries)
        {
            var identities = entry.Select(driver => (TeamId: driver.TeamId!.Value, UserId: driver.UserId!.Value))
                .Distinct().ToArray();
            if (identities.Length != 1)
            {
                changes.Remove(entry.Key);
                _drivers.Remove(entry.Key);
                continue;
            }

            var current = identities[0];
            if (_drivers.TryGetValue(entry.Key, out var previous))
            {
                if (previous.TeamId != current.TeamId)
                {
                    changes.Remove(entry.Key);
                }
                else if (previous.UserId != current.UserId)
                {
                    changes[entry.Key] = capturedAtUtc;
                }
            }

            _drivers[entry.Key] = current;
        }

        _changes = changes.Count > 0 ? changes : null;
        return _changes;
    }
}
