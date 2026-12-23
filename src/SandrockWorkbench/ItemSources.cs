using System.Collections.Generic;
using System.Linq;
using Pathea.BluePrintNs;
using Pathea.CookingNs;
using Pathea.CreationNs;
using Pathea.FrameworkNs;
using Pathea.ItemNs;
using Pathea.MachineNs;
using Pathea.StoreNs;
using Pathea.SyntheticNs;
using UnityEngine;

namespace SandrockWorkbench;

// How an item is made, bought or found, from the game's own tables. What the
// game still hides from this character stays hidden here.
internal static class ItemSources
{
    public const string NoRecipe = "You do not have the recipe yet";

    public static List<string> For(int itemId) =>
        Made(itemId).Concat(Sold(itemId)).Concat(Described(itemId)).Distinct().ToList();

    public static IEnumerable<string> Made(int itemId)
    {
        foreach (var recipe in Module<SyntheticModule>.Self.Configs.Where(r => r.itemId == itemId))
        {
            var machine = Module<MachineModule>.Self.GetMachineConfigByTagAndLevel(recipe.fromMachineType, recipe.fromMachineLevel);
            yield return "Made at: " + (machine != null ? Game.ItemName(machine.id) : recipe.fromMachineType + " level " + recipe.fromMachineLevel)
                + (recipe.itemCount > 1 ? ", " + recipe.itemCount + " at a time" : "") + ". "
                + (Learned(itemId) ? Needs(recipe.Materials) : NoRecipe);
        }

        var assembly = Module<CreationModule>.Self.GetCreationConfigByItemId(itemId);
        if (assembly != null && (Learned(itemId) || !assembly.hideInLocking))
            yield return "Built at the assembly station. " + (Learned(itemId)
                ? Needs(assembly.partIds.Select(p => Module<CreationModule>.Self.GetCreationPartConfig(p)).Where(p => p != null).Select(p => p.material))
                : NoRecipe);

        var cooking = Module<CookingModule>.Self;
        var dishes = cooking.Configs.Where(c => c.isActive && c.outItemId == itemId).ToList();
        var known = dishes.Where(c => cooking.IsCookingFormulaUnlock(c.formulaId)).Select(c => cooking.GetFormulaConfig(c.formulaId)).Where(f => f != null).ToList();
        foreach (var f in known)
            yield return "Cooked from: " + string.Join(", ", f.materials.Where(m => m > 0).Select(Game.ItemName));
        if (dishes.Count > 0 && known.Count == 0) yield return "Cooked. " + NoRecipe;
    }

    public static IEnumerable<string> Sold(int itemId)
    {
        bool Is(int product) => SellProductBaseData.Get(product)?.itemId == itemId && SellProductBaseData.CanSell(product);
        foreach (var store in Module<StoreModule>.Self.GetAllStore().Where(s => !s.Islocked))
        {
            var goods = store.data.goodsSetting.Where(g => g.count > 0 && g.chance > 0f).Select(g => g.id)
                .Concat(store.data.groupGoods.SelectMany(g => GroupProductBaseData.Get(g).goods).Select(g => g.id));
            if (goods.Any(Is)) yield return "Sold at: " + store.Name + (InStock(store).Contains(itemId) ? ", in stock now" : ", not in stock now");
        }
    }

    public static HashSet<int> InStock(Store store) => new HashSet<int>(
        store.singleProducts.Concat(store.groupProducts.SelectMany(g => g.onSaleProduct)).Where(p => !p.IsSoldOut).Select(p => p.data.itemId));

    // The line the game shows on its own item cards. Loot is only known this way:
    // the drop tables have no names for what drops them.
    public static IEnumerable<string> Described(int itemId)
    {
        var sources = Module<ItemSourceManager>.Self;
        foreach (int id in Module<ItemPrototypeModule>.Self.Get(itemId)?.itemFromTypes ?? new int[0])
        {
            if (sources.GetData(id) == null) continue;
            string text = sources.GetSourceInfo(id, ignoreColor: true);
            if (!string.IsNullOrEmpty(text)) yield return text;
        }
    }

    // Recipes without a blueprint are known from the start.
    private static bool Learned(int itemId)
    {
        var blueprints = Module<BluePrintModule>.Self;
        return !blueprints.Configs.Exists(itemId) || blueprints.IsUnlocked(itemId);
    }

    private static string Needs(IEnumerable<Vector3Int> materials) =>
        "Needs " + string.Join(", ", materials.Select(m => m.y + " " + Game.ItemName(m.x)));
}
