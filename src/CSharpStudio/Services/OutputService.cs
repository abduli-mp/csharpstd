using System.Text;
using Avalonia.Threading;

namespace CSharpStudio.Services;

/// <summary>
/// Thread-safe, coalescing output sink. Producers (process readers) call <see cref="Write"/> from any
/// thread; the UI receives batched text on the UI thread so heavy output cannot flood the dispatcher.
/// </summary>
public sealed class OutputService
{
    readonly object _gate = new();
    readonly StringBuilder _pending = new();
    bool _scheduled;

    public event Action<string>? TextAppended;
    public event Action? Cleared;

    public void Write(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        lock (_gate)
        {
            _pending.Append(text);
            if (_scheduled) return;
            _scheduled = true;
        }
        Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
    }

    void Flush()
    {
        string text;
        lock (_gate)
        {
            text = _pending.ToString();
            _pending.Clear();
            _scheduled = false;
        }
        if (text.Length > 0) TextAppended?.Invoke(text);
    }

    public void Clear()
    {
        lock (_gate) _pending.Clear();
        Cleared?.Invoke();
    }
}
