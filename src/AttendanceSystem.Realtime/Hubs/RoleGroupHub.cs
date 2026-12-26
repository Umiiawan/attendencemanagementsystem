using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace AttendanceSystem.Realtime.Hubs;

public abstract class RoleGroupHub<TClient> : Hub<TClient> where TClient : class
{
    private static readonly TimeSpan RevalidationInterval = TimeSpan.FromSeconds(30);

    private static IEnumerable<string> GroupsFor(System.Security.Claims.ClaimsPrincipal? user)
    {
        var role = user?.FindFirst("role")?.Value;
        var permissions = user?.FindAll("perm").Select(claim => claim.Value) ?? Enumerable.Empty<string>();
        var groups = PermissionGroups.ForClaims(role, permissions).ToList();
        if (UserRoleNames.IsAdmin(role)) groups.Add("admin");
        return groups;
    }

    public override async Task OnConnectedAsync()
    {
        var context = Context;
        var scopeFactory = context.GetHttpContext()?.RequestServices.GetService<IServiceScopeFactory>();
        if (scopeFactory is null || !TryReadSession(context, out _, out _, out _))
        {
            context.Abort();
            return;
        }

        foreach (var group in GroupsFor(context.User))
            await Groups.AddToGroupAsync(context.ConnectionId, group);
        await base.OnConnectedAsync();
        // Capture the connection context and singleton scope factory, not the short-lived hub instance.
        _ = RevalidateForConnectionLifetimeAsync(context, scopeFactory, RevalidationInterval);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        foreach (var group in GroupsFor(Context.User))
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, group);
        await base.OnDisconnectedAsync(exception);
    }

    private static bool TryReadSession(HubCallerContext context, out Guid userId, out int tokenVersion, out long expiresAt)
    {
        userId = default;
        tokenVersion = default;
        expiresAt = default;
        var user = context.User;
        return Guid.TryParse(user?.FindFirst("sub")?.Value, out userId)
            && int.TryParse(user?.FindFirst("tv")?.Value, out tokenVersion)
            && long.TryParse(user?.FindFirst("exp")?.Value, out expiresAt)
            && expiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    // A failed or unavailable session check must close the connection rather than leave stale groups active.
    protected static async Task RevalidateForConnectionLifetimeAsync(
        HubCallerContext context, IServiceScopeFactory scopeFactory, TimeSpan interval)
    {
        var aborted = context.ConnectionAborted;
        try
        {
            while (!aborted.IsCancellationRequested)
            {
                if (!TryReadSession(context, out var userId, out var tokenVersion, out _))
                {
                    context.Abort();
                    return;
                }

                using (var scope = scopeFactory.CreateScope())
                {
                    var reader = scope.ServiceProvider.GetRequiredService<IUserSessionVersionReader>();
                    using var check = CancellationTokenSource.CreateLinkedTokenSource(aborted);
                    check.CancelAfter(interval);
                    int? current;
                    try
                    {
                        // The transport must fail closed even if a store fails to observe cancellation.
                        current = await reader.GetActiveTokenVersionAsync(userId, check.Token).WaitAsync(check.Token);
                    }
                    catch (OperationCanceledException) when (!aborted.IsCancellationRequested)
                    {
                        context.Abort();
                        return;
                    }
                    if (current != tokenVersion || check.IsCancellationRequested)
                    {
                        context.Abort();
                        return;
                    }
                }
                await Task.Delay(interval, aborted);
            }
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested) { }
        catch (Exception)
        {
            // Includes missing services, session-store errors and revalidation timeout.
            context.Abort();
        }
    }
}
