using AttendanceSystem.Application.Licensing;

namespace AttendanceSystem.Api.Middleware;

public sealed class LicenseGuardMiddleware
{
    public const string LicenseStatusItemKey = "LicenseStatus";

    private readonly RequestDelegate _next;
    private readonly ILogger<LicenseGuardMiddleware> _logger;

    public LicenseGuardMiddleware(
        RequestDelegate next,
        ILogger<LicenseGuardMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, ILicenseEnforcement enforcement)
    {
        var policy = await enforcement.GetAsync(context.RequestAborted);
        context.Items[LicenseStatusItemKey] = policy;

        // Release policy: passive ingestion, calculation, backups, reporting and renewal always work; only
        // management writes and ordinary door commands are blocked once the license is restricted.
        if (!policy.AllowManagementWrites &&
            IsWriteRequest(context.Request.Method) &&
            !IsWhitelisted(context.Request.Path))
        {
            _logger.LogWarning(
                "Rejected write request {Method} {Path} because the license is read-only",
                context.Request.Method,
                context.Request.Path);

            context.Response.StatusCode = StatusCodes.Status402PaymentRequired;
            await context.Response.WriteAsJsonAsync(
                new LicenseExpiredResponse(
                    policy.Mode == LicenseMode.ClockRollback ? "CLOCK_ROLLBACK" : "LICENSE_EXPIRED",
                    "License has expired",
                    policy.DaysRemaining),
                cancellationToken: context.RequestAborted);
            return;
        }

        await _next(context);
    }

    private static bool IsWriteRequest(string method)
        => HttpMethods.IsPost(method)
            || HttpMethods.IsPut(method)
            || HttpMethods.IsPatch(method)
            || HttpMethods.IsDelete(method);

    private static bool IsWhitelisted(PathString requestPath)
    {
        var path = requestPath.Value ?? string.Empty;

        if (IsPathOrChild(path, "/api/v1/license") ||
            IsPathOrChild(path, "/api/v1/public/license") ||
            IsPathOrChild(path, "/api/v1/public/onboarding") ||
            string.Equals(path, "/api/v1/auth/login", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, "/api/v1/reports/export", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 5 &&
            string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(segments[1], "v1", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(segments[2], "devices", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(segments[4], "pull-logs", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPathOrChild(string path, string basePath)
        => string.Equals(path, basePath, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(basePath + "/", StringComparison.OrdinalIgnoreCase);

    private sealed record LicenseExpiredResponse(
        string Error,
        string Message,
        int DaysRemaining);
}
