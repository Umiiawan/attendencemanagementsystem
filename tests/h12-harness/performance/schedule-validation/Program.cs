using System.Text.Json;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

// Real MVC model validation path, no web host, sockets, credentials or database.
var services = new ServiceCollection();
services.AddLogging();
services.AddControllers();
using var provider = services.BuildServiceProvider();
using var scope = provider.CreateScope();
var validator = scope.ServiceProvider.GetRequiredService<IObjectModelValidator>();
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var before = args.SequenceEqual(new[] { "--expect-old-defect" });
foreach (var value in new[] { 0, 1, 5, 3600, 3601 })
{
    var request = JsonSerializer.Deserialize<SetDeviceScheduleRequest>($$"""{"enabled":true,"intervalSeconds":{{value}}}""", json)!;
    var context = new ActionContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider }, new RouteData(), new ActionDescriptor(), new ModelStateDictionary());
    try { validator.Validate(context, null, "", request); }
    catch (InvalidOperationException e) when (before && e.Message.Contains("validation metadata defined on property 'IntervalSeconds'"))
    { Console.WriteLine("Reproduced original MVC constructor-metadata exception"); return 0; }
    if (before) throw new Exception("Expected original MVC defect was not reproduced");
    if (!request.Enabled || request.IntervalSeconds != value || context.ModelState.IsValid != (value is >= 1 and <= 3600))
        throw new Exception($"Unexpected model validation for {value}");
    Console.WriteLine($"{value}: {(context.ModelState.IsValid ? "accepted" : "rejected")}");
}
return 0;
