using System;
using System.Collections.Generic;
using System.Linq;
using Pathea;
using Pathea.FrameworkNs;
using Pathea.HomeNs;
using Pathea.HomeViewerNs;
using Pathea.ItemContainers;

namespace SandrockWorkbench;

internal sealed class StorageEntry
{
    public string Name, Where;
    public ItemContainer Items;
    public Unit Unit;
}

internal static class Storages
{
    public static List<StorageEntry> All()
    {
        var list = new List<StorageEntry>();
        StorageUnit.ForeachPlayerStorageUnit(u => list.Add(new StorageEntry { Name = u.CustomName, Where = Game.AreaName(u.GetScene()), Items = u.Storage, Unit = u }));
        // Fish tanks are not "player storage" to the game, which keeps machines
        // from using the fish in them.
        foreach (var u in Unit<CabinetUnit>.unitList.Where(u => u != null && (u.IsPlayerStorage || u is FishFarmingUnit)))
            list.Add(new StorageEntry { Name = u.item.GetName(), Where = Game.AreaName(u.GetScene()), Items = u.Storage, Unit = u });
        return list;
    }

    // The game's windows are only known to work with the sizes it sells, so this
    // stays well below what the save format could hold.
    public const int MostSlots = 200;

    // One row for the backpack and each storage box. Cabinets are left out: their
    // windows and models have a fixed place for every slot.
    public static IEnumerable<Feature> SlotActions()
    {
        yield return SlotAction("Backpack", "With you", Game.Bag.storage, ". Raises the game's price for its own next slot");
        foreach (var s in All().Where(s => s.Unit is StorageUnit))
            yield return SlotAction(s.Name, s.Where, s.Items, "");
    }

    private static Feature SlotAction(string name, string where, ItemContainer items, string note)
    {
        string Used() => where + " · " + (items.SlotCount - items.FreeCount) + " of " + items.SlotCount + " slots used" + note;
        var f = new Feature { Id = "slots", Kind = FeatureKind.Action, Label = "Add slots: " + name, Hint = Used(), Verb = "Add slots", Stops = new[] { 1, 5, 10, 20, 50, 100 }, Default = 10, WritesSave = true, Confirm = true };
        f.Run = () =>
        {
            int n = Math.Min(f.Amount, MostSlots - items.SlotCount);
            if (n <= 0) return name + " already has " + items.SlotCount + " slots. " + MostSlots + " is the most Workbench adds.";
            items.AddSlotCounts(n);
            f.Hint = Used();
            return name + " now has " + items.SlotCount + " slots.";
        };
        return f;
    }

    // Null when the box can be opened from here, otherwise what to tell the player.
    public static string CannotOpen(StorageEntry s)
    {
        if (s.Unit is EquipmentUnit stand)
            return Viewer(stand) == null ? s.Name + " only opens while you are in its area." : null;
        // The rules for what fits which slot come with the cabinet's model. Without
        // them the window would take anything. Fish tanks have no such rules.
        if (s.Unit is CabinetUnit cabinet && !(cabinet is FishFarmingUnit) && cabinet.limitTagsFoSlot == null)
            return "Go near " + s.Name + " once after loading a save, then it opens from anywhere.";
        return null;
    }

    public static void Open(StorageEntry s)
    {
        if (s.Unit is EquipmentUnit stand)
        {
            var viewer = Viewer(stand);
            stand.OpenEquipCabinet(viewer, viewer.equipmentBar);
        }
        else if (s.Unit is CabinetUnit cabinet) cabinet.OpenCabinet();
        else ((StorageUnit)s.Unit).OpenStorage();
    }

    private static EquipmentUnitViewer Viewer(EquipmentUnit stand) =>
        UnityEngine.Object.FindObjectsOfType<EquipmentUnitViewer>().FirstOrDefault(v => v.cabinetUnit == stand);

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
