namespace AttendanceSystem.Api.Events;

/// <summary>Drain full batches promptly without unbounded work in a polling cycle.</summary>
internal static class OutboxBatchDrain
{
    internal const int MaxBatchesPerCycle = 8;

    internal static async Task RunAsync(Func<CancellationToken, Task<bool>> dispatchBatch, CancellationToken cancellationToken)
    {
        for (var i = 0; i < MaxBatchesPerCycle; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await dispatchBatch(cancellationToken)) break;
        }
    }
}
