using DOL.Database;
using DOL.GS.Services;

namespace DOL.GS.Blackthorn.API;

internal sealed class InMemoryFeatureFlagPersistence : IFeatureFlagPersistence
{
    private readonly InMemoryObjectDatabase _database;
    private readonly object _sync = new();

    internal InMemoryFeatureFlagPersistence(InMemoryObjectDatabase database) => _database = database;

    internal bool FailWrite { get; set; }

    public bool TrySave(DbFeatureFlag flag, int expectedRevision, DataObject grant = null, bool remove = false)
    {
        lock (_sync)
        {
            DbFeatureFlag current = _database.FindObjectByKey<DbFeatureFlag>(flag.Key);
            if (current == null || current.Revision != expectedRevision)
                return false;
            if (FailWrite)
                throw new InvalidOperationException("Injected feature flag persistence failure.");
            if (grant != null)
            {
                if (remove) _database.DeleteObject(grant);
                else _database.AddObject(grant);
            }
            return _database.SaveObject(flag);
        }
    }
}
