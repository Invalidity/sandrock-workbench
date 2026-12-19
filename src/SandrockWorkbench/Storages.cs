using System.Collections.Generic;
using System.Linq;
using Pathea;
using Pathea.FrameworkNs;
using Pathea.HomeNs;
using Pathea.ItemContainers;

namespace SandrockWorkbench;

internal sealed class StorageEntry
{
    public string Name, Where;
    public ItemContainer Items;
    public StorageUnit Unit;
}

internal static class Storages
{
    // Cabinets hold items too, but the game has no window to open for them
    // from a distance, so their Unit is null.
    public static List<StorageEntry> All()
    {
        var list = new List<StorageEntry>();
        StorageUnit.ForeachPlayerStorageUnit(u => list.Add(new StorageEntry { Name = u.CustomName, Where = u.GetScene().ToString(), Items = u.Storage, Unit = u }));
        CabinetUnit.ForeachPlayerStorageUnit(u => list.Add(new StorageEntry { Name = u.item.GetName(), Where = u.GetScene().ToString(), Items = u.Storage }));
        return list;
    }

    public static List<(StorageEntry Storage, int Count)> Holding(int itemId) =>
        All().Select(s => (s, s.Items.GetItemCount(itemId))).Where(x => x.Item2 > 0).OrderByDescending(x => x.Item2).ToList();

    // Bag and every storage, by item ID.
    public static Dictionary<int, int> Owned()
    {
        var owned = new Dictionary<int, int>();
        Singleton<PlayerStorageObjectMgr>.Instance.Foreach(i =>
        {
            if (i == null || !i.HasItem) return;
            owned.TryGetValue(i.PrototypeId, out int n);
            owned[i.PrototypeId] = n + i.Count;
        });
        return owned;
    }
}
