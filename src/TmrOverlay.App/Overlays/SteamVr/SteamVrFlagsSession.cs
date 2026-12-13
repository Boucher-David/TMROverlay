namespace TmrOverlay.App.Overlays.SteamVr;

internal sealed class SteamVrFlagsSession : IDisposable
{
    private readonly CancellationTokenSource _disabled = new();

    public SteamVrFlagsSession(bool enabled)
    {
        if (!enabled)
        {
            Disable();
        }
    }

    public bool IsEnabled => !_disabled.IsCancellationRequested;

    public CancellationToken Disabled => _disabled.Token;

    public void Disable() => _disabled.Cancel();

    public void Dispose() => _disabled.Dispose();
}
