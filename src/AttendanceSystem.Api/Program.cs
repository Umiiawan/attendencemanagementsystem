using AttendanceSystem.Api.Extensions;
using AttendanceSystem.Api.Events;
using AttendanceSystem.Api.Middleware;
using AttendanceSystem.Infrastructure.Network;
using AttendanceSystem.Realtime.Hubs;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Hosting;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService();

builder.WebHost.UseUrls(builder.Configuration["ASPNETCORE_URLS"] ?? "http://127.0.0.1:5000");

builder.Host.UseSerilog((context, services, configuration) =>
    configuration.ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

builder.Services.AddControllers();
builder.Services.AddSignalR();
builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection("Outbox"));
builder.Services.AddHostedService<OutboxEventDispatcher>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddAttendanceSystem(builder.Configuration);
builder.Services.AddHostedService<BackgroundDiscoveryService>();
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<GzipCompressionProvider>();
    options.Providers.Add<BrotliCompressionProvider>();
});
builder.Services.Configure<GzipCompressionProviderOptions>(options =>
    options.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
    options.Level = System.IO.Compression.CompressionLevel.Fastest);

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Database connection string is missing. Configure ConnectionStrings__Default.");
}

builder.Services.AddHealthChecks()
    .AddNpgSql(connectionString, name: "postgresql", tags: ["ready"]);

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (allowedOrigins.Length > 0)
    {
        policy.WithOrigins(allowedOrigins);
    }
    else
    {
        policy.SetIsOriginAllowed(_ => false);
    }

    policy.AllowAnyHeader().AllowAnyMethod();
}));

var app = builder.Build();

app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self' ws: wss:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    if (context.Request.IsHttps)
        context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    await next();
});

if (app.Configuration.GetValue<bool>("Https:Redirect"))
    app.UseHttpsRedirection();

app.UseCors();
app.UseResponseCompression();
// Serve the SPA from wwwroot in production, or directly from frontend/dist during development.
var spaRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (!File.Exists(Path.Combine(spaRoot, "index.html")))
{
    var devRoot = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "frontend", "dist"));
    if (Directory.Exists(devRoot)) spaRoot = devRoot;
}
if (Directory.Exists(spaRoot))
{
    var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(spaRoot);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    // Backup files are never web assets, even if an administrator misconfigures the backup directory.
    app.Use(async (context, next) =>
    {
        var path = context.Request.Path.Value ?? "";
        if (path.EndsWith(".dump", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".dump.assets.zip", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".dump.enc", StringComparison.OrdinalIgnoreCase) ||
            path.Split('/').Any(x => x.StartsWith(".incomplete-", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await next();
    });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
}

app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<LicenseGuardMiddleware>();

app.MapControllers();
app.MapHub<AttendanceHub>("/ws/attendance");
app.MapHub<DoorEventsHub>("/ws/doors");
app.MapHub<DeviceStatusHub>("/ws/devices");
app.MapHealthChecks("/health").AllowAnonymous();

// SPA fallback: client routes only. API, health and realtime paths are never rewritten.
app.MapFallback(async context =>
{
    var path = context.Request.Path;
    if (path.StartsWithSegments("/api") || path.StartsWithSegments("/health") || path.StartsWithSegments("/ws"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    var index = Path.Combine(spaRoot, "index.html");
    if (!File.Exists(index))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    context.Response.ContentType = "text/html";
    await context.Response.SendFileAsync(index);
}).AllowAnonymous();

app.Run();

public partial class Program { }
