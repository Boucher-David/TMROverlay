# TmrOverlay Overlay Bridge Relay Host

This is an intentionally narrow, payload-blind deployment scaffold for the future remote Overlay
Bridge relay. It has no public relay, pairing, admission, administration, or telemetry endpoint
yet. Its only mapped route is `GET /healthz`, and that route succeeds only on the separately bound
loopback listener. The public TLS listener rejects every request, including WebSocket upgrades.

The scaffold exists so deployment and hosting posture can be reviewed before any remote relay
logic is shipped. It has no dependency on the Windows app, iRacing SDK, local captures, or user
telemetry.

## Readiness boundary

Do not deploy this as a usable Bridge service. Before a public WebSocket route is added, the
remote service still needs durable atomic one-time admission claim/tombstone storage, revocation
authority, lifecycle lease closure, real WSS/mTLS integration tests, and an audited relay route
that forwards only opaque ciphertext. Until then this process is deliberately inert on its public
listener.

## Required runtime configuration

The process fails closed unless every setting below is explicit. `ASPNETCORE_URLS`, launch
settings, development certificates, and default Kestrel ports are not accepted as substitutes.

```ini
# Public WSS listener: must be a non-loopback address and a DNS host covered by its certificate.
OverlayBridgeRelay__PublicWss__BindAddress=0.0.0.0
OverlayBridgeRelay__PublicWss__AdvertisedHost=bridge.example.net
OverlayBridgeRelay__PublicWss__Port=443
OverlayBridgeRelay__PublicWss__Certificate__PfxPath=/etc/tmroverlay-overlay-bridge-relay/tls/bridge.pfx
OverlayBridgeRelay__PublicWss__Certificate__PasswordEnvironmentVariable=TMR_OVERLAY_RELAY_PFX_PASSWORD

# Secret: keep this only in the protected service environment or secret manager, never in the repo.
TMR_OVERLAY_RELAY_PFX_PASSWORD=replace-through-your-secret-management-path

# Loopback-only operations endpoint. Choose a different port from the public listener.
OverlayBridgeRelay__AdminHealth__BindAddress=127.0.0.1
OverlayBridgeRelay__AdminHealth__Port=8080
```

The configured PFX path must be absolute and readable by the non-root service account. The PFX
password is read only from the named environment variable; it is never read from JSON configuration
or written to logs. `AdvertisedHost` must be a DNS name, not an IP address, because the production
TLS certificate must identify the remote service hostname.

With a published build and the protected environment available:

```bash
dotnet /opt/tmroverlay-overlay-bridge-relay/TmrOverlay.OverlayBridgeRelay.dll
```

Expected probes from the host only:

```bash
curl --fail http://127.0.0.1:8080/healthz
curl --include https://bridge.example.net/healthz
```

The first returns `200 {"status":"ready"}`. The second must return `404`; health is never a
public operational endpoint. The public listener is TLS-only but currently has no application
route, so `https://bridge.example.net/` also returns `404`.

## Deployment posture

- Run the template under `deploy/systemd/` as a dedicated non-root account. Keep the certificate
  directory readable by that account but not generally writable.
- Allow inbound TCP 443 only for the future public WSS listener. Keep the health port unavailable
  outside loopback: do not add it to OCI security lists, network security groups, host firewalls,
  reverse proxies, or load balancers.
- Keep the relay process payload-blind. Do not add telemetry payload logging, raw frame capture,
  persistence, cloud object storage, or a database to this host. The current template reserves
  restricted state/log directories for deployment plumbing only; this scaffold writes no payloads.
- Store PFX password material in the platform secret path/environment file with permissions `0600`.
  Do not commit a deployment environment file, private key, certificate, invite, room policy, or
  any iRacing data.
- Maintain OS security updates and an external uptime probe of the loopback health endpoint through
  a host-local agent if needed. Do not expose a monitoring route publicly.

## Systemd template

Install the unit template as `/etc/systemd/system/tmroverlay-overlay-bridge-relay.service`, create
the `tmroverlay-bridge` system user/group, install the published output under
`/opt/tmroverlay-overlay-bridge-relay`, and place the protected environment file at
`/etc/tmroverlay-overlay-bridge-relay/relay.env` with `root:tmroverlay-bridge` ownership and mode
`0640` (or a secret-manager-provided equivalent). Verify its configuration with the service logs,
then use `systemctl daemon-reload`, `systemctl enable --now tmroverlay-overlay-bridge-relay`, and
`systemctl status tmroverlay-overlay-bridge-relay`.

The template grants only `CAP_NET_BIND_SERVICE` so the non-root process can bind TCP 443. If the
deployment instead terminates external TLS in a deliberately approved future reverse proxy, remove
that capability and adapt the host configuration in the same security review; do not silently turn
on an HTTP listener.
