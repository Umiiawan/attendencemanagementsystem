using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Network;

/// <summary>
/// Cross-platform IPv4 neighbor-table provider. Uses the operating system's own <c>ip</c> or
/// <c>arp</c> command through ProcessStartInfo.ArgumentList (never a shell), with a strict
/// timeout and graceful degradation on permission failures or unavailable commands.
/// </summary>
public sealed class NeighborTableProvider : INeighborTableProvider
{
    private readonly ILogger<NeighborTableProvider> _logger;
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(4);

    public NeighborTableProvider(ILogger<NeighborTableProvider> logger) => _logger = logger;

    public async Task<IReadOnlyList<NeighborEntry>> GetNeighborsAsync(CancellationToken cancellationToken = default)
    {
        var (fileName, arguments, source) = ResolveCommand();
        if (fileName is null) return Array.Empty<NeighborEntry>();

        try
        {
            var output = await RunCommandAsync(fileName, arguments, cancellationToken);
            return NeighborTableParser.Parse(output, source);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogDebug(exception, "Neighbor table query via {Command} failed", fileName);
            return Array.Empty<NeighborEntry>();
        }
    }

    private static (string? FileName, string[] Arguments, string Source) ResolveCommand()
    {
        if (OperatingSystem.IsLinux())
            return ("ip", new[] { "-4", "neigh", "show" }, "ip-neigh");
        if (OperatingSystem.IsMacOS())
            return ("arp", new[] { "-a" }, "arp");
        if (OperatingSystem.IsWindows())
            return ("arp", new[] { "-a" }, "arp");
        return (null, Array.Empty<string>(), "none");
    }

    private static async Task<string> RunCommandAsync(string fileName, string[] arguments, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(CommandTimeout);

        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        var stdout = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeoutCts.Token);
        await process.WaitForExitAsync(timeoutCts.Token);
        await stderr; // drain so a non-empty stderr cannot block the process
        return await stdout;
    }
}
