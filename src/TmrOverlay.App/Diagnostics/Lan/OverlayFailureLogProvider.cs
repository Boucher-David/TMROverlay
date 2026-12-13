using Microsoft.Extensions.Logging;
using TmrOverlay.App.Overlays.BrowserSources;

namespace TmrOverlay.App.Diagnostics.Lan;

internal sealed class OverlayFailureLogProvider : ILoggerProvider
{
    private const int Capacity = 64;
    private const string OverlayCategory = "TmrOverlay.App.Overlays.";
    private readonly Queue<OverlayFailure> _failures = new(Capacity);

    public ILogger CreateLogger(string categoryName) => new FailureLogger(this, categoryName);

    public OverlayFailure[] Snapshot()
    {
        lock (_failures)
        {
            return _failures.ToArray();
        }
    }

    public void Dispose() { }

    private void Record(OverlayFailure failure)
    {
        lock (_failures)
        {
            if (_failures.Count == Capacity)
            {
                _failures.Dequeue();
            }
            _failures.Enqueue(failure);
        }
    }

    private sealed class FailureLogger(OverlayFailureLogProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel level) =>
            level is LogLevel.Warning or LogLevel.Error or LogLevel.Critical
            && category.StartsWith(OverlayCategory, StringComparison.Ordinal);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel) || (logLevel == LogLevel.Warning && exception is null))
            {
                return;
            }

            string? namedOverlay = null;
            string? stage = null;
            if (state is IEnumerable<KeyValuePair<string, object?>> properties)
            {
                foreach (var (key, value) in properties)
                {
                    if (key is "OverlayId" or "Overlay")
                    {
                        namedOverlay = value as string;
                    }
                    if (key is "Stage" or "Operation" or "Phase")
                    {
                        stage = value as string;
                    }
                }
            }

            var module = category[OverlayCategory.Length..].Split('.', 2)[0];
            var overlay = BrowserOverlayCatalog.Pages.FirstOrDefault(page =>
                string.Equals(page.Id, namedOverlay, StringComparison.OrdinalIgnoreCase)
                || string.Equals(page.Title, namedOverlay, StringComparison.OrdinalIgnoreCase)
                || string.Equals(page.Id.Replace("-", string.Empty), module, StringComparison.OrdinalIgnoreCase));
            if (overlay is null)
            {
                return;
            }

            // The local app log retains detailed exception text. LAN records use identifiers so
            // paths, provider responses, and access URLs cannot leak through exception messages.
            owner.Record(new OverlayFailure(DateTimeOffset.UtcNow, overlay.Id, category, SafeStage(stage),
                logLevel.ToString(), exception?.GetType().Name, exception?.TargetSite?.Name));
        }

        private static string? SafeStage(string? stage) =>
            stage is { Length: > 0 and <= 48 } && stage.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ' ')
                ? stage
                : null;
    }
}

internal sealed record OverlayFailure(
    DateTimeOffset OccurredAtUtc, string OverlayId, string Component, string? Stage, string Level,
    string? ExceptionType, string? Method);
