using System.Net;
using TmrOverlay.OverlayBridgeRelay.Configuration;
using Xunit;

namespace TmrOverlay.OverlayBridgeRelay.Tests;

public sealed class OverlayBridgeRelayHostConfigurationTests
{
    [Fact]
    public void Create_RequiresEveryExplicitPublicAndAdminSetting()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            OverlayBridgeRelayHostConfiguration.Create(
                ValidInput() with { PublicBindAddress = null },
                ReadEnvironment));

        Assert.Contains("PublicWss:BindAddress", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("255.255.255.255")]
    public void Create_RejectsNonPublicWssBindAddresses(string publicBindAddress)
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            OverlayBridgeRelayHostConfiguration.Create(
                ValidInput() with { PublicBindAddress = publicBindAddress },
                ReadEnvironment));

        Assert.Contains("non-loopback", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RejectsIpAddressAsAdvertisedCertificateHost()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            OverlayBridgeRelayHostConfiguration.Create(
                ValidInput() with { PublicAdvertisedHost = "203.0.113.25" },
                ReadEnvironment));

        Assert.Contains("DNS name", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RejectsPublicHealthListener()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            OverlayBridgeRelayHostConfiguration.Create(
                ValidInput() with { AdminHealthBindAddress = "0.0.0.0" },
                ReadEnvironment));

        Assert.Contains("loopback", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RejectsMissingCertificatePasswordEnvironmentValue()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            OverlayBridgeRelayHostConfiguration.Create(ValidInput(), _ => null));

        Assert.Contains("not set or is empty", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RejectsOverlappingPublicAndLoopbackPorts()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            OverlayBridgeRelayHostConfiguration.Create(
                ValidInput() with { AdminHealthPort = "443" },
                ReadEnvironment));

        Assert.Contains("must differ", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_AcceptsExplicitWssAndLoopbackAdminListeners()
    {
        var configuration = OverlayBridgeRelayHostConfiguration.Create(ValidInput(), ReadEnvironment);

        Assert.Equal(IPAddress.Any, configuration.PublicBindAddress);
        Assert.Equal("bridge.example.test", configuration.PublicAdvertisedHost);
        Assert.Equal(443, configuration.PublicWssPort);
        Assert.Equal(IPAddress.Loopback, configuration.AdminHealthBindAddress);
        Assert.Equal(8080, configuration.AdminHealthPort);
        Assert.True(configuration.IsAdminHealthRequest(IPAddress.Loopback, 8080));
        Assert.False(configuration.IsAdminHealthRequest(IPAddress.Any, 8080));
        Assert.False(configuration.IsAdminHealthRequest(IPAddress.Loopback, 443));
    }

    private static OverlayBridgeRelayHostConfigurationInput ValidInput() => new(
        "0.0.0.0",
        "Bridge.Example.Test",
        "443",
        Path.Combine(Path.GetTempPath(), "tmroverlay-overlay-bridge-relay", "bridge.pfx"),
        "TMR_OVERLAY_RELAY_PFX_PASSWORD",
        "127.0.0.1",
        "8080");

    private static string? ReadEnvironment(string name) =>
        name == "TMR_OVERLAY_RELAY_PFX_PASSWORD" ? "test-password-only" : null;
}
