using System.CommandLine;
using System.Net.Mail;
using System.Text.Json;
using AttendanceSystem.VendorTool;

var root = new RootCommand("Vendor tool for signing and verifying Attendance System licenses. Vendor-only: never ship this tool to a customer.");
var privateKey = new Option<string>("--private") { Description = "Private key PEM path", DefaultValueFactory = _ => "private.pem" };
var publicKey = new Option<string>("--public") { Description = "Public key PEM path", DefaultValueFactory = _ => "public.pem" };
var force = new Option<bool>("--force") { Description = "Allow overwriting an existing private key" };
var keys = new Command("gen-keys", "Generate an RSA-2048 signing keypair.") { Options = { privateKey, publicKey, force } };
keys.SetAction(parse => Run(() => LicenseSigner.GenerateKeys(parse.GetValue(privateKey)!, parse.GetValue(publicKey)!, parse.GetValue(force))));

var hwid = new Option<string>("--hwid") { Required = true, Description = "Customer hardware ID" };
var customer = new Option<string>("--customer") { Required = true, Description = "Customer name" };
var email = new Option<string>("--email") { Required = true, Description = "Customer email" };
var months = new Option<int>("--months") { DefaultValueFactory = _ => 6, Description = "License duration in months (default 6)" };
var graceDays = new Option<int>("--grace-days") { DefaultValueFactory = _ => 7, Description = "Grace period after expiration" };
var output = new Option<string>("--out") { Required = true, Description = "Output .lic file path" };
var tier = new Option<string>("--tier") { DefaultValueFactory = _ => "commercial", Description = "License tier" };
var product = new Option<string>("--product") { DefaultValueFactory = _ => "Attendance System", Description = "Product name embedded in the signed license" };
var validFrom = new Option<string?>("--valid-from") { Description = "Validity start date (yyyy-MM-dd, default today)" };
var create = new Command("create", "Create and sign a customer license.") { Options = { hwid, customer, email, months, graceDays, output, tier, product, validFrom, privateKey } };
create.SetAction(parse => Run(() =>
{
    var mail = new MailAddress(parse.GetValue(email)!);
    DateTime? start = null;
    if (!string.IsNullOrWhiteSpace(parse.GetValue(validFrom))) start = DateTime.Parse(parse.GetValue(validFrom)!, System.Globalization.CultureInfo.InvariantCulture);
    var license = LicenseSigner.Create(parse.GetValue(privateKey)!, parse.GetValue(hwid)!, parse.GetValue(customer)!, mail.Address,
        parse.GetValue(months), parse.GetValue(graceDays), parse.GetValue(tier)!, parse.GetValue(product)!, start);
    LicenseSigner.WriteLicense(parse.GetValue(output)!, license);
    var payload = LicenseSigner.ReadPayload(license);
    Console.WriteLine($"License created at {Path.GetFullPath(parse.GetValue(output)!)}; product {payload.ProductName}; starts {payload.ValidityStart:yyyy-MM-dd}; expires {payload.ExpiresAt:yyyy-MM-dd} UTC.");
}));

var requestPath = new Option<string>("--request") { Required = true, Description = "Renewal request JSON downloaded by the customer" };
var renewEmail = new Option<string?>("--email") { Description = "Customer email when the request file does not include one" };
var renew = new Command("renew", "Issue a renewal license from a customer renewal-request file.") { Options = { requestPath, privateKey, months, graceDays, output, tier, product, renewEmail } };
renew.SetAction(parse => Run(() =>
{
    var request = JsonSerializer.Deserialize<RenewalRequest>(File.ReadAllText(parse.GetValue(requestPath)!), LicenseSigner.JsonOptions)
        ?? throw new InvalidOperationException("Renewal request file is unreadable.");
    if (string.IsNullOrWhiteSpace(request.Hwid) || string.IsNullOrWhiteSpace(request.CustomerName))
        throw new InvalidOperationException("Renewal request is missing the hardware ID or customer name.");
    var address = request.CustomerEmail ?? request.Email ?? parse.GetValue(renewEmail);
    if (string.IsNullOrWhiteSpace(address) || !MailAddress.TryCreate(address, out var mail))
        throw new InvalidOperationException("A valid customer email is required (request file or --email).");
    var license = LicenseSigner.Create(parse.GetValue(privateKey)!, request.Hwid, request.CustomerName, mail.Address,
        parse.GetValue(months), parse.GetValue(graceDays), parse.GetValue(tier)!, request.ProductName ?? parse.GetValue(product)!);
    LicenseSigner.WriteLicense(parse.GetValue(output)!, license);
    var payload = LicenseSigner.ReadPayload(license);
    Console.WriteLine($"Renewal license created from request {request.Id} at {Path.GetFullPath(parse.GetValue(output)!)}; HWID {request.Hwid}; expires {payload.ExpiresAt:yyyy-MM-dd} UTC.");
}));

var guiPrivate = new Option<string>("--private") { Description = "Private key path", DefaultValueFactory = _ => VendorStore.DefaultPrivateKeyPath };
var guiPublic = new Option<string>("--public") { Description = "Public key path (default beside the private key)", DefaultValueFactory = _ => "" };
var guiData = new Option<string?>("--data") { Description = "Protected issuance-history directory (default ~/.attendance-vendor)" };
var guiPort = new Option<int>("--port") { DefaultValueFactory = _ => 5077, Description = "Loopback port for the GUI" };
var noOpen = new Option<bool>("--no-open") { Description = "Do not open a browser window" };
var gui = new Command("gui", "Start the vendor graphical license console on 127.0.0.1.") { Options = { guiPrivate, guiPublic, guiData, guiPort, noOpen } };
gui.SetAction(parse => RunAsync(() => VendorGui.RunAsync(parse.GetValue(guiPrivate)!, parse.GetValue(guiPublic)!, parse.GetValue(guiData), parse.GetValue(guiPort), !parse.GetValue(noOpen))));

var licensePath = new Option<string>("--license") { Required = true, Description = "License .lic path" };
var verify = new Command("verify", "Verify a license signature using a vendor public key.") { Options = { licensePath, publicKey } };
verify.SetAction(parse =>
{
    var valid = LicenseSigner.Verify(parse.GetValue(licensePath)!, parse.GetValue(publicKey)!, out _, out var message);
    Console.WriteLine(message);
    return valid ? 0 : 1;
});
root.Subcommands.Add(keys);
root.Subcommands.Add(create);
root.Subcommands.Add(renew);
root.Subcommands.Add(gui);
root.Subcommands.Add(verify);
return await root.Parse(args).InvokeAsync();

static int Run(Action action) { try { action(); return 0; } catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; } }
static Task<int> RunAsync(Func<Task<int>> action) => Task.FromResult(Run(() => action().GetAwaiter().GetResult()));

internal sealed record RenewalRequest(Guid Id, string Hwid, string CustomerName, string? Notes, DateTimeOffset RequestedAt,
    string? Status, string? Version, string? CustomerEmail = null, string? Email = null, string? ProductName = null);
