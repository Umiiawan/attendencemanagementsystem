using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceFingerprinting;

namespace AttendanceSystem.Infrastructure.DeviceFingerprinting;

/// <summary>
/// Deterministic, explainable fingerprinting. Evidence is collected from the candidate and from
/// read-only protocol handshakes; classification follows documented rules, never arbitrary scores.
/// </summary>
public sealed class DeviceFingerprintingService(
    IEnumerable<IProtocolIdentificationProvider> providers,
    IMacOuiProvider macOui) : IDeviceFingerprintingService
{
    private static readonly int[] BiometricHintPorts = { 4370, 37777 };

    public async Task<DeviceFingerprint> FingerprintAsync(NetworkCandidate candidate, CancellationToken cancellationToken)
    {
        var evidence = CollectObservedEvidence(candidate);
        var manufacturerHint = macOui.Lookup(candidate.MacAddress);

        if (candidate.Reachability == CandidateReachability.Unreachable)
        {
            return new DeviceFingerprint(
                candidate.Address.ToString(), candidate.Interface.Id, IdentificationState.UnreachableDevice,
                IdentificationConfidence.Low, null, manufacturerHint, null, null, null, candidate.MacAddress,
                Array.Empty<string>(), evidence, Array.Empty<string>(), null,
                "The device did not respond on any probed port.", DateTime.UtcNow);
        }

        var attempts = new List<ProtocolIdentificationResult>();
        foreach (var provider in providers.Where(p => p.Supports(candidate)))
        {
            // Never try an unobserved port. Prefer HTTPS, then the remaining observed protocol ports.
            var ports = candidate.ObservedOpenPorts.Where(provider.RelevantPorts.Contains).Distinct().OrderByDescending(p => p == 443).Take(4);
            (ProtocolIdentificationResult Result, int Port)? best = null;
            foreach (var port in ports)
            {
                try
                {
                    var result = await provider.IdentifyAsync(candidate.Address, port, candidate.Interface, cancellationToken);
                    if (best is null || result.Verified || (best.Value.Result.AuthenticationRequirement is null && result.AuthenticationRequirement is not null))
                        best = (result, port);
                    if (result.Verified) break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception exception)
                { evidence.Add(new DeviceEvidence($"protocol-error-{provider.Protocol}-{port}", provider.Protocol, EvidenceKind.Observed, $"error:{exception.GetType().Name}", DateTime.UtcNow, port)); }
            }
            if (best is { } selected)
            {
                var result = selected.Result;
                attempts.Add(result);
                evidence.Add(new DeviceEvidence($"protocol-{result.Protocol}", result.Protocol,
                    result.Verified ? EvidenceKind.Verified : EvidenceKind.Observed,
                    result.Verified ? "handshake-validated" : result.ErrorCode ?? "no-verification", DateTime.UtcNow, selected.Port));
                if (!result.Verified && result.AuthenticationRequirement is not null && provider.SupportsAuthentication)
                    evidence.Add(new DeviceEvidence($"authentication-required-{result.Protocol}", result.Protocol,
                        EvidenceKind.Observed, "credentials-required", DateTime.UtcNow, selected.Port));
            }
        }

        var fingerprint = Classify(candidate, evidence, attempts, manufacturerHint);
        return fingerprint with
        {
            Stage = fingerprint.State == IdentificationState.AuthenticationRequired
                ? IdentificationStage.AuthenticationRequired
                : IdentificationStage.Completed
        };
    }

    private static List<DeviceEvidence> CollectObservedEvidence(NetworkCandidate candidate)
    {
        var evidence = new List<DeviceEvidence>();
        if (candidate.MacAddress is not null)
            evidence.Add(new DeviceEvidence("mac", "neighbor", EvidenceKind.Observed, candidate.MacAddress, candidate.LastObservedAt));
        foreach (var port in candidate.ObservedOpenPorts)
            evidence.Add(new DeviceEvidence($"open-port-{port}", "tcp-probe", EvidenceKind.Observed, port.ToString(), candidate.LastObservedAt));
        foreach (var hint in candidate.ProtocolHints)
            evidence.Add(new DeviceEvidence($"protocol-hint-{hint}", "tcp-probe", EvidenceKind.Inferred, hint, candidate.LastObservedAt));
        return evidence;
    }

    private static DeviceFingerprint Classify(
        NetworkCandidate candidate,
        IReadOnlyList<DeviceEvidence> evidence,
        IReadOnlyList<ProtocolIdentificationResult> attempts,
        string? manufacturerHint)
    {
        var verified = attempts.Where(a => a.Verified).ToList();
        var authRequired = attempts.Where(a => a.AuthenticationRequirement is not null).ToList();

        if (verified.Count > 0)
        {
            var primary = verified[0];
            var protocols = verified.Select(v => v.Protocol).Distinct().ToList();
            // A validated handshake proves the communication protocol only. It never proves that this
            // device's attendance retrieval works: the adapter supports it, but it is not verified here.
            var adapterSupportsAttendance = verified.Any(v => v.Capabilities.Contains("attendance-retrieval:adapter-supported")
                || v.Capabilities.Contains("attendance-retrieval:supported"));
            return new DeviceFingerprint(
                candidate.Address.ToString(), candidate.Interface.Id, IdentificationState.ProtocolVerified, IdentificationConfidence.High,
                primary.Manufacturer, manufacturerHint, primary.Model, primary.SerialNumber, primary.FirmwareVersion,
                primary.MacAddress ?? candidate.MacAddress, protocols, evidence,
                verified.SelectMany(v => v.Capabilities).Distinct().ToList(),
                null,
                adapterSupportsAttendance
                    ? "Protocol verified. The adapter supports attendance retrieval, but retrieval has not been verified on this device. Register and synchronize to confirm."
                    : verified.Any(v => v.Capabilities.Contains("access-event-retrieval:adapter-supported"))
                        ? "Protocol verified. Access-event retrieval is adapter-supported; attendance is not supported. Register only as an access controller."
                        : "Protocol verified, but attendance retrieval is not supported for this device family. Do not register it as an attendance terminal.",
                DateTime.UtcNow);
        }

        if (authRequired.Count > 0)
        {
            var requirement = string.Join(" ", authRequired.Select(a => a.AuthenticationRequirement).Distinct());
            return new DeviceFingerprint(
                candidate.Address.ToString(), candidate.Interface.Id, IdentificationState.AuthenticationRequired,
                IdentificationConfidence.Medium, null, manufacturerHint, null, null, null, candidate.MacAddress,
                Array.Empty<string>(), evidence, attempts.SelectMany(a => a.Capabilities).Distinct().ToList(),
                requirement, "Enter the required credentials or communication key to complete verification.", DateTime.UtcNow);
        }

        var biometricPortOpen = candidate.ObservedOpenPorts.Any(p => BiometricHintPorts.Contains(p));
        if (biometricPortOpen)
        {
            return new DeviceFingerprint(
                candidate.Address.ToString(), candidate.Interface.Id, IdentificationState.PossibleBiometricDevice,
                IdentificationConfidence.Low, null, manufacturerHint, null, null, null, candidate.MacAddress,
                Array.Empty<string>(), evidence, Array.Empty<string>(), null,
                "A biometric-relevant port is open but no protocol handshake validated it. Verify before registering.", DateTime.UtcNow);
        }

        if (attempts.Count > 0)
        {
            return new DeviceFingerprint(
                candidate.Address.ToString(), candidate.Interface.Id, IdentificationState.UnsupportedProtocol,
                IdentificationConfidence.Low, null, manufacturerHint, null, null, null, candidate.MacAddress,
                Array.Empty<string>(), evidence, Array.Empty<string>(), null,
                "The device did not respond with a recognised biometric protocol. It may be a router, printer or generic service.", DateTime.UtcNow);
        }

        if (manufacturerHint is not null)
        {
            return new DeviceFingerprint(
                candidate.Address.ToString(), candidate.Interface.Id, IdentificationState.ManufacturerSuspected,
                IdentificationConfidence.Low, null, manufacturerHint, null, null, null, candidate.MacAddress,
                Array.Empty<string>(), evidence, Array.Empty<string>(), null,
                "MAC manufacturer is a hint only. Run protocol identification to confirm the communication protocol.", DateTime.UtcNow);
        }

        return new DeviceFingerprint(
            candidate.Address.ToString(), candidate.Interface.Id, IdentificationState.NetworkCandidate,
            IdentificationConfidence.Low, null, null, null, null, null, candidate.MacAddress,
            Array.Empty<string>(), evidence, Array.Empty<string>(), null,
            "Reachable network candidate with no biometric protocol evidence.", DateTime.UtcNow);
    }
}
