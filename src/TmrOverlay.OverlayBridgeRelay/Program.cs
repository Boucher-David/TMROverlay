using Microsoft.AspNetCore.Http;
using TmrOverlay.OverlayBridgeRelay.Configuration;

var builder = WebApplication.CreateBuilder(args);

// This host intentionally refuses the conventional development defaults. Its public listener is
// WSS-only, and every real relay/admission/control route remains absent until the remote durable
// admission work and end-to-end WSS tests are complete.
var relayConfiguration = OverlayBridgeRelayHostConfiguration.Load(builder.Configuration);
relayConfiguration.EnsureCertificateIsAvailable();

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;

    options.Listen(relayConfiguration.PublicBindAddress, relayConfiguration.PublicWssPort, listener =>
    {
        listener.UseHttps(relayConfiguration.CertificatePfxPath, relayConfiguration.CertificatePassword);
    });

    options.Listen(relayConfiguration.AdminHealthBindAddress, relayConfiguration.AdminHealthPort);
});

var app = builder.Build();

app.MapGet("/healthz", (HttpContext context) =>
{
    return relayConfiguration.IsAdminHealthRequest(context.Connection.LocalIpAddress, context.Connection.LocalPort)
        ? Results.Ok(new { status = "ready" })
        : Results.NotFound();
});

// Do not call UseWebSockets or map a relay path in this scaffold. Public requests, including
// attempted WebSocket upgrades, receive an intentionally featureless 404 until admission and
// durable one-time ticket consumption are ready for a production endpoint.
app.MapFallback(() => Results.NotFound());

app.Run();

public partial class Program;
