namespace NFADesk.ViewModels;

/// <summary>Keeps validation tied to the current draft through the debounce and engine call.</summary>
public sealed class FilingPreview<T> where T : class
{
    private int revision;

    public T? Value { get; private set; }
    public bool IsCurrent { get; private set; }
    public bool Loading { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;

    public async Task RefreshAsync(TimeSpan delay, Func<Task<T>> fetch)
    {
        var requestedRevision = ++revision;
        IsCurrent = false;
        Loading = true;
        Error = null;
        Changed?.Invoke();

        await Task.Delay(delay);
        if (requestedRevision != revision) return;
        try
        {
            var result = await fetch();
            if (requestedRevision != revision) return;
            Value = result;
            IsCurrent = true;
        }
        catch (Exception ex)
        {
            if (requestedRevision != revision) return;
            Error = ex.Message;
        }
        Loading = false;
        Changed?.Invoke();
    }

    public void Invalidate()
    {
        revision++;
        IsCurrent = false;
        Loading = false;
        Value = null;
        Error = null;
    }
}
