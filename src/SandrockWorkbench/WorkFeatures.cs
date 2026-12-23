using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pathea.ActorNs;
using Pathea.FrameworkNs;
using Pathea.GuildRanking;
using Pathea.ItemContainers;
using Pathea.ItemNs;
using Pathea.MachineNs;
using Pathea.MissionNs;
using Pathea.Plants;
using UnityEngine;

namespace SandrockWorkbench;

// Machine costs, crops, commissions and Game Center tokens.
internal static class WorkFeatures
{
    private const string S = "World";
    private static readonly Type Own = typeof(WorkFeatures);

    private static int extraOrders;
    private static float tokens = 1f;
    private static float growth = 1f;
    private static readonly float[] cost = { 1f, 1f, 1f };

    public static IEnumerable<Feature> Costs()
    {
        var drain = new Patch(AccessTools.Method(typeof(MachineSupport), nameof(MachineSupport.Update)), prefix: nameof(DrainLess), owner: Own);
        var reach = new Patch(AccessTools.Method(typeof(MachineSupport), nameof(MachineSupport.GetSupportMinutes)), prefix: nameof(AskLess), postfix: nameof(ReachFurther), owner: Own);
        Feature Cost(MachineSupportType type, string id, string label)
        {
            var f = Features.Slider("Machines", "Fuel and water", id, label, "Share of the normal use, on every machine", 0.1f, 1f, 0.1f, "×");
            f.OnSlide = v =>
            {
                cost[(int)type] = v;
                bool any = Array.Exists(cost, c => c != 1f);
                drain.Set(any);
                reach.Set(any);
            };
            return f;
        }
        yield return Cost(MachineSupportType.Fuel, "fuelcost", "Fuel use");
        yield return Cost(MachineSupportType.Water, "watercost", "Water use");
        yield return Cost(MachineSupportType.Manure, "manurecost", "Fertiliser use");
    }

    // A machine that collects water has a negative cost and keeps its pace.
    private static float Share(MachineSupport s) => s.PerMinuteCost > 0f ? cost[(int)s.SupportType] : 1f;

    private static void DrainLess(MachineSupport __instance, ref float minutes) => minutes *= Share(__instance);

    // How long the tank lasts: ask for less time, then stretch the answer.
    private static void AskLess(MachineSupport __instance, ref float minutes, out float __state)
    {
        __state = minutes;
        if (!WorkshopFeatures.NoFuel) minutes *= Share(__instance);
    }

    private static void ReachFurther(MachineSupport __instance, float __state, ref float __result)
    {
        if (!WorkshopFeatures.NoFuel) __result = Mathf.Min(__state, __result / Share(__instance));
    }

    public static IEnumerable<Feature> Crops()
    {
        var plant = new Patch(AccessTools.Method(typeof(Plant), nameof(Plant.GetGrowthRatePerMin)), postfix: nameof(GrowFaster), owner: Own);
        var fruit = new Patch(AccessTools.Method(typeof(Plant), nameof(Plant.GetFruitGrowthRatePerMin)), postfix: nameof(GrowFaster), owner: Own);
        var soil = new Patch(AccessTools.Method(typeof(Plant), nameof(Plant.UpdateGrowth)), prefix: nameof(RichSoil), postfix: nameof(KeepSoil), owner: Own);

        var fast = Features.Slider(S, "Crops", "growth", "Crop growth speed", "Crops and fruit. Each harvest then needs less water and fertiliser", 1f, 10f, 1f, "×");
        fast.OnSlide = v => { growth = v; plant.Set(v != 1f); fruit.Set(v != 1f); };
        yield return fast;

        var free = Features.Toggle(S, "Crops", "soil", "Crops need no water or fertiliser", "They grow as if the soil were full. The soil itself stays as it is");
        free.OnToggle = soil.Set;
        yield return free;
    }

    private static void GrowFaster(ref float __result) => __result *= growth;

    private static void RichSoil(ref float waterValue, ref float nutrientValue, out Vector2 __state)
    {
        __state = new Vector2(waterValue, nutrientValue);
        waterValue = nutrientValue = 1e6f;
    }

    private static void KeepSoil(ref float waterValue, ref float nutrientValue, Vector2 __state)
    {
        waterValue = __state.x;
        nutrientValue = __state.y;
    }

    public static IEnumerable<Feature> Commissions()
    {
        var limits = new[] { nameof(PlayerWorkshopRep.CanReceiveToday), nameof(PlayerWorkshopRep.CanReceiveRunning) }
            .Select(m => new Patch(AccessTools.Method(typeof(PlayerWorkshopRep), m), prefix: nameof(CountFewer), owner: Own))
            .Concat(new[] { nameof(PlayerWorkshopRep.GetMaxReceiveOrderToday), nameof(PlayerWorkshopRep.GetMaxCanReceiveOrderToday) }
            .Select(m => new Patch(AccessTools.Method(typeof(PlayerWorkshopRep), m), postfix: nameof(ShowMore), owner: Own))).ToList();
        var more = Features.Slider(S, "Commissions", "orders", "More commissions at once", "Raises the daily limit and how many you can carry", 0f, 10f, 1f, " more", 0f);
        more.OnSlide = v => { extraOrders = (int)v; foreach (var p in limits) p.Set(extraOrders != 0); };
        yield return more;
        yield return Features.Action(S, "Commissions", "board", "New commissions on the board", "Replaces the ones you have not accepted. No penalty", "Refresh", true, RefreshBoard);
    }

    private static void CountFewer(ref int __0) => __0 -= extraOrders;

    private static void ShowMore(ref int __result) => __result += extraOrders;

    // What the game does each morning, after taking the open ones down. Festival
    // and story orders stay, and the daily count is not reset.
    private static string RefreshBoard()
    {
        var orders = Module<OrderMissionManager>.Self;
        var missions = Module<MissionManager>.Self;
        // Away from Sandrock there are no places to pin a new order to.
        if (Module<SceneItemManager>.Self.GetMissionBoard(1)?.Board == null) return "The board is not loaded here. Go outside in Sandrock first.";
        if (orders.onlyDeliverType.Count > 0) return "The story decides what is on the board right now, so it was left alone.";

        var open = OpenOrders();
        foreach (var m in open)
        {
            var order = missions.GetOrderMission(m.MissionId);
            missions.CloseMission(m);
            // Otherwise the game treats the client as busy for days.
            orders.RecentDeliverOrder.Remove(order);
        }

        orders.RefreshRandom();
        orders.rand = new System.Random(orders.randSeed);
        int level = Module<GuildRankingManager>.Self.GetPlayerWorkshopRepLevel();
        var types = orders.IsOpenSecondOrderMission ? new[] { OrderMissionType.Item, OrderMissionType.BreedPlantCooking } : new[] { OrderMissionType.Item };
        foreach (var type in types)
            missions.DeliverOrderMission(1, orders.GetRandomOrderMission(1, orders.rand, level, type), orders.rand);
        orders.GenReceiveDialog();
        return "Took down " + open.Count + " commissions and put up " + OpenOrders().Count + ".";
    }

    // On the board, not accepted, and of the kinds the board makes every day.
    internal static List<Mission> OpenOrders() =>
        Module<MissionManager>.Self.GetMissionActived()
            .Where(m => m.IsOrderMission && Module<MissionManager>.Self.GetOrderMission(m.MissionId)?.IsNormalOrder == true
                && Module<SceneItemManager>.Self.GetMissionBoard(1)?.HasOrderMission(m.MissionId) == true).ToList();

    public static IEnumerable<Feature> Tokens()
    {
        var gain = new Patch(AccessTools.Method(typeof(Bag), nameof(Bag.ChangeCurrency)), prefix: nameof(MoreTokens), owner: Own);
        var f = Features.Slider("World", "Minigames", "tokens", "Game Center tokens", "Every time you receive tokens, whichever game pays them", 1f, 10f, 1f, "×");
        f.OnSlide = v => { tokens = v; gain.Set(v != 1f); };
        yield return f;
    }

    // Prices are paid through the same call with a negative number.
    private static void MoreTokens(int id, ref int changeNumber)
    {
        if (id == ItemInstanceConstant.MiniGameMoneyId && changeNumber > 0) changeNumber = Mathf.RoundToInt(changeNumber * tokens);
    }
}
