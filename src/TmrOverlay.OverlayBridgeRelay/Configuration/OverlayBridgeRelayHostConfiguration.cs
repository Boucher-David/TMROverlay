using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace TmrOverlay.OverlayBridgeRelay.Configuration;

/// <summary>
/// The deliberately narrow deployment configuration for the future payload-blind Bridge relay.
/// This process does not infer a public listener from ASPNETCORE_URLS, launch settings, a default
/// Kestrel port, or a development certificate. A deployer must explicitly configure a DNS name,
/// non-loopback bind address, TLS PFX, and separate loopback health listener before it can start.
/// </summary>
public sealed record OverlayBridgeRelayHostConfiguration(
    IPAddress PublicBindAddress,
    string PublicAdvertisedHost,
    int PublicWssPort,
    string CertificatePfxPath,
    string CertificatePassword,
    IPAddress AdminHealthBindAddress,
    int AdminHealthPort)
{
    private const string ConfigurationPrefix = "OverlayBridgeRelay";
    private static readonly Regex EnvironmentVariableName = new(
        "^[A-Za-z_][A-Za-z0-9_]*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static OverlayBridgeRelayHostConfiguration Load(
        IConfiguration configuration,
        Func<string, string?>? environmentVariableReader = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return Create(
            new OverlayBridgeRelayHostConfigurationInput(
                configuration[$"{ConfigurationPrefix}:PublicWss:BindAddress"],
                configuration[$"{ConfigurationPrefix}:PublicWss:AdvertisedHost"],
                configuration[$"{ConfigurationPrefix}:PublicWss:Port"],
                configuration[$"{ConfigurationPrefix}:PublicWss:Certificate:PfxPath"],
                configuration[$"{ConfigurationPrefix}:PublicWss:Certificate:PasswordEnvironmentVariable"],
                configuration[$"{ConfigurationPrefix}:AdminHealth:BindAddress"],
                configuration[$"{ConfigurationPrefix}:AdminHealth:Port"]),
            environmentVariableReader);
    }

    /// <summary>
    /// Parses deployer-supplied values without touching the file system. It is public so deployment
    /// validation tests can exercise the exact startup policy without an ASP.NET host or TLS secret.
    /// </summary>
    public static OverlayBridgeRelayHostConfiguration Create(
        OverlayBridgeRelayHostConfigurationInput input,
        Func<string, string?>? environmentVariableReader = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        var publicBindAddress = ParsePublicBindAddress(input.PublicBindAddress);
        var publicAdvertisedHost = ParsePublicAdvertisedHost(input.PublicAdvertisedHost);
        var publicWssPort = ParsePort(input.PublicWssPort, "OverlayBridgeRelay:PublicWss:Port");
        var certificatePfxPath = ParseAbsolutePath(
            input.CertificatePfxPath,
            "OverlayBridgeRelay:PublicWss:Certificate:PfxPath");
        var certificatePasswordEnvironmentVariable = ParseEnvironmentVariableName(
            input.CertificatePasswordEnvironmentVariable,
            "OverlayBridgeRelay:PublicWss:Certificate:PasswordEnvironmentVariable");
        var certificatePassword = (environmentVariableReader ?? Environment.GetEnvironmentVariable)(certificatePasswordEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(certificatePassword))
        {
            throw Invalid(
                $"The configured certificate password environment variable '{certificatePasswordEnvironmentVariable}' is not set or is empty.");
        }

        var adminHealthBindAddress = ParseLoopbackBindAddress(input.AdminHealthBindAddress);
        var adminHealthPort = ParsePort(input.AdminHealthPort, "OverlayBridgeRelay:AdminHealth:Port");
        if (publicWssPort == adminHealthPort && PublicAddressCoversLoopback(publicBindAddress, adminHealthBindAddress))
        {
            throw Invalid(
                "OverlayBridgeRelay:PublicWss:Port and OverlayBridgeRelay:AdminHealth:Port must differ when the public listener covers the configured loopback address.");
        }

        return new OverlayBridgeRelayHostConfiguration(
            publicBindAddress,
            publicAdvertisedHost,
            publicWssPort,
            certificatePfxPath,
            certificatePassword,
            adminHealthBindAddress,
            adminHealthPort);
    }

    /// <summary>
    /// Verifies the non-secret certificate file precondition just before Kestrel is configured.
    /// The password itself intentionally stays in its deployment environment variable.
    /// </summary>
    public void EnsureCertificateIsAvailable()
    {
        if (!File.Exists(CertificatePfxPath))
        {
            throw Invalid(
                $"The configured TLS PFX file '{CertificatePfxPath}' does not exist. The relay will not fall back to HTTP or a development certificate.");
        }
    }

    /// <summary>
    /// A health response is valid only when Kestrel received it on the separately configured
    /// loopback listener. Routing by path alone would accidentally expose operational state through
    /// the public WSS listener.
    /// </summary>
    public bool IsAdminHealthRequest(IPAddress? localAddress, int localPort) =>
        localPort == AdminHealthPort
        && localAddress is not null
        && localAddress.Equals(AdminHealthBindAddress)
        && IPAddress.IsLoopback(localAddress);

    private static IPAddress ParsePublicBindAddress(string? value)
    {
        var address = ParseIpAddress(value, "OverlayBridgeRelay:PublicWss:BindAddress");
        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.None)
            || address.Equals(IPAddress.IPv6None)
            || address.Equals(IPAddress.Broadcast))
        {
            throw Invalid("OverlayBridgeRelay:PublicWss:BindAddress must be an explicit non-loopback listener address.");
        }

        return address;
    }

    private static IPAddress ParseLoopbackBindAddress(string? value)
    {
        var address = ParseIpAddress(value, "OverlayBridgeRelay:AdminHealth:BindAddress");
        if (!IPAddress.IsLoopback(address))
        {
            throw Invalid("OverlayBridgeRelay:AdminHealth:BindAddress must be an IPv4 or IPv6 loopback address.");
        }

        return address;
    }

    private static IPAddress ParseIpAddress(string? value, string key)
    {
        if (string.IsNullOrWhiteSpace(value) || !IPAddress.TryParse(value.Trim(), out var address))
        {
            throw Invalid($"{key} must be an explicit IP address.");
        }

        return address;
    }

    private static string ParsePublicAdvertisedHost(string? value)
    {
        var host = Required(value, "OverlayBridgeRelay:PublicWss:AdvertisedHost");
        if (Uri.CheckHostName(host) != UriHostNameType.Dns)
        {
            throw Invalid("OverlayBridgeRelay:PublicWss:AdvertisedHost must be a DNS name covered by the public TLS certificate.");
        }

        return host.ToLowerInvariant();
    }

    private static int ParsePort(string? value, string key)
    {
        if (!int.TryParse(value, out var port) || port is < IPEndPoint.MinPort or > IPEndPoint.MaxPort)
        {
            throw Invalid($"{key} must be an integer between {IPEndPoint.MinPort} and {IPEndPoint.MaxPort}.");
        }

        return port;
    }

    private static string ParseAbsolutePath(string? value, string key)
    {
        var path = Required(value, key);
        if (!Path.IsPathFullyQualified(path))
        {
            throw Invalid($"{key} must be an absolute path; relative certificate paths are not allowed.");
        }

        return path;
    }

    private static string ParseEnvironmentVariableName(string? value, string key)
    {
        var name = Required(value, key);
        if (!EnvironmentVariableName.IsMatch(name))
        {
            throw Invalid($"{key} must name one environment variable using letters, digits, and underscores only.");
        }

        return name;
    }

    private static string Required(string? value, string key)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw Invalid($"{key} must be explicitly configured.");
        }

        return value.Trim();
    }

    private static bool PublicAddressCoversLoopback(IPAddress publicAddress, IPAddress loopbackAddress) =>
        (publicAddress.AddressFamily == AddressFamily.InterNetwork && publicAddress.Equals(IPAddress.Any) && loopbackAddress.AddressFamily == AddressFamily.InterNetwork)
        || (publicAddress.AddressFamily == AddressFamily.InterNetworkV6 && publicAddress.Equals(IPAddress.IPv6Any) && loopbackAddress.AddressFamily == AddressFamily.InterNetworkV6)
        || publicAddress.Equals(loopbackAddress);

    private static InvalidOperationException Invalid(string message) => new($"Overlay Bridge relay configuration is invalid: {message}");
}

/// <summary>
/// Raw host values kept separate from the validated runtime configuration so unit tests and future
/// deployment tooling can prove the same fail-closed rules without reading process environment.
/// </summary>
public sealed record OverlayBridgeRelayHostConfigurationInput(
    string? PublicBindAddress,
    string? PublicAdvertisedHost,
    string? PublicWssPort,
    string? CertificatePfxPath,
    string? CertificatePasswordEnvironmentVariable,
    string? AdminHealthBindAddress,
    string? AdminHealthPort);
