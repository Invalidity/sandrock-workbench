using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pathea;
using Pathea.ActorNs;
using Pathea.DestroyableNs;
using Pathea.EquipmentNs;
using Pathea.FrameworkNs;
using Pathea.Gun;
using Pathea.HatredNs;
using Pathea.ProficiencyNs;
using Pathea.SkillNs;
using Pathea.SkillNs.SR;
using UnityEngine;
using Pathea.TreasureRevealerNs;

namespace SandrockWorkbench;

internal static class PlayerFeatures
{
    private const string S = "Player";

    private static float speedMult = 1f, mountMult = 1f;
    private static float xpMult = 1f;
    private static float jumpMult = 1f;
    private static float dealtMult = 1f;
    private static float takenMult = 1f;
    private static float knowledgeMult = 1f;
    private static float regenTimer;
    internal static readonly Locker FallLock = new Locker();
    private static readonly ProficiencyType[] Branches = { ProficiencyType.Gather, ProficiencyType.Workshop, ProficiencyType.Fight, ProficiencyType.Social };

    private static readonly Type Own = typeof(PlayerFeatures);

    public static IEnumerable<Feature> Survival()
    {
        var noDeath = new Patch(AccessTools.Method(typeof(Actor), nameof(Actor.SetDead)), prefix: nameof(SkipPlayerDeath), owner: Own);

        var god = Features.Toggle(S, "Survival", "god", "God mode", "Health refills every frame and a killing blow is ignored");
        god.OnToggle = noDeath.Set;
        god.Tick = () => Game.Actor?.SetAttrMax(ActorRunTimeAttrType.Hp);
        yield return god;

        var regen = Features.Toggle(S, "Survival", "regen", "Regenerate health", "1% of your maximum every second");
        regen.Tick = Regenerate;
        yield return regen;

        var stam = Features.Toggle(S, "Survival", "stamina", "Infinite stamina", "Stamina stays full");
        stam.Tick = () => Game.Actor?.SetAttrMax(ActorRunTimeAttrType.Sp);
        yield return stam;

        var endu = Features.Toggle(S, "Survival", "endurance", "Infinite endurance", "Endurance stays full");
        endu.Tick = () => Game.Actor?.SetAttrMax(ActorRunTimeAttrType.Cp);
        yield return endu;

        yield return Features.Action(S, "Survival", "refill", "Refill health, stamina and endurance", "Once, now", "Refill", false, () =>
        {
            var a = Game.Actor;
            a.SetAttrMax(ActorRunTimeAttrType.Hp);
            a.SetAttrMax(ActorRunTimeAttrType.Sp);
            a.SetAttrMax(ActorRunTimeAttrType.Cp);
            return "Health, stamina and endurance refilled";
        });

        var fall = Features.Toggle(S, "Survival", "fall", "No fall damage", "Useful with a higher jump");
        fall.OnToggle = on => { if (!on) Game.Actor?.RemoveFallInjuryLocker(FallLock); };
        fall.Tick = () => Game.Actor?.AddFallInjuryLocker(FallLock);
        yield return fall;
    }

    public static IEnumerable<Feature> Combat()
    {
        var damage = new Patch(Explicit(typeof(Actor), ".ApplyHpChange"), prefix: nameof(ScaleDamage), owner: Own);
        var parts = new Patch(Explicit(typeof(DestroyablePart), ".ApplyHpChange"), prefix: nameof(ScalePartDamage), owner: Own);

        void ApplyDamage() { damage.Set(dealtMult != 1f || takenMult != 1f); parts.Set(dealtMult != 1f); }
        var dealt = Features.Slider(S, "Combat", "dealt", "Damage you deal", "Melee and ranged", 1f, 10f, 0.5f, "×");
        dealt.OnSlide = v => { dealtMult = v; ApplyDamage(); };
        yield return dealt;

        var taken = Features.Slider(S, "Combat", "taken", "Damage you take", "0 means hits do nothing. Falls are separate", 0f, 1f, 0.1f, "×");
        taken.OnSlide = v => { takenMult = v; ApplyDamage(); };
        yield return taken;

        var fire = new Patch(AccessTools.Method(typeof(GunModule), nameof(GunModule.Fire)), prefix: nameof(KeepAmmo), owner: Own);
        var ammo = Features.Toggle(S, "Combat", "ammo", "Guns use no ammo", "The magazine stays as it is. Thrown items are still used up");
        ammo.OnToggle = fire.Set;
        yield return ammo;

        var hates = new[] { nameof(HatredModule.AddHatred), nameof(HatredModule.AddHatredDamage) }
            .Select(n => new Patch(AccessTools.Method(typeof(HatredModule), n, new[] { typeof(int), typeof(int), typeof(float) }), prefix: nameof(IgnorePlayer), owner: Own)).ToList();
        var ignored = Features.Toggle(S, "Combat", "ignored", "Enemies ignore you", "Even when you hit them. Turn it off for boss fights, sparring and tournaments");
        ignored.OnToggle = on =>
        {
            foreach (var p in hates) p.Set(on);
            if (on && Game.Actor != null) Module<HatredModule>.Self.ClearHatred(Game.Actor.InstanceId);
        };
        yield return ignored;

        var level = new Patch(AccessTools.Method(typeof(EquipmentRequireModule), nameof(EquipmentRequireModule.GetRequireLevel)), postfix: nameof(NoLevel), owner: Own);
        var gear = Features.Toggle(S, "Combat", "gearlevel", "Use equipment of any level", "Weapons, clothes and accessories. What you wear stays on when you turn this off");
        gear.OnToggle = level.Set;
        yield return gear;
    }

    private static bool KeepAmmo(ref bool __result)
    {
        __result = true;
        return false;
    }

    private static bool IgnorePlayer(int __1) => Game.Actor == null || __1 != Game.Actor.InstanceId;

    private static void NoLevel(ref int __result) => __result = 0;

    public static IEnumerable<Feature> Movement()
    {
        // The game reads these for the running animation, and the second set for
        // the movement itself.
        var speeds = new[] { nameof(Actor.GetWalkSpeed), nameof(Actor.GetRunSpeed), nameof(Actor.GetFastRunSpeed) }
            .Select(n => new Patch(AccessTools.Method(typeof(Actor), n), postfix: nameof(ScaleSpeed), owner: Own))
            .Concat(new[] { ".get_WalkSpeed", ".get_RunSpeed", ".get_RunFastSpeed" }
                .Select(n => new Patch(Explicit(typeof(ActionCmpt), n), postfix: nameof(ScaleMove), owner: Own))).ToList();
        var jump = new Patch(Explicit(typeof(ActionCmpt), ".get_JumpHeight"), postfix: nameof(ScaleJump), owner: Own);

        var speed = Features.Slider("Movement", "Speed and jumping", "speed", "Move speed", "Walking, running and sprinting on foot", 1f, 3f, 0.1f, "×");
        speed.OnSlide = v =>
        {
            speedMult = v;
            foreach (var p in speeds) p.Set(speedMult != 1f || mountMult != 1f);
        };
        yield return speed;

        // Animals are moved by their running animation, vehicles by a speed.
        var stride = new Patch(AccessTools.Method(typeof(ViewCmpt), "OnAnimatorMove"), prefix: nameof(ScaleStride), owner: Own);
        var mount = Features.Slider("Movement", "Speed and jumping", "mountspeed", "Mount speed", "The animal or vehicle you are riding", 1f, 3f, 0.1f, "×");
        mount.OnSlide = v =>
        {
            mountMult = v;
            stride.Set(v != 1f);
            foreach (var p in speeds) p.Set(speedMult != 1f || mountMult != 1f);
        };
        yield return mount;

        var leap = Features.Slider("Movement", "Speed and jumping", "jump", "Jump height", "On foot", 1f, 4f, 0.5f, "×");
        leap.OnSlide = v => { jumpMult = v; jump.Set(v != 1f); };
        yield return leap;
    }

    public static IEnumerable<Feature> Jetpack()
    {
        var f = Features.Toggle("Movement", "Speed and jumping", "jetpack", "Jetpack anywhere", "Hold the jump key to fly. It replaces the normal jump, except while riding");
        f.OnToggle = on => { if (!on && Game.Actor != null && !InRuins) Game.Player.SetJetPackActive(false); };
        f.Tick = () =>
        {
            // Ruins hand out the jetpack and take it back on their own.
            if (InRuins || Game.Player.isEquipedJetPack == !Game.Actor.isRiding) return;
            Game.Player.SetJetPackActive(!Game.Actor.isRiding);
            if (Game.Player.isEquipedJetPack) Module<TreasureRevealerManager>.Self.ApplyToJetPack();
        };
        yield return f;
    }

    private static bool InRuins => Module<TreasureRevealerManager>.Self.isPlayerAttachEquipment;

    public static IEnumerable<Feature> Progress()
    {
        var exp = new Patch(AccessTools.Method(typeof(Actor), nameof(Actor.AddExp)), prefix: nameof(ScaleExp), owner: Own);
        var knowledge = new Patch(AccessTools.Method(typeof(ProficiencyModule), nameof(ProficiencyModule.ChangeProficiencyExp)), prefix: nameof(ScaleKnowledge), owner: Own);

        var xp = Features.Slider(S, "Progress", "xp", "Experience multiplier", "Level-ups and their rewards happen as in play", 1f, 5f, 0.5f, "×");
        xp.OnSlide = v => { xpMult = v; exp.Set(v != 1f); };
        yield return xp;

        var know = Features.Slider(S, "Progress", "kxp", "Knowledge multiplier", "Gathering, workshop, combat and social knowledge", 1f, 5f, 0.5f, "×");
        know.OnSlide = v => { knowledgeMult = v; knowledge.Set(v != 1f); };
        yield return know;

        yield return Features.Amount(S, "Progress", "level", "Gain levels", "Adds the missing experience, so level rewards are paid. Levels cannot be taken back", "Level up", new[] { 1, 2, 3, 5, 10, 15, 20, 30, 50 }, 1, LevelUp, confirm: true);
        yield return Features.Amount(S, "Progress", "points", "Gain knowledge points", "This many in each of the four branches", "Add points", new[] { 1, 2, 3, 5, 10, 20 }, 1, AddKnowledgePoints);
        yield return Features.Amount(S, "Progress", "gols", "Add gols", "Through the bag, so the game records the change", "Add gols", new[] { 1000, 5000, 10000, 25000, 50000, 100000, 250000, 500000, 1000000 }, 10000, n =>
        {
            Game.Bag.ChangeGold(n);
            return "Added " + n.ToString("N0") + " gols. You now have " + Game.Bag.Gold.ToString("N0");
        });
    }

    public static IEnumerable<Feature> PermanentStats()
    {
        yield return Permanent("maxhp", "Maximum health", new[] { 10, 25, 50, 100, 250, 500, 1000 }, 50, ActorRunTimeAttrType.Hp, ActorAttrType.HpMax);
        yield return Permanent("maxsp", "Maximum stamina", new[] { 5, 10, 20, 50, 100, 250, 500 }, 20, ActorRunTimeAttrType.Sp, ActorAttrType.SpMax);
        yield return Permanent("maxcp", "Maximum endurance", new[] { 5, 10, 20, 50, 100, 200 }, 10, ActorRunTimeAttrType.Cp, ActorAttrType.CpMax);
        yield return Permanent("attack", "Attack", new[] { 1, 5, 10, 20, 50, 100 }, 5, null, ActorAttrType.Att_l, ActorAttrType.Att_u);
        yield return Permanent("defence", "Defence", new[] { 1, 5, 10, 20, 50, 100 }, 5, null, ActorAttrType.Def);
    }

    // Explicit interface members carry the interface's full name.
    private static System.Reflection.MethodInfo Explicit(Type type, string suffix) =>
        AccessTools.GetDeclaredMethods(type).Single(m => m.Name.EndsWith(suffix, StringComparison.Ordinal));

    // The game keeps these additions in the save, the same way it stores
    // permanent bonuses from items.
    private static Feature Permanent(string id, string name, int[] stops, int def, ActorRunTimeAttrType? refill, params ActorAttrType[] attrs) =>
        Features.Amount(S, "Permanent stats", id, "Raise " + char.ToLower(name[0]) + name.Substring(1), "Stays for good once saved", "Raise", stops, def, n =>
        {
            var a = Game.Actor;
            foreach (var attr in attrs) a.AddPermanentAttr(attr, n);
            if (refill.HasValue) a.SetAttrMax(refill.Value);
            return name + " is now " + a.GetAttr(attrs[attrs.Length - 1]).ToString("0");
        });

    private static string LevelUp(int levels)
    {
        var a = Game.Actor;
        int before = a.GetLevel();
        float keep = xpMult;
        xpMult = 1f;
        // The threshold has a fraction the getter rounds away, and penalties can
        // shrink what arrives, so top up until the level changes.
        try
        {
            for (int target = before + 1; target <= before + levels && a.GetLevel() == target - 1; target++)
                for (int i = 0; i < 5 && a.GetLevel() < target; i++) a.AddExp(Mathf.Max(0, a.GetNextExp() - a.GetCurExp()) + 1);
        }
        finally { xpMult = keep; }
        return a.GetLevel() > before ? "You are now level " + a.GetLevel() : "No level gained. You are probably at the maximum.";
    }

    private static string AddKnowledgePoints(int points)
    {
        var m = Module<ProficiencyModule>.Self;
        float keep = knowledgeMult;
        knowledgeMult = 1f;
        int added = 0;
        try
        {
            foreach (var b in Branches)
                for (int i = 0; i < points; i++)
                {
                    var p = m.proficiencyPoints[b];
                    int before = p.level;
                    var next = m.LevelConfigs.FirstOrDefault(c => c.level == before + 1);
                    int need = m.GetNeedExp(b, next);
                    if (need <= 0) break;
                    m.ChangeProficiencyExp(b, Mathf.Max(0f, need - p.exp));
                    if (p.level == before) break;
                    added++;
                }
        }
        finally { knowledgeMult = keep; }
        return added == 0 ? "No points added. The branches are probably at their maximum." : "Added " + added + " points over the four branches.";
    }

    private static void Regenerate()
    {
        regenTimer += Time.deltaTime;
        if (regenTimer < 1f) return;
        regenTimer = 0f;
        var a = Game.Actor;
        float hp = a.GetAttr(ActorRunTimeAttrType.Hp), max = a.GetAttr(ActorAttrType.HpMax);
        if (hp > 0f && hp < max) a.SetAttr(ActorRunTimeAttrType.Hp, Mathf.Min(max, hp + max * 0.01f));
    }

    private static void ScaleMove(ActionCmpt __instance, ref float __result)
    {
        if (__instance == Game.Actor?.actionCmpt) __result *= speedMult;
        else if (Mount is Actor m && !m.viewData.isAnimMove && __instance == m.actionCmpt) __result *= mountMult;
    }

    private static Actor Mount => Game.Player?.currentRidable;

    private static void ScaleStride(ViewCmpt __instance, ref Vector3 deltaPos)
    {
        if (__instance == Mount?.viewCmpt) deltaPos = new Vector3(deltaPos.x * mountMult, deltaPos.y, deltaPos.z * mountMult);
    }

    private static void ScaleJump(ActionCmpt __instance, ref float __result)
    {
        if (__instance == Game.Actor?.actionCmpt) __result *= jumpMult;
    }

    private static void ScaleDamage(Actor __instance, CasterHandle caster, ref HpChange hpChange)
    {
        if (hpChange.value >= 0f) return;
        if (IsPlayer(__instance)) hpChange.value *= takenMult;
        else if (FromPlayer(caster)) hpChange.value *= dealtMult;
    }

    // Breakable parts of an enemy keep their own health.
    private static void ScalePartDamage(CasterHandle caster, ref HpChange hpChange)
    {
        if (hpChange.value < 0f && FromPlayer(caster)) hpChange.value *= dealtMult;
    }

    private static bool FromPlayer(CasterHandle caster) =>
        Game.Actor != null && SkillerMgr.Instance.GetUserData(caster) is SkillUserData u && u.id == Game.Actor.InstanceId;

    private static void ScaleKnowledge(ref float exp)
    {
        if (exp > 0f) exp *= knowledgeMult;
    }

    private static bool IsPlayer(Actor a) => a != null && a == Game.Actor;

    private static bool SkipPlayerDeath(Actor __instance) => !IsPlayer(__instance);

    private static void ScaleSpeed(Actor __instance, ref float __result)
    {
        if (IsPlayer(__instance)) __result *= speedMult;
        else if (Mount is Actor m && !m.viewData.isAnimMove && __instance == m) __result *= mountMult;
    }

    private static void ScaleExp(Actor __instance, ref int changeValue)
    {
        if (changeValue > 0 && IsPlayer(__instance)) changeValue = (int)(changeValue * xpMult);
    }
}
