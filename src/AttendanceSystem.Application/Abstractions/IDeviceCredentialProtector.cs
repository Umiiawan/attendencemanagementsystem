namespace AttendanceSystem.Application.Abstractions;

/// <summary>
/// Encrypts device credentials at rest with an installation-specific key. Implementations must never log
/// plaintext or ciphertext and must fail closed when the key is unavailable or the payload is tampered with.
/// </summary>
public interface IDeviceCredentialProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
    bool IsConfigured { get; }
}

public sealed record DeviceCredentialValues(string? Username, string? Password, string? CommunicationKey)
{
    public bool IsEmpty => string.IsNullOrEmpty(Username) && string.IsNullOrEmpty(Password) && string.IsNullOrEmpty(CommunicationKey);
}
