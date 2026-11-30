namespace HouseChat.Ui.Services;

/// <summary>
/// One at a time: the services of an interactive session share one database context, which can't run two calls at once.
/// A live update can arrive while a click is still being handled, so every island makes its service calls through this
/// gate (registered once per session, i.e. scoped).
/// </summary>
public sealed class ServiceGate : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<T> RunAsync<T>(Func<Task<T>> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        await _lock.WaitAsync();
        try
        {
            return await call();
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();
}
