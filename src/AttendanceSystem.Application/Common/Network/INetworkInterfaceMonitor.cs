using System;
using System.Collections.Generic;
using System.Reactive.Subjects;

namespace AttendanceSystem.Application.Common.Network;

public interface INetworkInterfaceMonitor : IDisposable
{
    IObservable<NetworkChange> Changes { get; }
    IReadOnlyList<NetworkInterfaceInfo> GetActiveInterfaces();
}

public record NetworkChange
{
    public NetworkChangeKind Kind { get; }
    public string? InterfaceId { get; }

    public NetworkChange(NetworkChangeKind kind, string? interfaceId = null)
    {
        Kind = kind;
        InterfaceId = interfaceId;
    }
}

public enum NetworkChangeKind
{
    AddressAdded,
    AddressRemoved,
    AddressChanged,
    AvailabilityChanged,
    InterfaceAdded,
    InterfaceRemoved,
}
