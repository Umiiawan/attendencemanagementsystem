using System.Net;
using System.Text.RegularExpressions;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class DeviceService(
    AppDbContext db,
    IDeviceDriverFactory driverFactory,
    IDeviceCredentialProtector protector,
    DeviceCredentialResolver credentials,
    ILicenseEnforcement license,
    IDeviceNetworkPolicy networkPolicy,
    DeviceSyncService syncService,
    ILogger<DeviceService> logger) : IDeviceService
{
    private static readonly HashSet<string> Protocols = new(StringComparer.OrdinalIgnoreCase) { "tcp", "udp", "isapi", "http", "https", "sdk" };

    public async Task<PagedResult<DeviceDto>> ListAsync(int page, int pageSize, string? brand, string? status, string? search, CancellationToken cancellationToken)
    {
        var query = db.Devices.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(brand)) query = query.Where(x => EF.Functions.ILike(x.Brand, brand.Trim()));
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => EF.Functions.ILike(x.Status, status.Trim()));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{EscapeLikePattern(search.Trim())}%";
            query = query.Where(x => EF.Functions.ILike(x.Name, pattern)
                || EF.Functions.ILike(x.Brand, pattern)
                || EF.Functions.ILike(x.Model ?? string.Empty, pattern)
                || EF.Functions.ILike(x.SerialNumber ?? string.Empty, pattern)
                || EF.Functions.ILike(x.IpAddress, pattern));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<DeviceDto>(items.Select(ToDto).ToList(), total, page, pageSize);
    }

    public async Task<DeviceDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return device is null ? null : ToDto(device);
    }

    public async Task<Result<DeviceDto>> CreateAsync(CreateDeviceRequest request, CancellationToken cancellationToken)
    {
        var validation = Validate(request.IpAddress, request.Port, request.Protocol, request.TimeZone, request.Brand, request.Name);
        if (validation is not null) return Result<DeviceDto>.Fail(validation, "INVALID_DEVICE");
        if (await HasAddressConflictAsync(request.IpAddress.Trim(), request.Port, null, cancellationToken))
            return Result<DeviceDto>.Fail("A device already exists at this IP address and port.", "DUPLICATE_DEVICE");

        var device = new AppDevice
        {
            Id = Guid.NewGuid(), Name = request.Name.Trim(), Brand = NormalizeBrand(request.Brand),
            Model = Clean(request.Model), SerialNumber = Clean(request.SerialNumber),
            IpAddress = request.IpAddress.Trim(), Port = request.Port, Protocol = request.Protocol.Trim().ToLowerInvariant(),
            TimeZone = Clean(request.TimeZone), TimeoutSeconds = request.TimeoutSeconds,
            SyncIntervalSeconds = request.SyncIntervalSeconds, IsEnabled = request.IsEnabled,
            Status = request.IsEnabled ? "offline" : "disabled"
        };
        ApplyCredentials(device, request.Credentials);
        db.Devices.Add(device);
        await db.SaveChangesAsync(cancellationToken);
        await TryAudit("device.create", device.Id, new { device.Name, device.Brand, device.IpAddress, device.Port }, cancellationToken);
        return Result<DeviceDto>.Ok(ToDto(device));
    }

    public async Task<Result<DeviceDto>> UpdateAsync(Guid id, UpdateDeviceRequest request, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return Result<DeviceDto>.Fail("Device was not found.", "NOT_FOUND");
        var validation = Validate(request.IpAddress, request.Port, request.Protocol, request.TimeZone, request.Brand, request.Name);
        if (validation is not null) return Result<DeviceDto>.Fail(validation, "INVALID_DEVICE");
        if (await HasAddressConflictAsync(request.IpAddress.Trim(), request.Port, id, cancellationToken))
            return Result<DeviceDto>.Fail("A device already exists at this IP address and port.", "DUPLICATE_DEVICE");

        device.Name = request.Name.Trim();
        device.Brand = NormalizeBrand(request.Brand);
        device.Model = Clean(request.Model);
        device.SerialNumber = Clean(request.SerialNumber);
        device.IpAddress = request.IpAddress.Trim();
        device.Port = request.Port;
        device.Protocol = request.Protocol.Trim().ToLowerInvariant();
        device.TimeZone = Clean(request.TimeZone);
        device.TimeoutSeconds = request.TimeoutSeconds;
        device.SyncIntervalSeconds = request.SyncIntervalSeconds;
        device.IsEnabled = request.IsEnabled;
        if (!request.IsEnabled) device.Status = "disabled";
        ApplyCredentials(device, request.Credentials);
        await db.SaveChangesAsync(cancellationToken);
        await TryAudit("device.update", device.Id, new { device.Name, device.Brand, device.IpAddress, device.Port, device.IsEnabled, CredentialsChanged = request.Credentials is not null }, cancellationToken);
        return Result<DeviceDto>.Ok(ToDto(device));
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return Result.Fail("Device was not found.", "NOT_FOUND");
        if (await db.AttendanceLogs.AnyAsync(x => x.DeviceId == id, cancellationToken)
            || await db.DoorEvents.AnyAsync(x => x.DeviceId == id, cancellationToken))
            return Result.Fail("Device has attendance or access history and cannot be deleted. Disable it instead.", "IN_USE");
        db.Devices.Remove(device);
        await db.SaveChangesAsync(cancellationToken);
        await TryAudit("device.delete", id, new { device.Name }, cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<DeviceConnectionResult>> TestConnectionAsync(Guid id, CancellationToken cancellationToken)
    {
        var (device, driver, error) = await ResolveAsync(id, cancellationToken);
        if (device is null) return Result<DeviceConnectionResult>.Fail(error!, "NOT_FOUND");
        try
        {
            var check = await driver!.TestConnectionAsync(credentials.Connection(device), cancellationToken);
            await RecordConnectionAsync(device, check.Connected, check.Message, check.Code, cancellationToken);
            return Result<DeviceConnectionResult>.Ok(new DeviceConnectionResult(check.Connected, check.Message, check.HttpStatusCode));
        }
        catch (InvalidOperationException exception)
        {
            return Result<DeviceConnectionResult>.Fail(exception.Message, "INVALID_CREDENTIALS");
        }
        catch (NotSupportedException exception)
        {
            return Result<DeviceConnectionResult>.Fail(exception.Message, "UNSUPPORTED_BRAND");
        }
    }

    public async Task<Result<DeviceDiagnosticsDto>> DiagnosticsAsync(Guid id, CancellationToken cancellationToken)
    {
        var (device, driver, error) = await ResolveAsync(id, cancellationToken);
        if (device is null) return Result<DeviceDiagnosticsDto>.Fail(error!, "NOT_FOUND");
        try
        {
            var connection = credentials.Connection(device);
            var info = await driver!.GetInfoAsync(connection, cancellationToken);
            var checkedAt = DateTimeOffset.UtcNow;
            await RecordConnectionAsync(device, info.Succeeded, info.Message, info.Code, cancellationToken);
            var capabilities = driver.Capabilities.ToString();
            device.Capabilities = capabilities.Length > 400 ? capabilities[..400] : capabilities;
            await db.SaveChangesAsync(cancellationToken);
            return Result<DeviceDiagnosticsDto>.Ok(new DeviceDiagnosticsDto(device.Id, device.Brand, info.Succeeded,
                info.Code, info.Message, null, info.Info, capabilities, checkedAt));
        }
        catch (InvalidOperationException exception)
        {
            return Result<DeviceDiagnosticsDto>.Fail(exception.Message, "INVALID_CREDENTIALS");
        }
    }

    public async Task<Result<DeviceCredentialsDto>> UpdateCredentialsAsync(Guid id, DeviceCredentialsRequest request, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return Result<DeviceCredentialsDto>.Fail("Device was not found.", "NOT_FOUND");
        var current = ReadStored(device);
        var values = new DeviceCredentialValues(
            request.Username ?? current.Username,
            request.Password is null ? current.Password : request.Password,
            request.CommunicationKey ?? current.CommunicationKey);
        if (values.IsEmpty)
        {
            device.CredentialsEncrypted = null;
            device.CredentialsUpdatedAt = DateTimeOffset.UtcNow;
        }
        else ApplyStored(device, values);
        await db.SaveChangesAsync(cancellationToken);
        await TryAudit("device.credentials.update", device.Id,
            new { HasUsername = !string.IsNullOrEmpty(values.Username), HasPassword = !string.IsNullOrEmpty(values.Password) }, cancellationToken);
        return Result<DeviceCredentialsDto>.Ok(CredentialsDto(device));
    }

    public async Task<Result<DeviceDto>> SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return Result<DeviceDto>.Fail("Device was not found.", "NOT_FOUND");
        device.IsEnabled = enabled;
        device.Status = enabled ? "offline" : "disabled";
        await db.SaveChangesAsync(cancellationToken);
        await TryAudit(enabled ? "device.enable" : "device.disable", device.Id, new { device.Name }, cancellationToken);
        return Result<DeviceDto>.Ok(ToDto(device));
    }

    public async Task<Result<DeviceSyncResultDto>> SyncNowAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return Result<DeviceSyncResultDto>.Fail("Device was not found.", "NOT_FOUND");
        var enforcement = await license.GetAsync(cancellationToken);
        if (!enforcement.AllowPassiveIngestion)
            return Result<DeviceSyncResultDto>.Fail("License policy blocks synchronization.", "LICENSE_RESTRICTED");
        var result = await syncService.SyncAsync(id, cancellationToken);
        await TryAudit("device.sync.manual", id, new { result.Succeeded, result.Code, result.PunchesStored, result.DoorEventsStored }, cancellationToken);
        return Result<DeviceSyncResultDto>.Ok(result);
    }

    public async Task<DeviceSyncStatusDto?> SyncStatusAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return null;
        var code = Enum.TryParse<DeviceErrorCode>(device.LastErrorCode, out var parsed) ? parsed : DeviceErrorCode.None;
        return new DeviceSyncStatusDto(device.Id, device.Status, device.LastSyncAt, device.LastAttemptAt,
            device.ConsecutiveFailures, device.NextAttemptAt, device.LastError, code, device.SyncCursor);
    }

    public async Task<Result<DeviceOperationResult>> SyncAsync(Guid id, CancellationToken cancellationToken)
    {
        var result = await SyncNowAsync(id, cancellationToken);
        return result.IsSuccess
            ? Result<DeviceOperationResult>.Ok(new DeviceOperationResult(result.Value!.Succeeded, result.Value.Message))
            : Result<DeviceOperationResult>.Fail(result.Error!, result.ErrorCode);
    }

    public async Task<Result<DeviceOperationResult>> UnlockAsync(Guid id, UnlockDeviceRequest request, CancellationToken cancellationToken)
    {
        var (device, driver, error) = await ResolveAsync(id, cancellationToken);
        if (device is null) return Result<DeviceOperationResult>.Fail(error!, "NOT_FOUND");
        var enforcement = await license.GetAsync(cancellationToken);
        if (!enforcement.AllowDoorControl)
            return Result<DeviceOperationResult>.Fail("License is restricted; remote door control is disabled.", "LICENSE_RESTRICTED");
        if (!driver!.Capabilities.HasFlag(DeviceCapability.DoorControl))
            return Result<DeviceOperationResult>.Fail("This device does not support remote door control.", "UNSUPPORTED_CAPABILITY");

        try
        {
            var result = await driver.UnlockAsync(credentials.Connection(device), request.DoorIndex, request.Seconds, cancellationToken);
            await TryAudit("device.unlock", device.Id, new { request.DoorIndex, request.Seconds, result.Succeeded, result.Code }, cancellationToken);
            return Result<DeviceOperationResult>.Ok(new DeviceOperationResult(result.Succeeded, result.Message));
        }
        catch (InvalidOperationException exception)
        {
            return Result<DeviceOperationResult>.Fail(exception.Message, "INVALID_CREDENTIALS");
        }
    }

    // ------------------------------------------------------------------ helpers

    private async Task<(AppDevice? Device, IDeviceDriver? Driver, string? Error)> ResolveAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return (null, null, "Device was not found.");
        try { return (device, driverFactory.Create(device.Brand), null); }
        catch (NotSupportedException exception) { return (null, null, exception.Message); }
    }

    private async Task RecordConnectionAsync(AppDevice device, bool connected, string message, DeviceErrorCode code, CancellationToken cancellationToken)
    {
        var tracked = await db.Devices.SingleAsync(x => x.Id == device.Id, cancellationToken);
        tracked.LastConnectedAt = connected ? DateTime.UtcNow : tracked.LastConnectedAt;
        tracked.LastError = connected ? null : Truncate(message, 1000);
        tracked.LastErrorCode = connected ? null : (code == DeviceErrorCode.None ? DeviceErrorCode.NetworkUnreachable.ToString() : code.ToString());
        if (connected) { tracked.Status = "online"; tracked.LastSeenAt = DateTime.UtcNow; tracked.ConsecutiveFailures = 0; }
        else if (tracked.Status != "disabled") tracked.Status = "error";
        await db.SaveChangesAsync(cancellationToken);
    }

    private void ApplyCredentials(AppDevice device, DeviceCredentialsRequest? request)
    {
        if (request is null) return;
        var current = ReadStored(device);
        var values = new DeviceCredentialValues(
            request.Username ?? current.Username,
            request.Password is null ? current.Password : request.Password,
            request.CommunicationKey ?? current.CommunicationKey);
        if (values.IsEmpty) { device.CredentialsEncrypted = null; device.CredentialsUpdatedAt = DateTimeOffset.UtcNow; }
        else ApplyStored(device, values);
    }

    private void ApplyStored(AppDevice device, DeviceCredentialValues values)
    {
        device.CredentialsEncrypted = protector.Protect(DeviceCredentialResolver.Serialize(values));
        device.CredentialsUpdatedAt = DateTimeOffset.UtcNow;
    }

    private DeviceCredentialValues ReadStored(AppDevice device)
    {
        if (string.IsNullOrWhiteSpace(device.CredentialsEncrypted)) return new(null, null, null);
        var json = protector.Unprotect(device.CredentialsEncrypted);
        return System.Text.Json.JsonSerializer.Deserialize<DeviceCredentialValues>(json,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(null, null, null);
    }

    private static DeviceCredentialsDto CredentialsDto(AppDevice device)
        => new(device.Id, device.CredentialsEncrypted is not null, device.CredentialsEncrypted is not null,
            device.CredentialsEncrypted is not null, device.CredentialsUpdatedAt);

    private string? Validate(string host, int port, string protocol, string? timeZone, string brand, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Device name is required.";
        if (string.IsNullOrWhiteSpace(host)) return "Device address is required.";
        if (port is < 1 or > 65535) return "Device port must be between 1 and 65535.";
        if (!Protocols.Contains(protocol.Trim())) return "Protocol must be one of tcp, udp, isapi, http, https or sdk.";
        if (host.Length > 253) return "Device address is too long.";
        if (!IPAddress.TryParse(host, out _) && !Regex.IsMatch(host, @"^(?=.{1,253}$)([a-zA-Z0-9]([a-zA-Z0-9\-]{0,61}[a-zA-Z0-9])?\.)*[a-zA-Z0-9]([a-zA-Z0-9\-]{0,61}[a-zA-Z0-9])?$"))
            return "Device address must be a valid IP address or hostname.";
        var network = networkPolicy.Validate(host);
        if (!network.Allowed) return network.Message;
        if (!string.IsNullOrWhiteSpace(timeZone))
        {
            try { TimeZoneInfo.FindSystemTimeZoneById(timeZone.Trim()); }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return "Device time zone is not recognised (use an IANA or Windows identifier).";
            }
        }
        _ = brand;
        return null;
    }

    private static string NormalizeBrand(string brand) => brand.Trim().ToLowerInvariant() switch
    {
        "hikvision-isapi" => "hikvision",
        "zkteco-sdk" => "zkteco",
        var other => other
    };

    private async Task<bool> HasAddressConflictAsync(string host, int port, Guid? excludeId, CancellationToken cancellationToken)
        => await db.Devices.AnyAsync(x => x.Id != excludeId && x.IpAddress.ToLower() == host.ToLower() && x.Port == port, cancellationToken);

    private static DeviceDto ToDto(AppDevice x) => new(x.Id, x.Name, x.Brand, x.Model, x.SerialNumber, x.IpAddress, x.Port,
        x.Protocol, x.Status, x.IsEnabled, x.TimeZone, x.TimeoutSeconds, x.SyncIntervalSeconds, x.Capabilities ?? string.Empty,
        x.CredentialsEncrypted is not null, x.LastConnectedAt, x.LastSeenAt, x.LastSyncAt, x.LastError, x.SyncCursor);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
    private static string EscapeLikePattern(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private async Task TryAudit(string action, Guid id, object details, CancellationToken cancellationToken)
    {
        try
        {
            // Device audits deliberately exclude credentials and raw device responses.
            db.AuditLogs.Add(new AppAuditLog
            {
                Id = Guid.NewGuid(), Action = action, EntityType = "Device", EntityId = id,
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(details), CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to write device audit event {Action}", action);
        }
    }
}
