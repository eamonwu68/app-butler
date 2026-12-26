using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public sealed class HistoryStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<HistoryRecord> _items = new();

    public HistoryStore(string path)
    {
        _path = path;
        Load();
    }

    public event Action? Changed;

    public IReadOnlyList<HistoryRecord> GetAll()
    {
        lock (_gate)
        {
            return _items.OrderByDescending(r => r.StartedAt).ToList();
        }
    }

    public void Add(HistoryRecord record)
    {
        lock (_gate)
        {
            _items.Add(record);
            _items.Sort((a, b) => b.StartedAt.CompareTo(a.StartedAt));
            if (_items.Count > 1000)
            {
                _items.RemoveRange(1000, _items.Count - 1000);
            }

            SaveUnsafe();
        }

        Changed?.Invoke();
    }

    public void Update(HistoryRecord record)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(r => r.Id == record.Id);
            if (index >= 0)
            {
                _items[index] = record;
            }
            else
            {
                _items.Add(record);
            }

            _items.Sort((a, b) => b.StartedAt.CompareTo(a.StartedAt));
            SaveUnsafe();
        }

        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
            SaveUnsafe();
        }

        Changed?.Invoke();
    }

    private void Load()
    {
        var stored = JsonFile.Read<List<HistoryRecord>>(_path);
        if (stored is null)
        {
            return;
        }

        _items.AddRange(stored.Where(r => r is not null && !string.IsNullOrWhiteSpace(r.AppName)));
        _items.Sort((a, b) => b.StartedAt.CompareTo(a.StartedAt));
    }

    private void SaveUnsafe() => JsonFile.Write(_path, _items);
}
