using System.Net;
using System.Net.NetworkInformation;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.Infrastructure.DeviceFingerprinting;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceFingerprinting;

public class DeviceFingerprintingServiceTests
{
    private static NetworkInterfaceInfo Interface() =>
        new("eth0", "Ethernet", OperationalStatus.Up, IPAddress.Parse("192.168.1.100"), 24, true, false);

    private static NetworkCandidate Candidate(params int[] ports) =>
        new(IPAddress.Parse("192.168.1.5"), ports.Length > 0 ? ports[0] : null, null, Interface(), CandidateType.UnverifiedNetworkDevice)
        {
            ObservedOpenPorts = ports,
            ProtocolHints = Array.Empty<string>(),
            Reachability = CandidateReachability.Reachable
        };

    private static IProtocolIdentificationProvider Provider(string protocol, params int[] ports)
    {
        var mock = new Mock<IProtocolIdentificationProvider>();
        mock.SetupGet(p => p.Protocol).Returns(protocol);
        mock.SetupGet(p => p.RelevantPorts).Returns(ports);
        mock.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        return mock.Object;
    }

    private static DeviceFingerprintingService Create(IProtocolIdentificationProvider[] providers, IMacOuiProvider? oui = null)
        => new(providers, oui ?? new NullMacOuiProvider());

    [Fact]
    public async Task VerifiedEvidenceUsesTheObservedSuccessfulPort()
    {
        var provider = new Mock<IProtocolIdentificationProvider>();
        provider.SetupGet(p => p.Protocol).Returns("dahua-cgi");
        provider.SetupGet(p => p.RelevantPorts).Returns(new[] { 80, 8080, 8000 });
        provider.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        provider.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), 80, It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("dahua-cgi", false, "InvalidResponse", "not CGI", null, null, null, null, null, [], null));
        provider.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), 8080, It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("dahua-cgi", true, null, null, "Dahua", "ASI6213J-MW", null, null, null, ["access-event-retrieval:adapter-supported"], null));
        var result = await Create([provider.Object]).FingerprintAsync(Candidate(80, 8080), default);
        Assert.Equal(IdentificationState.ProtocolVerified, result.State);
        Assert.Contains(result.Evidence, e => e.Source == "dahua-cgi" && e.Port == 8080);
        provider.Verify(p => p.IdentifyAsync(It.IsAny<IPAddress>(), 8000, It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task VerifiedProtocol_WithAttentionAdapterCapability_StaysProtocolVerified()
    {
        var provider = new Mock<IProtocolIdentificationProvider>();
        provider.SetupGet(p => p.Protocol).Returns("zkteco");
        provider.SetupGet(p => p.RelevantPorts).Returns(new[] { 4370 });
        provider.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        provider.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), It.IsAny<int>(), It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("zkteco", true, null, null, "ZKTeco", "K50", "SN1", "6.60", null,
                new[] { "device-metadata:verified", "attendance-retrieval:adapter-supported" }, null));

        var service = Create(new[] { provider.Object });
        var fingerprint = await service.FingerprintAsync(Candidate(4370), CancellationToken.None);

        // A validated handshake proves the protocol, not that attendance retrieval works on this device.
        Assert.Equal(IdentificationState.ProtocolVerified, fingerprint.State);
        Assert.Equal(IdentificationConfidence.High, fingerprint.Confidence);
        Assert.Equal("ZKTeco", fingerprint.Manufacturer);
        Assert.Equal("K50", fingerprint.Model);
        Assert.Contains("zkteco", fingerprint.DetectedProtocols);
    }

    [Fact]
    public async Task VerifiedProtocolWithoutAttendanceCapability_IsProtocolVerifiedNotCompatible()
    {
        var provider = new Mock<IProtocolIdentificationProvider>();
        provider.SetupGet(p => p.Protocol).Returns("generic");
        provider.SetupGet(p => p.RelevantPorts).Returns(new[] { 80 });
        provider.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        provider.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), It.IsAny<int>(), It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("generic", true, null, null, "Vendor", "X1", null, null, null,
                new[] { "device-metadata:verified" }, null));

        var service = Create(new[] { provider.Object });
        var fingerprint = await service.FingerprintAsync(Candidate(80), CancellationToken.None);

        Assert.Equal(IdentificationState.ProtocolVerified, fingerprint.State);
        Assert.Equal(IdentificationConfidence.High, fingerprint.Confidence);
    }

    [Fact]
    public async Task AuthenticationRequired_IsReportedSeparately()
    {
        var provider = new Mock<IProtocolIdentificationProvider>();
        provider.SetupGet(p => p.SupportsAuthentication).Returns(true);
        provider.SetupGet(p => p.Protocol).Returns("zkteco");
        provider.SetupGet(p => p.RelevantPorts).Returns(new[] { 4370 });
        provider.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        provider.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), It.IsAny<int>(), It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("zkteco", false, "AuthenticationFailed", "key required", null, null, null, null, null,
                Array.Empty<string>(), "A numeric communication key is required."));

        var service = Create(new[] { provider.Object });
        var fingerprint = await service.FingerprintAsync(Candidate(4370), CancellationToken.None);

        Assert.Equal(IdentificationState.AuthenticationRequired, fingerprint.State);
        Assert.Equal("A numeric communication key is required.", fingerprint.AuthenticationRequirement);
        Assert.Empty(fingerprint.DetectedProtocols);
        Assert.Contains(fingerprint.Evidence, e => e.Key == "authentication-required-zkteco" && e.Source == "zkteco");
    }

    [Fact]
    public async Task AuthenticationEvidence_IdentifiesOnlyTheProviderRequiringCredentials()
    {
        var rejected = new Mock<IProtocolIdentificationProvider>();
        rejected.SetupGet(p => p.Protocol).Returns("zkteco");
        rejected.SetupGet(p => p.RelevantPorts).Returns(new[] { 4370 });
        rejected.SetupGet(p => p.SupportsAuthentication).Returns(true);
        rejected.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        rejected.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), 4370, It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("zkteco", false, "InvalidResponse", null, null, null, null, null, null, [], null));
        var challenged = new Mock<IProtocolIdentificationProvider>();
        challenged.SetupGet(p => p.Protocol).Returns("hikvision-isapi");
        challenged.SetupGet(p => p.RelevantPorts).Returns(new[] { 80 });
        challenged.SetupGet(p => p.SupportsAuthentication).Returns(true);
        challenged.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        challenged.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), 80, It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("hikvision-isapi", false, "AuthenticationFailed", null, null, null, null, null, null, [], "Username/password required."));

        var fingerprint = await Create(new[] { rejected.Object, challenged.Object }).FingerprintAsync(Candidate(4370, 80), CancellationToken.None);

        Assert.Equal(IdentificationState.AuthenticationRequired, fingerprint.State);
        Assert.Empty(fingerprint.DetectedProtocols);
        Assert.Equal("hikvision-isapi", Assert.Single(fingerprint.Evidence, e => e.Key.StartsWith("authentication-required-")).Source);
    }

    [Fact]
    public async Task OpenBiometricPortWithoutVerifiedHandshake_IsOnlyPossibleBiometric()
    {
        var provider = new Mock<IProtocolIdentificationProvider>();
        provider.SetupGet(p => p.Protocol).Returns("zkteco");
        provider.SetupGet(p => p.RelevantPorts).Returns(new[] { 4370 });
        provider.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        provider.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), It.IsAny<int>(), It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("zkteco", false, "InvalidResponse", "not a zkteco device", null, null, null, null, null,
                Array.Empty<string>(), null));

        var service = Create(new[] { provider.Object });
        var fingerprint = await service.FingerprintAsync(Candidate(4370), CancellationToken.None);

        // An open 4370 is a hint, never proof of ZKTeco compatibility.
        Assert.Equal(IdentificationState.PossibleBiometricDevice, fingerprint.State);
        Assert.Equal(IdentificationConfidence.Low, fingerprint.Confidence);
        Assert.Empty(fingerprint.DetectedProtocols);
    }

    [Fact]
    public async Task GenericHttpServer_IsNotClassifiedAsBiometric()
    {
        var provider = new Mock<IProtocolIdentificationProvider>();
        provider.SetupGet(p => p.Protocol).Returns("hikvision-isapi");
        provider.SetupGet(p => p.RelevantPorts).Returns(new[] { 80 });
        provider.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        provider.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), It.IsAny<int>(), It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("hikvision-isapi", false, "InvalidResponse", "generic http", null, null, null, null, null,
                Array.Empty<string>(), null));

        var service = Create(new[] { provider.Object });
        var fingerprint = await service.FingerprintAsync(Candidate(80), CancellationToken.None);

        Assert.Equal(IdentificationState.UnsupportedProtocol, fingerprint.State);
        Assert.Empty(fingerprint.DetectedProtocols);
    }

    [Fact]
    public async Task UnreachableCandidate_IsUnreachableDevice()
    {
        var candidate = new NetworkCandidate(IPAddress.Parse("192.168.1.9"), null, null, Interface(), CandidateType.UnreachableKnownDevice)
        {
            Reachability = CandidateReachability.Unreachable
        };
        var service = Create(Array.Empty<IProtocolIdentificationProvider>());
        var fingerprint = await service.FingerprintAsync(candidate, CancellationToken.None);

        Assert.Equal(IdentificationState.UnreachableDevice, fingerprint.State);
        Assert.Equal(IdentificationConfidence.Low, fingerprint.Confidence);
    }

    [Fact]
    public async Task EvidenceAlwaysCarriesSourceAndKind()
    {
        var provider = new Mock<IProtocolIdentificationProvider>();
        provider.SetupGet(p => p.Protocol).Returns("zkteco");
        provider.SetupGet(p => p.RelevantPorts).Returns(new[] { 4370 });
        provider.Setup(p => p.Supports(It.IsAny<NetworkCandidate>())).Returns(true);
        provider.Setup(p => p.IdentifyAsync(It.IsAny<IPAddress>(), It.IsAny<int>(), It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProtocolIdentificationResult("zkteco", true, null, null, "ZKTeco", null, null, null, null,
                new[] { "device-metadata:verified" }, null));

        var candidate = new NetworkCandidate(IPAddress.Parse("192.168.1.5"), 4370, null, Interface(), CandidateType.UnverifiedBiometricCandidate)
        {
            ObservedOpenPorts = new[] { 4370 },
            ProtocolHints = new[] { "zkteco-tcp" },
            MacAddress = "aa:bb:cc:dd:ee:ff",
            Reachability = CandidateReachability.Reachable
        };

        var service = Create(new[] { provider.Object });
        var fingerprint = await service.FingerprintAsync(candidate, CancellationToken.None);

        Assert.Contains(fingerprint.Evidence, e => e.Key == "mac" && e.Source == "neighbor" && e.Kind == EvidenceKind.Observed);
        Assert.Contains(fingerprint.Evidence, e => e.Key == "open-port-4370" && e.Source == "tcp-probe");
        Assert.Contains(fingerprint.Evidence, e => e.Key == "protocol-zkteco" && e.Kind == EvidenceKind.Verified);
        Assert.All(fingerprint.Evidence, e => Assert.False(string.IsNullOrWhiteSpace(e.Source)));
    }

    [Fact]
    public async Task ManufacturerHintOnly_IsManufacturerSuspected()
    {
        var oui = new Mock<IMacOuiProvider>();
        oui.Setup(o => o.Lookup(It.IsAny<string?>())).Returns("Acme OEM");
        var candidate = new NetworkCandidate(IPAddress.Parse("192.168.1.5"), null, null, Interface(), CandidateType.UnverifiedNetworkDevice)
        {
            MacAddress = "aa:bb:cc:dd:ee:ff",
            Reachability = CandidateReachability.Reachable
        };

        var service = Create(Array.Empty<IProtocolIdentificationProvider>(), oui.Object);
        var fingerprint = await service.FingerprintAsync(candidate, CancellationToken.None);

        Assert.Equal(IdentificationState.ManufacturerSuspected, fingerprint.State);
        Assert.Equal("Acme OEM", fingerprint.ManufacturerHint);
        Assert.Null(fingerprint.Manufacturer);
    }
}
