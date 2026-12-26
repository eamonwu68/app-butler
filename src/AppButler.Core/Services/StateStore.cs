using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public sealed class StateStore
{
    private readonly string _path;

    public StateStore(string path)
    {
        _path = path;
    }

    public PersistedState Load() => JsonFile.Read<PersistedState>(_path) ?? new PersistedState();

    public void Save(PersistedState state) => JsonFile.Write(_path, state);
}
