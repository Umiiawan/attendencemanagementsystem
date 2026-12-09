using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace AttendanceSystem.VendorTool;

public sealed record GenerateInput(string CustomerName, string CustomerEmail, string Hwid, string? ProductName,
    int Months = 6, int GraceDays = 7, string Tier = "commercial", DateTime? ValidFrom = null);

public sealed record RenewInput(string RequestJson, int Months = 6, int GraceDays = 7, string Tier = "commercial");

public sealed record LicenseResponse(string FileName, string ContentBase64, Guid LicenseId, DateTime IssuedAt,
    DateTime ValidityStart, DateTime ExpiresAt);

public static class VendorGui
{
    public static async Task<int> RunAsync(string privatePath, string publicPath, string? dataDirectory, int port, bool openBrowser)
    {
        var store = new VendorStore(dataDirectory);
        privatePath = string.IsNullOrWhiteSpace(privatePath) ? VendorStore.DefaultPrivateKeyPath : privatePath;
        publicPath = string.IsNullOrWhiteSpace(publicPath) ? Path.Combine(Path.GetDirectoryName(privatePath)!, "public.pem") : publicPath;
        if (!File.Exists(privatePath))
        {
            LicenseSigner.GenerateKeys(privatePath, publicPath, force: false);
        }
        EnsureProtected(privatePath);
        if (!File.Exists(publicPath)) throw new InvalidOperationException($"Public key '{publicPath}' is missing; place the matching public key beside the private key.");

        var contentRoot = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot")) ? AppContext.BaseDirectory : Directory.GetCurrentDirectory();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], ContentRootPath = contentRoot });
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = builder.Build();
        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/api/state", () => Results.Ok(new
        {
            privateKeyPath = Path.GetFullPath(privatePath),
            publicKeyPath = Path.GetFullPath(publicPath),
            dataDirectory = store.DataDirectory,
            serverTime = DateTime.UtcNow,
            historyCount = store.Load().Count,
            defaultProduct = LicenseSigner.DefaultProductName
        }));

        app.MapPost("/api/license", (GenerateInput input) =>
        {
            var product = string.IsNullOrWhiteSpace(input.ProductName) ? LicenseSigner.DefaultProductName : input.ProductName;
            var file = LicenseSigner.Create(privatePath, input.Hwid, input.CustomerName, input.CustomerEmail,
                input.Months, input.GraceDays, input.Tier, product, input.ValidFrom);
            var payload = LicenseSigner.ReadPayload(file);
            var record = new IssuedLicenseRecord(payload.LicenseId, payload.Customer.Name, payload.Customer.Email, payload.Hwid,
                payload.ProductName, payload.IssuedAt, payload.ValidityStart ?? payload.IssuedAt, payload.ExpiresAt,
                payload.GraceDays, payload.Features.LicenseTier, "issued", $"license-{payload.Customer.Name.Replace(' ', '-').ToLowerInvariant()}.lic");
            store.Append(record);
            return Results.Ok(Response(file, record.FileName));
        });

        app.MapPost("/api/renew", (RenewInput input) =>
        {
            using var document = JsonDocument.Parse(input.RequestJson);
            var root = document.RootElement;
            string Read(params string[] names)
            {
                foreach (var name in names)
                    foreach (var property in root.EnumerateObject())
                        if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                            return property.Value.GetString() ?? string.Empty;
                return string.Empty;
            }
            var hwid = Read("hwid", "hardwareId", "machineId");
            var customer = Read("customerName", "companyName", "customer");
            var email = Read("customerEmail", "email");
            var product = Read("productName", "product");
            if (string.IsNullOrWhiteSpace(product)) product = LicenseSigner.DefaultProductName;
            if (string.IsNullOrWhiteSpace(email)) throw new InvalidOperationException("The renewal request has no customer email. Ask the customer for it or use the customer fields.");
            var file = LicenseSigner.Create(privatePath, hwid, customer, email, input.Months, input.GraceDays, input.Tier, product);
            var payload = LicenseSigner.ReadPayload(file);
            var record = new IssuedLicenseRecord(payload.LicenseId, payload.Customer.Name, payload.Customer.Email, payload.Hwid,
                payload.ProductName, payload.IssuedAt, payload.ValidityStart ?? payload.IssuedAt, payload.ExpiresAt,
                payload.GraceDays, payload.Features.LicenseTier, "renewal", $"renewal-{payload.Customer.Name.Replace(' ', '-').ToLowerInvariant()}.lic");
            store.Append(record);
            return Results.Ok(Response(file, record.FileName));
        });

        app.MapGet("/api/history", (string? q) => Results.Ok(store.Search(q)));
        app.MapGet("/api/history/export", () => Results.File(System.Text.Encoding.UTF8.GetBytes(store.ExportCsv()),
            "text/csv", $"license-issuance-{DateTime.UtcNow:yyyyMMdd}.csv"));
        app.MapGet("/api/keys/public", () => Results.Text(File.ReadAllText(publicPath), "text/plain"));

        var url = $"http://127.0.0.1:{port}";
        if (openBrowser) TryOpen(url);
        Console.WriteLine($"Vendor license GUI listening on {url}. Private key: {Path.GetFullPath(privatePath)} (content never displayed).");
        await app.RunAsync();
        return 0;
    }

    private static LicenseResponse Response(LicenseFile file, string fileName)
    {
        var payload = LicenseSigner.ReadPayload(file);
        return new LicenseResponse(fileName, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(LicenseSigner.Serialize(file))),
            payload.LicenseId, payload.IssuedAt, payload.ValidityStart ?? payload.IssuedAt, payload.ExpiresAt);
    }

    private static void EnsureProtected(string privatePath)
    {
        if (OperatingSystem.IsWindows()) return;
        var mode = File.GetUnixFileMode(privatePath);
        if ((mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite)) != 0)
            throw new InvalidOperationException($"Private key '{privatePath}' is accessible to group/other. Run: chmod 600 {privatePath}");
    }

    private static void TryOpen(string url)
    {
        try
        {
            if (OperatingSystem.IsMacOS()) Process.Start("open", url);
            else if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else Process.Start("xdg-open", url);
        }
        catch (Exception) { /* the URL is printed */ }
    }
}
