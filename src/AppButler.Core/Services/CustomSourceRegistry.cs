using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

/// <summary>Persistent per-application mappings to user-chosen official download pages.</summary>
public sealed class CustomSourceRegistry
{
    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<CustomWebSource> _items = new();

    public CustomSourceRegistry(string path)
    {
        _path = path;
        var stored = JsonFile.Read<List<CustomWebSource>>(_path);
        if (stored is not null)
        {
            _items.AddRange(stored.Where(s => s is not null && !string.IsNullOrWhiteSpace(s.AppId) && !string.IsNullOrWhiteSpace(s.PageUrl)));
        }
    }

    public event Action? Changed;

    public IReadOnlyList<CustomWebSource> GetAll()
    {
        lock (_gate)
        {
            return _items.ToList();
        }
    }

    public CustomWebSource? FindByAppId(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return null;
        }

        lock (_gate)
        {
            return _items.FirstOrDefault(s => s.AppId.Equals(appId, StringComparison.Ordinal));
        }
    }

    public CustomWebSource Upsert(CustomWebSource source)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(s => s.AppId.Equals(source.AppId, StringComparison.Ordinal));
            if (index >= 0)
            {
                _items[index] = source;
            }
            else
            {
                _items.Add(source);
            }

            SaveUnsafe();
        }

        Changed?.Invoke();
        return source;
    }

    public void Remove(string appId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _items.RemoveAll(s => s.AppId.Equals(appId, StringComparison.Ordinal)) > 0;
            if (removed)
            {
                SaveUnsafe();
            }
        }

        if (removed)
        {
            Changed?.Invoke();
        }
    }

    private void SaveUnsafe() => JsonFile.Write(_path, _items);
}
