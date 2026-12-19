using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pathea;
using Pathea.ActorNs;
using Pathea.FrameworkNs;
using Pathea.ItemNs;
using Pathea.SandFishingNs;
using Pathea.TimeNs;

namespace SandrockWorkbench;

internal static class WorldFeatures
{
    private const string S = "World";
    private static readonly Type Own = typeof(WorldFeatures);
    private static readonly Locker Freeze = new Locker();

    private static float gatherMult = 1f, digMult = 1f, dropMult = 1f;

    public static IEnumerable<Feature> Clock()
    {
        var freeze = Features.Toggle(S, "Time", "freeze", "Freeze time", "The clock stops. Machines, crops and quest timers wait with it");
        freeze.OnToggle = on => { if (!on) Game.Time?.RemovePauseLock(Freeze); };
        freeze.Tick = () => Game.Time?.pauseLock.AddIfNotExist(Freeze);
        yield return freeze;

        yield return Features.Action(S, "Time", "hour", "Skip one hour", "Machines catch up. The game stops the clock at bedtime", "Skip hour", true, () =>
        {
            var t = Game.Time;
            var before = t.CurrentTime;
            t.JumpTime(GameTimeSpan.FromHours(1));
            var now = t.CurrentTime;
            return now > before ? $"It is now {now.Hour:00}:{now.Minute:00}." : "It is bedtime. The game does not let the clock go further.";
        });
    }

    public static IEnumerable<Feature> Gathering()
    {
        // Tools store their damage on the player when they are picked up, so this
        // scales it where a hit reads it and works without swapping tools.
        var gather = new Patch(Explicit(typeof(Actor), ".GetCatchDamage"), postfix: nameof(ScaleGather), owner: Own);
        var dig = new Patch(AccessTools.Method(typeof(Player), nameof(Player.GetDigRadius)), postfix: nameof(ScaleDig), owner: Own);

        var g = Features.Slider(S, "Gathering", "gather", "Gathering damage", "Trees, rocks and ore", 1f, 5f, 0.5f, "×");
        g.OnSlide = v => { gatherMult = v; gather.Set(v != 1f); };
        yield return g;

        var d = Features.Slider(S, "Gathering", "dig", "Dig radius", "Digging in ruins", 1f, 3f, 0.5f, "×");
        d.OnSlide = v => { digMult = v; dig.Set(v != 1f); };
        yield return d;
    }

    public static IEnumerable<Feature> Drops()
    {
        // Quest, mail and shop rewards are rolled elsewhere and stay as they are.
        var own = new Patch(Rolls(typeof(ItemDropBase), p => p.Length > 1 && p[1] == typeof(int)), prefix: nameof(ScaleDrops), owner: Own);
        var placed = new Patch(Rolls(typeof(ItemDropMgr), p => true), prefix: nameof(ScaleDrops), owner: Own);

        var f = Features.Slider(S, "Gathering", "drops", "Drop amounts", "Trees, rocks, ore, enemies and treasure. Not quest, mail or shop rewards", 1f, 5f, 1f, "×");
        f.OnSlide = v => { dropMult = v; own.Set(v != 1f); placed.Set(v != 1f); };
        yield return f;
    }

    public static IEnumerable<Feature> Fishing()
    {
        var lose = new Patch(AccessTools.Method(typeof(SandFishingGame), nameof(SandFishingGame.GetCurFailFactor)), postfix: nameof(NoLoss), owner: Own);
        var flee = new Patch(AccessTools.Method(typeof(Pathea.SandFishNs.Fish), nameof(Pathea.SandFishNs.Fish.TryEscapeByFishNet)), prefix: nameof(StayCalm), owner: Own);
        var scare = new Patch(AccessTools.Method(typeof(Pathea.SandFishNs.Fish), nameof(Pathea.SandFishNs.Fish.TryScareByFishNet)), prefix: nameof(StayCalm), owner: Own);
        var fish = Features.Toggle(S, "Gathering", "fish", "Fish do not flee the net", "Sandfishing. They stay where they are when you throw it");
        // The game has a second, older minigame with a catch bar. The first patch is for that one.
        fish.OnToggle = on => { lose.Set(on); flee.Set(on); scare.Set(on); };
        yield return fish;
    }

    private static System.Reflection.MethodInfo Explicit(Type type, string suffix) =>
        AccessTools.GetDeclaredMethods(type).Single(m => m.Name.EndsWith(suffix, StringComparison.Ordinal));

    // The overload that rolls a drop table: a table ID first, and a "percent".
    private static System.Reflection.MethodInfo Rolls(Type type, Func<Type[], bool> match) =>
        AccessTools.GetDeclaredMethods(type).Single(m =>
        {
            var p = m.GetParameters();
            return m.Name == "CreateDropItem" && p[0].ParameterType == typeof(int) && p.Any(x => x.Name == "percent") && match(p.Select(x => x.ParameterType).ToArray());
        });

    private static void ScaleGather(Actor __instance, ref float __result)
    {
        if (__instance != null && __instance == Game.Actor) __result *= gatherMult;
    }

    private static void ScaleDig(ref float __result) => __result *= digMult;

    private static void ScaleDrops(ref float percent) => percent *= dropMult;

    private static void NoLoss(ref float __result) => __result = 0f;

    private static bool StayCalm() => false;
}
