# 🧩 DAL (Device Abstraction Layer) — C# Interface Skeleton

"Mujhe lagta hai aap **Option 1 (DAL skeleton)** chahte hain — 'o3n' ko 'one' samajh raha hoon. Agar galat ho to bata dein, main doosra option de doonga."

Yeh DAL ka complete skeleton hai. AI agent isse seedha project mein daal ke ZKTeco/Hikvision drivers fill kar sakta hai.

---

## 1. Core Interfaces

```csharp
// ========== Models/Common.cs ==========
namespace AttendanceSystem.DAL.Models;

public record DeviceInfo(
    string Brand,
    string Model,
    string SerialNumber,
    string FirmwareVersion,
    int UserCount,
    int LogCount,
    bool IsOnline
);

public record DeviceUser(
    string EmpCode,
    string Name,
    string? CardNumber,
    int? FingerprintId,
    int? FaceTemplateId,
    bool IsActive
);

public record PunchRecord(
    string EmpCode,
    DateTime PunchTime,
    VerificationType Verification,
    string? DoorDirection,       // "in" / "out" / null
    string RawPayload
);

public record AccessRule(
    string EmpCode,
    int DoorIndex,               // device-level door/port
    string TimeZoneName,
    DateTime? ValidFrom,
    DateTime? ValidTo
);

public record DoorEventRecord(
    string? EmpCode,
    DateTime EventTime,
    DoorEventResult Result,
    string? Reason
);

public enum VerificationType { Face, Fingerprint, Card, Pin, Unknown }
public enum DoorEventResult { Granted, Denied, Forced, HeldOpen, EmergencyUnlock }

public class DeviceConnection
{
    public string IpAddress { get; init; } = "";
    public int Port { get; init; }
    public string Protocol { get; init; } = "";
    public string? Username { get; init; }
    public string? Password { get; init; }
    public Dictionary<string, string> ExtraConfig { get; init; } = new();
}
```

```csharp
// ========== IDeviceDriver.cs ==========
namespace AttendanceSystem.DAL;

using AttendanceSystem.DAL.Models;

public interface IDeviceDriver
{
    // Identity
    string Brand { get; }                       // "zkteco", "hikvision", "suprema"
    bool IsConnected { get; }

    // Connection lifecycle
    Task<bool> TestConnectionAsync(DeviceConnection conn, CancellationToken ct = default);
    Task ConnectAsync(DeviceConnection conn, CancellationToken ct = default);
    Task DisconnectAsync();

    // Device info
    Task<DeviceInfo> GetInfoAsync(CancellationToken ct = default);

    // User management
    Task<IReadOnlyList<DeviceUser>> PullUsersAsync(CancellationToken ct = default);
    Task PushUserAsync(DeviceUser user, CancellationToken ct = default);
    Task DeleteUserAsync(string empCode, CancellationToken ct = default);

    // Enrollment
    Task<int> StartEnrollmentAsync(string empCode, VerificationType type, CancellationToken ct = default);

    // Attendance logs
    Task<IReadOnlyList<PunchRecord>> PullPunchesAsync(DateTime since, CancellationToken ct = default);
    Task ClearPunchesAsync(CancellationToken ct = default);

    // Access control rules
    Task PushAccessRulesAsync(IReadOnlyList<AccessRule> rules, CancellationToken ct = default);
    Task<IReadOnlyList<DoorEventRecord>> PullDoorEventsAsync(DateTime since, CancellationToken ct = default);

    // Door control (agar device lock relay support karta ho)
    Task UnlockDoorAsync(int doorIndex, int seconds, CancellationToken ct = default);
    Task LockDoorAsync(int doorIndex, CancellationToken ct = default);

    // Real-time event subscription (agar device support karta ho)
    event EventHandler<PunchRecord>? PunchReceived;
    event EventHandler<DoorEventRecord>? DoorEventReceived;
}
```

---

## 2. Base Class (Common Logic)

```csharp
// ========== DeviceDriverBase.cs ==========
namespace AttendanceSystem.DAL.Base;

using AttendanceSystem.DAL.Models;
using Microsoft.Extensions.Logging;

public abstract class DeviceDriverBase : IDeviceDriver, IAsyncDisposable
{
    protected readonly ILogger Logger;
    protected DeviceConnection? Connection;
    protected bool Connected;

    protected DeviceDriverBase(ILogger logger) => Logger = logger;

    public abstract string Brand { get; }
    public bool IsConnected => Connected;

    public abstract Task<bool> TestConnectionAsync(DeviceConnection conn, CancellationToken ct = default);
    public abstract Task ConnectAsync(DeviceConnection conn, CancellationToken ct = default);
    public abstract Task DisconnectAsync();
    public abstract Task<DeviceInfo> GetInfoAsync(CancellationToken ct = default);

    public abstract Task<IReadOnlyList<DeviceUser>> PullUsersAsync(CancellationToken ct = default);
    public abstract Task PushUserAsync(DeviceUser user, CancellationToken ct = default);
    public abstract Task DeleteUserAsync(string empCode, CancellationToken ct = default);
    public abstract Task<int> StartEnrollmentAsync(string empCode, VerificationType type, CancellationToken ct = default);

    public abstract Task<IReadOnlyList<PunchRecord>> PullPunchesAsync(DateTime since, CancellationToken ct = default);
    public abstract Task ClearPunchesAsync(CancellationToken ct = default);

    public abstract Task PushAccessRulesAsync(IReadOnlyList<AccessRule> rules, CancellationToken ct = default);
    public abstract Task<IReadOnlyList<DoorEventRecord>> PullDoorEventsAsync(DateTime since, CancellationToken ct = default);

    public virtual Task UnlockDoorAsync(int doorIndex, int seconds, CancellationToken ct = default)
        => throw new NotSupportedException($"{Brand} does not support door unlock.");

    public virtual Task LockDoorAsync(int doorIndex, CancellationToken ct = default)
        => throw new NotSupportedException($"{Brand} does not support door lock.");

    public event EventHandler<PunchRecord>? PunchReceived;
    public event EventHandler<DoorEventRecord>? DoorEventReceived;

    protected void RaisePunch(PunchRecord p) => PunchReceived?.Invoke(this, p);
    protected void RaiseDoorEvent(DoorEventRecord e) => DoorEventReceived?.Invoke(this, e);

    protected void EnsureConnected()
    {
        if (!Connected) throw new InvalidOperationException($"Device ({Brand}) not connected.");
    }

    public virtual async ValueTask DisposeAsync()
    {
        try { await DisconnectAsync(); } catch { /* ignore */ }
        GC.SuppressFinalize(this);
    }
}
```

---

## 3. ZKTeco Driver Stub

```csharp
// ========== ZKTecoDriver.cs ==========
namespace AttendanceSystem.DAL.Drivers;

using AttendanceSystem.DAL.Base;
using AttendanceSystem.DAL.Models;
using Microsoft.Extensions.Logging;
// using zkemkeeper;  // <-- official SDK DLL reference (COM interop)

public class ZKTecoDriver : DeviceDriverBase
{
    // private CZKEM _zk = new();   // SDK object
    // private int _machineNumber = 1;

    public ZKTecoDriver(ILogger<ZKTecoDriver> logger) : base(logger) { }

    public override string Brand => "zkteco";

    public override async Task<bool> TestConnectionAsync(DeviceConnection conn, CancellationToken ct = default)
    {
        // TODO: _zk.Connect_Net(conn.IpAddress, conn.Port)
        // return _zk.IsConnected
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task ConnectAsync(DeviceConnection conn, CancellationToken ct = default)
    {
        // TODO:
        // if (!_zk.Connect_Net(conn.IpAddress, conn.Port))
        //     throw new Exception("ZKTeco connect failed");
        // _zk.RegEvent(_machineNumber, 65535);
        // _zk.OnAttTransactionEx += OnPunchEvent;  // real-time hook
        // _zk.EnableDevice(_machineNumber, true);
        // Connected = true;
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task DisconnectAsync()
    {
        // TODO: _zk.Disconnect(); Connected = false;
        await Task.CompletedTask;
    }

    public override async Task<DeviceInfo> GetInfoAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: _zk.GetDeviceInfo(...) → model, serial, firmware, users, logs
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task<IReadOnlyList<DeviceUser>> PullUsersAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: _zk.ReadAllUserID / SSR_GetAllUserInfo → list
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task PushUserAsync(DeviceUser user, CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: _zk.SetUserInfo(...) + SetUserCard + SetUserFace/FingerTemplate
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task DeleteUserAsync(string empCode, CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: _zk.SSR_DeleteEnrollData(...)
        await Task.CompletedTask;
    }

    public override async Task<int> StartEnrollmentAsync(string empCode, VerificationType type, CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: _zk.StartEnrollEx(empCode, enrollId, typeFlag)
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task<IReadOnlyList<PunchRecord>> PullPunchesAsync(DateTime since, CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO:
        // _zk.ReadGeneralLogData(_machineNumber)
        // loop: _zk.SSR_GetGeneralLogData(..., out time) → PunchRecord
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task ClearPunchesAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: _zk.ClearGLog(_machineNumber)
        await Task.CompletedTask;
    }

    public override async Task PushAccessRulesAsync(IReadOnlyList<AccessRule> rules, CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: per employee → _zk.SetUserDoorAuth or SetUserTimeZone
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task<IReadOnlyList<DoorEventRecord>> PullDoorEventsAsync(DateTime since, CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: _zk.ReadNewGLogData / door events
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    public override async Task UnlockDoorAsync(int doorIndex, int seconds, CancellationToken ct = default)
    {
        EnsureConnected();
        // TODO: _zk.ACUnlock(doorIndex, seconds)
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    // Real-time event handler (SDK hook)
    // private void OnPunchEvent(string enrollNumber, DateTime time, int verifyMode, ...)
    // {
    //     RaisePunch(new PunchRecord(enrollNumber, time, MapVerify(verifyMode), null, ""));
    // }
}
```

---

## 4. Hikvision Driver Stub (HTTP/ISAPI)

```csharp
// ========== HikvisionDriver.cs ==========
namespace AttendanceSystem.DAL.Drivers;

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AttendanceSystem.DAL.Base;
using AttendanceSystem.DAL.Models;
using Microsoft.Extensions.Logging;

public class HikvisionDriver : DeviceDriverBase
{
    private readonly HttpClient _http = new();

    public HikvisionDriver(ILogger<HikvisionDriver> logger) : base(logger) { }
    public override string Brand => "hikvision";

    public override async Task<bool> TestConnectionAsync(DeviceConnection conn, CancellationToken ct = default)
    {
        try
        {
            var url = $"http://{conn.IpAddress}:{conn.Port}/ISAPI/System/deviceInfo";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            AddDigestAuth(req, conn);
            var res = await _http.SendAsync(req, ct);
            return res.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Hikvision test connection failed");
            return false;
        }
    }

    public override async Task ConnectAsync(DeviceConnection conn, CancellationToken ct = default)
    {
        Connection = conn;
        // Hikvision mostly stateless HTTP — just verify reachability
        if (!await TestConnectionAsync(conn, ct))
            throw new Exception("Hikvision device not reachable");
        Connected = true;
    }

    public override Task DisconnectAsync()
    {
        Connected = false;
        return Task.CompletedTask;
    }

    public override async Task<DeviceInfo> GetInfoAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        // GET /ISAPI/System/deviceInfo → parse XML → model, serial, firmware
        throw new NotImplementedException();
    }

    public override async Task<IReadOnlyList<DeviceUser>> PullUsersAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        // GET /ISAPI/AccessControl/UserInfo/Search?format=json (digest auth)
        throw new NotImplementedException();
    }

    public override async Task PushUserAsync(DeviceUser user, CancellationToken ct = default)
    {
        EnsureConnected();
        // POST /ISAPI/AccessControl/UserInfo/Record?format=json
        throw new NotImplementedException();
    }

    public override async Task DeleteUserAsync(string empCode, CancellationToken ct = default)
    {
        EnsureConnected();
        // PUT /ISAPI/AccessControl/UserInfo/Delete?format=json
        throw new NotImplementedException();
    }

    public override Task<int> StartEnrollmentAsync(string empCode, VerificationType type, CancellationToken ct = default)
        => throw new NotSupportedException("Hikvision enrollment must be done on-device UI.");

    public override async Task<IReadOnlyList<PunchRecord>> PullPunchesAsync(DateTime since, CancellationToken ct = default)
    {
        EnsureConnected();
        // POST /ISAPI/AccessControl/AcsEvent?format=json (search by date range)
        throw new NotImplementedException();
    }

    public override Task ClearPunchesAsync(CancellationToken ct = default)
        => Task.CompletedTask;  // ISAPI usually doesn't allow log clear

    public override async Task PushAccessRulesAsync(IReadOnlyList<AccessRule> rules, CancellationToken ct = default)
    {
        EnsureConnected();
        // POST /ISAPI/AccessControl/UserRight/Record
        throw new NotImplementedException();
    }

    public override async Task<IReadOnlyList<DoorEventRecord>> PullDoorEventsAsync(DateTime since, CancellationToken ct = default)
    {
        EnsureConnected();
        // Same as PullPunches but with door-event filtering (major/minor event types)
        throw new NotImplementedException();
    }

    public override async Task UnlockDoorAsync(int doorIndex, int seconds, CancellationToken ct = default)
    {
        EnsureConnected();
        // PUT /ISAPI/AccessControl/RemoteControl/door/{doorIndex}
        throw new NotImplementedException();
    }

    private static void AddDigestAuth(HttpRequestMessage req, DeviceConnection conn)
    {
        if (conn.Username is null) return;
        var creds = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{conn.Username}:{conn.Password}"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", creds);
        // Note: Hikvision typically needs Digest — use HttpClientHandler with NetworkCredential in production
    }
}
```

---

## 5. Driver Factory (Brand → Driver)

```csharp
// ========== DeviceDriverFactory.cs ==========
namespace AttendanceSystem.DAL;

using AttendanceSystem.DAL.Drivers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public interface IDeviceDriverFactory
{
    IDeviceDriver Create(string brand);
}

public class DeviceDriverFactory : IDeviceDriverFactory
{
    private readonly IServiceProvider _sp;
    private readonly ILoggerFactory _logFactory;

    public DeviceDriverFactory(IServiceProvider sp, ILoggerFactory logFactory)
    {
        _sp = sp;
        _logFactory = logFactory;
    }

    public IDeviceDriver Create(string brand) => brand.ToLowerInvariant() switch
    {
        "zkteco"    => new ZKTecoDriver(_logFactory.CreateLogger<ZKTecoDriver>()),
        "hikvision" => new HikvisionDriver(_logFactory.CreateLogger<HikvisionDriver>()),
        // "suprema" => new SupremaDriver(...),
        _ => throw new NotSupportedException($"Brand '{brand}' is not supported.")
    };
}
```

> **Naya brand add karna = 1 naya class** jo `DeviceDriverBase` extend kare + factory mein 1 line. Baaki poora system chalta rahega — yahi DAL ka asli faida hai.

---

## 6. Connection Manager (Ek Jagah Sab Drivers)

```csharp
// ========== DeviceConnectionManager.cs ==========
namespace AttendanceSystem.DAL;

using System.Collections.Concurrent;

public class DeviceConnectionManager : IAsyncDisposable
{
    private readonly IDeviceDriverFactory _factory;
    private readonly ConcurrentDictionary<Guid, IDeviceDriver> _active = new();

    public DeviceConnectionManager(IDeviceDriverFactory factory) => _factory = factory;

    public async Task<IDeviceDriver> GetOrConnectAsync(
        Guid deviceId, string brand, Models.DeviceConnection conn, CancellationToken ct = default)
    {
        if (_active.TryGetValue(deviceId, out var existing) && existing.IsConnected)
            return existing;

        var driver = _factory.Create(brand);
        await driver.ConnectAsync(conn, ct);
        _active[deviceId] = driver;
        return driver;
    }

    public IDeviceDriver? Get(Guid deviceId)
        => _active.TryGetValue(deviceId, out var d) ? d : null;

    public async Task DisconnectAsync(Guid deviceId)
    {
        if (_active.TryRemove(deviceId, out var d))
            await d.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var d in _active.Values) await d.DisposeAsync();
        _active.Clear();
    }
}
```

---

## 7. Background Sync Service (Windows Service Host)

```csharp
// ========== DeviceSyncWorker.cs ==========
namespace AttendanceSystem.Worker;

using AttendanceSystem.DAL;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

public class DeviceSyncWorker : BackgroundService
{
    private readonly IDeviceRepository _devices;         // DB se devices list
    private readonly DeviceConnectionManager _connections;
    private readonly IPunchProcessor _punchProcessor;    // attendance_logs → summaries
    private readonly ILogger<DeviceSyncWorker> _logger;

    public DeviceSyncWorker(
        IDeviceRepository devices,
        DeviceConnectionManager connections,
        IPunchProcessor punchProcessor,
        ILogger<DeviceSyncWorker> logger)
    {
        _devices = devices; _connections = connections;
        _punchProcessor = punchProcessor; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var all = await _devices.GetActiveAsync(ct);
            foreach (var d in all)
            {
                try
                {
                    var conn = new Models.DeviceConnection
                    {
                        IpAddress = d.IpAddress, Port = d.Port, Protocol = d.Protocol
                    };
                    var driver = await _connections.GetOrConnectAsync(d.Id, d.Brand, conn, ct);

                    // Pull punches since last sync
                    var since = d.LastSyncAt ?? DateTime.UtcNow.AddDays(-1);
                    var punches = await driver.PullPunchesAsync(since, ct);
                    await _punchProcessor.StoreAndProcessAsync(d.Id, punches, ct);

                    await _devices.UpdateLastSyncAsync(d.Id, DateTime.UtcNow, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Sync failed for device {Device} ({Brand})", d.Name, d.Brand);
                }
            }
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }
    }
}
```

**Registration in `Program.cs` (Worker host):**
```csharp
builder.Services.AddSingleton<IDeviceDriverFactory, DeviceDriverFactory>();
builder.Services.AddSingleton<DeviceConnectionManager>();
builder.Services.AddHostedService<DeviceSyncWorker>();
```

---

## 🎯 Ye Skeleton Kyun Important Hai

1. **Core system device-agnostic** — baaki saara code (dashboard, attendance engine, access rules) sirf `IDeviceDriver` jaanta hai. Kal Suprema add karna ho → sirf `SupremaDriver` class likho.
2. **Real-time + polling dono** — `PunchReceived` event live updates ke liye, `PullPunchesAsync` fallback ke liye (agar device disconnect ho jaye).
3. **Async-first** — LAN I/O blocking nahi karega, multi-device parallel sync ho sakega.
4. **Fault isolation** — ek device crash ho to `DeviceSyncWorker` ka `try/catch` baaki devices ko nahi rokega.
5. **Testable** — `IDeviceDriver` mock kar ke poora attendance engine bina hardware test ho sakta hai.

---

