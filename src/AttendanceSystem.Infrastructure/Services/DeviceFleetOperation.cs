using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AttendanceSystem.Infrastructure.Services;

/// <summary>Non-blocking per-device exclusion shared by worker and API. PostgreSQL releases session locks on disconnect/crash.</summary>
public sealed class DeviceFleetOperation : IAsyncDisposable
{
    private const int Namespace = 0x484f0935;
    private const int SyncNamespace = 0x484f0936;
    private static readonly ConcurrentDictionary<Guid, bool> Local = new();
    private readonly Guid _id;
    private readonly NpgsqlConnection? _connection;
    private DeviceFleetOperation(Guid id, NpgsqlConnection? connection) { _id = id; _connection = connection; }
    public static int Key(Guid id) => BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(id.ToByteArray()));
    public static async Task<DeviceFleetOperation?> TryAcquireAsync(AppDbContext db, Guid id, CancellationToken ct, bool synchronization = false)
    {
        ct.ThrowIfCancellationRequested();
        if (!db.Database.IsNpgsql())
            return Local.TryAdd(id, synchronization) ? new(id, null) : null;
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()) { Pooling = false }.ConnectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@ns,@id)", connection);
            cmd.Parameters.AddWithValue("ns", Namespace);
            cmd.Parameters.AddWithValue("id", Key(id));
            if (await cmd.ExecuteScalarAsync(ct) is true)
            {
                if (synchronization)
                {
                    await using var marker = new NpgsqlCommand("SELECT pg_advisory_lock(@ns,@id)", connection);
                    marker.Parameters.AddWithValue("ns", SyncNamespace);
                    marker.Parameters.AddWithValue("id", Key(id));
                    await marker.ExecuteScalarAsync(ct);
                }
                return new(id, connection);
            }
            await connection.DisposeAsync();
            return null;
        }
        catch { await connection.DisposeAsync(); throw; }
    }
    public static async Task<HashSet<int>> ActiveKeysAsync(AppDbContext db, CancellationToken ct, bool synchronization = false)
    {
        if (!db.Database.IsNpgsql()) return Local.Where(x => !synchronization || x.Value).Select(x => Key(x.Key)).ToHashSet();
        await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT objid::bigint FROM pg_locks WHERE locktype='advisory' AND granted AND classid::bigint=@ns AND objsubid=2 AND database=(SELECT oid FROM pg_database WHERE datname=current_database())", connection);
        cmd.Parameters.AddWithValue("ns", (long)(synchronization ? SyncNamespace : Namespace));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var keys = new HashSet<int>();
        while (await reader.ReadAsync(ct)) keys.Add(unchecked((int)reader.GetInt64(0)));
        return keys;
    }
    public async ValueTask DisposeAsync()
    {
        if (_connection is null) { Local.TryRemove(_id, out _); return; }
        await _connection.DisposeAsync();
    }
}
