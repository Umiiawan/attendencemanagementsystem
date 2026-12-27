using System.Text.Json;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>
/// Resolves connection credentials for a device: encrypted credentials first, then the legacy
/// <c>config_json</c> fields for installations created before Phase 2. Never logs or returns values
/// outside the driver call path.
/// </summary>
public sealed class DeviceCredentialResolver(IDeviceCredentialProtector protector, ILogger<DeviceCredentialResolver> logger, IDeviceNetworkPolicy? networkPolicy = null)
{
    public DeviceCredentialValues Resolve(AppDevice device)
    {
        if (!string.IsNullOrWhiteSpace(device.CredentialsEncrypted))
        {
            try
            {
                var json = protector.Unprotect(device.CredentialsEncrypted);
                var values = JsonSerializer.Deserialize<SerializedCredentials>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new DeviceCredentialValues(values?.Username, values?.Password, values?.CommunicationKey);
            }
            catch (Exception exception)
            {
                // Fail closed: never fall back to another source when stored credentials cannot be read.
                logger.LogError(exception, "Stored credentials for device {DeviceId} could not be decrypted; device operations are disabled", device.Id);
                throw new InvalidOperationException("Stored device credentials cannot be decrypted. Re-enter the device credentials.", exception);
            }
        }

        try
        {
            using var config = JsonDocument.Parse(device.ConfigJson);
            if (config.RootElement.ValueKind != JsonValueKind.Object) return new(null, null, null);
            return new(Read(config.RootElement, "username"), Read(config.RootElement, "password"), Read(config.RootElement, "communicationKey"));
        }
        catch (JsonException)
        {
            return new DeviceCredentialValues(null, null, null);
        }
    }

    public DeviceConnection Connection(AppDevice device)
    {
        var decision = (networkPolicy ?? new DeviceNetworkPolicy([], false)).Validate(device.IpAddress);
        if (!decision.Allowed) throw new InvalidOperationException(decision.Message);
        var credentials = Resolve(device);
        return new DeviceConnection(device.IpAddress, device.Port, device.Protocol, credentials.Username, credentials.Password,
            Math.Clamp(device.TimeoutSeconds <= 0 ? 5 : device.TimeoutSeconds, 1, 120), device.TimeZone, credentials.CommunicationKey, VendorDeviceId: device.SerialNumber, PinnedAddress: decision.PinnedAddress);
    }

    public static string Serialize(DeviceCredentialValues values)
        => JsonSerializer.Serialize(new SerializedCredentials(values.Username, values.Password, values.CommunicationKey));

    private static string? Read(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        return null;
    }

    private sealed record SerializedCredentials(string? Username, string? Password, string? CommunicationKey);
}
