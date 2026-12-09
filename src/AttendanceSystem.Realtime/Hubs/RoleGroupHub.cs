using Microsoft.AspNetCore.SignalR;
namespace AttendanceSystem.Realtime.Hubs;
public abstract class RoleGroupHub<TClient>:Hub<TClient> where TClient:class
{
 private static readonly string[] Roles=["admin","hr","guard"];
 public override async Task OnConnectedAsync(){foreach(var role in Roles)if(Context.User?.IsInRole(role)==true)await Groups.AddToGroupAsync(Context.ConnectionId,role);await base.OnConnectedAsync();}
 public override async Task OnDisconnectedAsync(Exception? exception){foreach(var role in Roles)if(Context.User?.IsInRole(role)==true)await Groups.RemoveFromGroupAsync(Context.ConnectionId,role);await base.OnDisconnectedAsync(exception);}
}
