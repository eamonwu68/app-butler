namespace AppButler.Core.Utilities;

/// <summary>An IProgress implementation that invokes its callback synchronously, preserving event order.</summary>
public sealed class ActionProgress<T> : IProgress<T>
{
    private readonly Action<T> _handler;

    public ActionProgress(Action<T> handler)
    {
        _handler = handler;
    }

    public void Report(T value) => _handler(value);
}
