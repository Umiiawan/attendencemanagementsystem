using System.Reflection;

var assembly = Assembly.LoadFrom(args.Single());
var method = assembly.GetType("AttendanceSystem.Api.Events.OutboxBatchDrain", throwOnError: true)!
    .GetMethod("RunAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
Task Drain(Func<CancellationToken, Task<bool>> batch, CancellationToken ct = default)
    => (Task)method.Invoke(null, [batch, ct])!;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS: " + name);
}
int calls = 0;
await Drain(_ => Task.FromResult(++calls < 3));
Check(calls == 3, "partial batch stops immediate draining");
calls = 0;
await Drain(_ => Task.FromResult(++calls > 0));
Check(calls == 8, "full batch burst capped at eight");
calls = 0;
await Drain(_ => { calls++; return Task.FromResult(false); });
Check(calls == 1, "idle queue polls once");
using var cts = new CancellationTokenSource();
calls = 0;
try
{
    await Drain(ct => { calls++; cts.Cancel(); return Task.FromResult(true); }, cts.Token);
    throw new Exception("cancellation ignored");
}
catch (OperationCanceledException) { Check(calls == 1, "cancellation stops before next batch"); }
calls = 0;
try
{
    await Drain(_ => { calls++; throw new InvalidOperationException("synthetic dispatch failure"); });
    throw new Exception("failure swallowed");
}
catch (InvalidOperationException ex) when (ex.Message == "synthetic dispatch failure")
{
    Check(calls == 1, "batch failure escapes to existing retry loop");
}
foreach (var count in new[] { 1001, 2001 })
{
    int remaining = count, cycles = 0;
    while (remaining > 0)
    {
        cycles++;
        await Drain(_ =>
        {
            int batch = Math.Min(25, remaining);
            remaining -= batch;
            return Task.FromResult(batch == 25);
        });
    }
    Check(cycles == (count + 199) / 200, $"synthetic {count} queued events: {cycles} bounded cycles (not runtime latency)");
}
