using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;

namespace AttendanceSystem.Application.DeviceFingerprinting;

public enum IdentificationState
{
    NetworkCandidate,
    IdentificationPending,
    ManufacturerSuspected,
    PossibleBiometricDevice,
    ProtocolSuspected,
    ProtocolVerified,
    AuthenticationRequired,
    AuthenticationFailed,
    CompatibleAttendanceDevice,
    UnsupportedProtocol,
    IdentificationInconclusive,
    UnreachableDevice
}

/// <summary>Documented evidence-based confidence. Never an arbitrary percentage.</summary>
public enum IdentificationConfidence
{
    Low,
    Medium,
    High
}

public enum EvidenceKind
{
    Observed,
    Inferred,
    Verified
}

/// <summary>Honest operation-level identification stage. Individual internal stages are not streamed.</summary>
public enum IdentificationStage
{
    Requested,
    CollectingEvidence,
    ProtocolVerification,
    AuthenticationRequired,
    EvaluatingCapabilities,
    Completed,
    Incomplete,
    Cancelled,
    Failed
}

public sealed record DeviceEvidence(
    string Key,
    string Source,
    EvidenceKind Kind,
    string? Value,
    DateTime ObservedAt,
    int? Port = null);

/// <summary>Deterministic, explainable fingerprint of a network candidate.</summary>
public sealed record DeviceFingerprint(
    string Address,
    string? InterfaceId,
    IdentificationState State,
    IdentificationConfidence Confidence,
    string? Manufacturer,
    string? ManufacturerHint,
    string? Model,
    string? SerialNumber,
    string? FirmwareVersion,
    string? MacAddress,
    IReadOnlyList<string> DetectedProtocols,
    IReadOnlyList<DeviceEvidence> Evidence,
    IReadOnlyList<string> Capabilities,
    string? AuthenticationRequirement,
    string? SuggestedAction,
    DateTime IdentifiedAt)
{
    public IdentificationStage Stage { get; init; } = IdentificationStage.Completed;
}

public sealed record DeviceAuthenticationCredentials(string? Username, string? Password, string? CommunicationKey);

public sealed record DeviceIdentityMetadata(string? Manufacturer, string? Model, string? SerialNumber, string? FirmwareVersion, string? MacAddress);

public sealed record AuthenticationOutcome(
    bool Succeeded,
    string? ErrorCode,
    string? ErrorMessage,
    string? Protocol,
    DeviceIdentityMetadata? Metadata,
    string? AuthenticationRequirement)
{
    public bool AttendanceCapable { get; init; }
    public bool AccessEventsCapable { get; init; }
}

public sealed record ProtocolIdentificationResult(
    string Protocol,
    bool Verified,
    string? ErrorCode,
    string? ErrorMessage,
    string? Manufacturer,
    string? Model,
    string? SerialNumber,
    string? FirmwareVersion,
    string? MacAddress,
    IReadOnlyList<string> Capabilities,
    string? AuthenticationRequirement);

public interface IProtocolIdentificationProvider
{
    string Protocol { get; }
    string? RegistrationBrand => null;
    string RegistrationTransport(int port) => port == 443 ? "https" : "http";

    /// <summary>TCP ports that make this protocol a candidate (hints, not proof).</summary>
    IReadOnlyList<int> RelevantPorts { get; }

    bool Supports(NetworkCandidate candidate);

    Task<ProtocolIdentificationResult> IdentifyAsync(
        IPAddress address,
        int port,
        NetworkInterfaceInfo @interface,
        CancellationToken cancellationToken);

    /// <summary>True when this protocol has a safe read-only authentication verification path.</summary>
    bool SupportsAuthentication { get; }

    /// <summary>
    /// Read-only authentication verification using only the caller-supplied credentials. Must never
    /// guess defaults or persist credentials.
    /// </summary>
    Task<AuthenticationOutcome> AuthenticateAsync(
        IPAddress address,
        int port,
        NetworkInterfaceInfo @interface,
        DeviceAuthenticationCredentials credentials,
        CancellationToken cancellationToken);
}

public interface IDeviceFingerprintingService
{
    Task<DeviceFingerprint> FingerprintAsync(NetworkCandidate candidate, CancellationToken cancellationToken);
}
