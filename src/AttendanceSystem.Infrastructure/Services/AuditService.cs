using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Infrastructure.Persistence;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class AuditService : IAuditService
{
    private readonly AppDbContext _dbContext;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public AuditService(AppDbContext dbContext, IHttpContextAccessor httpContextAccessor)
    {
        _dbContext = dbContext;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task LogAsync(
        string action,
        string entityType,
        Guid? entityId,
        object? details,
        CancellationToken cancellationToken)
    {
        var httpContext = _httpContextAccessor.HttpContext;
        var subject = httpContext?.User.FindFirstValue("sub");
        Guid? userId = Guid.TryParse(subject, out var parsedUserId) ? parsedUserId : null;

        _dbContext.Set<AppAuditLog>().Add(new AppAuditLog
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details),
            IpAddress = httpContext?.Connection.RemoteIpAddress?.ToString(),
            CreatedAt = DateTime.UtcNow
        });

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
