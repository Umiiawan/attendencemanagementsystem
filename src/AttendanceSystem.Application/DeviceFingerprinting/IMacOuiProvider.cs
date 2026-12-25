using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Application.DeviceFingerprinting;

/// <summary>Offline MAC OUI manufacturer lookup and administrator-controlled local import.</summary>
public interface IMacOuiProvider
{
    string? Lookup(string? macAddress);
}

public interface IMacOuiRegistry : IMacOuiProvider
{
    int Count { get; }

    /// <summary>Imports a validated IEEE-style or <c>prefix,vendor</c> CSV; returns the number of entries.</summary>
    Task<int> ImportAsync(System.IO.Stream file, CancellationToken cancellationToken = default);
}
