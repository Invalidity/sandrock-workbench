using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pathea;
using Pathea.BluePrintNs;
using Pathea.CookingNs;
using Pathea.CreationNs;
using Pathea.FrameworkNs;
using Pathea.MachineNs;
using Pathea.SyntheticNs;
using Pathea.TimeNs;
using UnityEngine;

namespace SandrockWorkbench;

internal static class WorkshopFeatures
{
    private const string S = "Machines";

    private static bool instantCraft, instantCook;
    internal static bool NoFuel;
    private static float speed = 1f;

    private static readonly Type Own = typeof(WorkshopFeatures);

    public static IEnumerable<Feature> Production()
    {
        var work = new Patch(AccessTools.Method(typeof(MachineProductQueue), nameof(MachineProductQueue.Work)), nameof(SpeedUp), nameof(KeepSupportCost), Own);
        var drain = new Patch(AccessTools.Method(typeof(MachineSupport), nameof(MachineSupport.Update)), prefix: nameof(SkipDrain), owner: Own);
        var supply = new Patch(AccessTools.Method(typeof(MachineSupport), nameof(MachineSupport.GetSupportMinutes)), postfix: nameof(AlwaysSupplied), owner: Own);
        void ApplyWork() => work.Set(instantCraft || instantCook || speed != 1f);

        var craft = Features.Toggle("Machines", "Production", "icraft", "Instant crafting", "Running machines finish their whole queue. Crops are not affected");
        craft.OnToggle = on => { instantCraft = on; ApplyWork(); };
        yield return craft;

        var cook = Features.Toggle("Machines", "Production", "icook", "Instant cooking", "Queued dishes finish at once");
        cook.OnToggle = on => { instantCook = on; ApplyWork(); };
        yield return cook;

        var fast = Features.Slider("Machines", "Production", "pspeed", "Production speed", "Every machine and stove. Fuel use per hour stays the same", 1f, 10f, 1f, "×");
        fast.OnSlide = v => { speed = v; ApplyWork(); };
        yield return fast;

        var fuel = Features.Toggle("Machines", "Fuel and water", "fuel", "Machines need no fuel or water", "Nothing drains, and empty machines run");
        var prompt = new Patch(AccessTools.Method(typeof(ChoiceTipModule), nameof(ChoiceTipModule.StartChoiceTip), new[] { typeof(string), typeof(Action), typeof(Action), typeof(int), typeof(int) }), prefix: nameof(SkipFuelPrompt), owner: Own);
        fuel.OnToggle = on => { NoFuel = on; drain.Set(on); supply.Set(on); prompt.Set(on); };
        yield return fuel;
    }

    public static IEnumerable<Feature> Materials()
    {
        var materials = new Patch(AccessTools.PropertyGetter(typeof(SyntheticConfig), nameof(SyntheticConfig.Materials)), postfix: nameof(OneOfEach), owner: Own);

        var one = Features.Toggle("Machines", "Materials", "minmat", "One of each ingredient", "Machines and hand crafting, not the factory. Recycling returns less while on");
        one.OnToggle = materials.Set;
        yield return one;

        var free = Features.Toggle("Machines", "Materials", "asm", "Free assembly", "The assembly station places parts without taking them from you");
        free.OnToggle = on => CreationBuilder.isFreeAssembly = on;
        yield return free;
    }

    public static IEnumerable<Feature> Unlocks()
    {
        yield return Features.Action(S, "Unlocks", "blueprints", "Unlock all blueprints", "Cannot be undone once saved", "Unlock", true, UnlockBlueprints, confirm: true);
        yield return Features.Action(S, "Unlocks", "recipes", "Unlock all cooking recipes", "Cannot be undone once saved", "Unlock", true, UnlockRecipes, confirm: true);
    }

    // The queue passes its owner's Output method as the callback, which is the
    // only way to tell from here what kind of machine is working.
    private static void SpeedUp(MachineProductQueue __instance, ref float minutes, Action<MachineProductQueue, ProductInfo, int, int> outputCallback, out float __state)
    {
        __state = minutes;
        if (minutes <= 0f || !(outputCallback?.Target is MachineProduction p) || p.ProductionType == MachineProductionType.Planting) return;
        bool instant = p.ProductionType == MachineProductionType.Cooking ? instantCook : instantCraft;
        minutes = instant ? Mathf.Max(minutes, __instance.GetTotalRemainingMinutes() + 1f) : minutes * speed;
    }

    // The return value is the time charged to fuel and water.
    private static void KeepSupportCost(float __state, ref float __result) => __result = Mathf.Min(__result, __state);

    // A negative cost is a machine that collects water, which should keep going.
    private static bool SkipDrain(MachineSupport __instance) => __instance.PerMinuteCost <= 0f;

    private static void AlwaysSupplied(float minutes, ref float __result) => __result = minutes;

    // "Out of fuel! Add more?" when leaving a machine (1846 is the restoration
    // machine's). Cancel is the answer that closes the machine's window.
    private static bool SkipFuelPrompt(string info, Action cancel)
    {
        if (info != TextMgr.GetStr(1609) && info != TextMgr.GetStr(1846)) return true;
        cancel();
        return false;
    }

    // The getter refills this array from the recipe on every call, so changing
    // it here does not outlive the switch.
    private static void OneOfEach(Vector3Int[] __result)
    {
        for (int i = 0; i < __result.Length; i++)
            if (__result[i].y > 1) __result[i].y = 1;
    }

    // BluePrintModule.UnlockAll marks every item in the game as a blueprint, so
    // this goes through the blueprint table instead.
    private static string UnlockBlueprints()
    {
        var module = Module<BluePrintModule>.Self;
        var now = Module<TimeModule>.Self.CurrentTime;
        int before = module.GetUnlockCount();
        foreach (var c in module.Configs) module.Unlock(c.id, now, showTips: false);
        return "Unlocked " + (module.GetUnlockCount() - before) + " blueprints.";
    }

    // Same result as the game's UnlockAllCookingFormulas without one on-screen
    // tip per recipe.
    private static string UnlockRecipes()
    {
        var module = Module<CookingModule>.Self;
        var unlocked = (Action<int>)AccessTools.Field(typeof(CookingModule), "OnCookingFormulaUnlock").GetValue(module);
        var add = module.FormulaConfigs.Where(f => f.isActive && !module.IsCookingFormulaUnlock(f.id) && module.GetCookingConfigByFormula(f.id) != null).Select(f => f.id).ToList();
        foreach (int id in add)
        {
            module.unlockedCookingFormulaIds.Add(id);
            unlocked?.Invoke(id);
        }
        return "Unlocked " + add.Count + " recipes.";
    }
}
