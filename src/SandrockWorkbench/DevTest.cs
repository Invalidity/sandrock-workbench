using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;
using Pathea;
using Pathea.ActorNs;
using Pathea.ArchiveNs;
using Pathea.BluePrintNs;
using Pathea.ClashDetectNs;
using Pathea.ConversationNs;
using Pathea.CookingNs;
using Pathea.CreationNs;
using Pathea.FrameworkNs;
using Pathea.HomeNs;
using Pathea.ItemNs;
using Pathea.MachineNs;
using Pathea.MissionNs;
using Pathea.Mtas;
using Pathea.PlatformNs;
using Pathea.ProficiencyNs;
using Pathea.SaveNs;
using Pathea.ScenarioNs;
using Pathea.SendGiftNs;
using Pathea.SkillNs;
using Pathea.SocialNs;
using Pathea.StoryScript;
using Pathea.SummaryNs;
using Pathea.SyntheticNs;
using Slot = Pathea.SummaryNs.Slot;
using SandrockWorkbench.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SandrockWorkbench;

// Development self-test. Runs only when BepInEx config [Dev] AutoTestPlayer
// names a player: loads that player's newest save from the title screen,
// exercises every feature, takes screenshots of the menu, writes a report
// next to LogOutput.log and quits. Only the save test writes: one file in an
// empty manual slot of that player, then an overwrite, then it removes it.
internal sealed class DevTest
{
    private readonly Host host;
    private readonly string player;
    private readonly StringBuilder report = new StringBuilder();
    private readonly string dir = Path.Combine(Paths.BepInExRootPath, "SandrockWorkbench-test");
    private int pass, fail;

    public DevTest(Host host, string player) { this.host = host; this.player = player; }

    private void Log(string s) { report.AppendLine(s); Plugin.Log.LogInfo("[test] " + s); }

    private void Check(string name, bool ok, string detail = "")
    {
        if (ok) pass++; else fail++;
        Log((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " :: " + detail : ""));
    }

    private void Flush()
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "report.txt"), $"Sandrock Workbench {Plugin.Version} self-test {DateTime.Now:yyyy-MM-dd HH:mm:ss}\npass {pass}, fail {fail}\n\n" + report);
    }

    public IEnumerator Run()
    {
        Application.runInBackground = true;
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
        Log("Waiting for the title screen");

        float t0 = Time.realtimeSinceStartup;
        Slot slot = null; string foundName = null;
        while (Time.realtimeSinceStartup - t0 < 300)
        {
            yield return new WaitForSecondsRealtime(2);
            if (Game.Scenario == null || Game.Loading || Game.Scene != AdditiveScene.Start) continue;
            List<PlayerSummary> all = null;
            // The summary module only exists once the title screen has finished
            // building; until then the lookup throws and we poll again.
            try { all = Module<SummaryModule>.Self.GetPlayerSummarys(); }
            catch (Exception) { continue; }
            if (all == null || all.Count == 0) continue;
            Log("Players on the title screen: " + string.Join(", ", all.Where(p => p != null).Select(p => p.PlayerName)));
            var match = all.Where(p => p != null && p.PlayerName == player).ToList();
            if (match.Count != 1) { Log($"Expected exactly one player named {player}, found {match.Count}. Stopping."); Flush(); yield break; }
            slot = match[0].GetNewestSlot();
            foundName = match[0].PlayerName;
            break;
        }
        if (slot == null) { Log("Timed out waiting for save summaries."); Flush(); yield break; }
        Log($"Loading {foundName}: {slot.fileName}");
        yield return new WaitForSecondsRealtime(3);

        yield return LoadSave(slot.fileName);
        if (!Game.InGame) { Log("The save did not load."); Flush(); yield break; }
        Log($"In game: scene {Game.Scene}, position {Game.PlayerPos}");
        yield return new WaitForSecondsRealtime(12);

        yield return Guard(TestSave());
        yield return Guard(TestFeatures());
        yield return Guard(TestPlayerExtras());
        yield return Guard(TestReload());
        yield return Guard(TestWorkshop());
        yield return Guard(TestItems());
        yield return Guard(TestStorage());
        yield return Guard(TestPeople());
        yield return Guard(TestTravel());
        yield return Guard(TestWorld());
        yield return Guard(TestQuests());
        yield return Guard(TestUi());
        yield return Guard(TestClicks());
        yield return Guard(TestPlayKeys());
        yield return Guard(TestGameWindows());
        yield return Guard(TestFinalSkip());

        Log($"Done: {pass} passed, {fail} failed.");
        Flush();
        yield return new WaitForSecondsRealtime(2);
        Application.Quit();
    }

    private IEnumerator LoadSave(string fileName)
    {
        // Same steps as the game's own "load from title" path.
        var input = Module<InputModule>.Self.Mgr;
        input.AddDisableInput(this);
        yield return Singleton<PrepareLoadArchive>.Instance.PrepareLoad();
        yield return new WaitForEndOfFrame();
        Singleton<GameMgr>.Instance.LoadArchive(fileName);
        UISystemMgr()?.PopAll();
        Singleton<ControlEventModule>.Instance.GameStart();
        input.RemoveDisableInput(this);

        float t0 = Time.realtimeSinceStartup;
        while (!(Game.InGame && !Game.Loading && Game.Scene != AdditiveScene.Start))
        {
            if (Time.realtimeSinceStartup - t0 > 300) { Log("Timed out waiting for the save to load."); yield break; }
            yield return new WaitForSecondsRealtime(1);
        }
    }

    private static Pathea.UISystemV2.UI.UISystemMgr UISystemMgr() => Pathea.UISystemV2.UI.UISystemMgr.Instance;

    // Runs a test step; an exception fails that step and the run goes on.
    private IEnumerator Guard(IEnumerator step)
    {
        while (true)
        {
            object cur;
            try
            {
                if (!step.MoveNext()) yield break;
                cur = step.Current;
            }
            catch (Exception e)
            {
                Check("step threw", false, e.ToString());
                Flush();
                yield break;
            }
            yield return cur;
        }
    }

    private static Feature F(string id) => Features.All.First(f => f.Id == id);

    private static bool Patched(MethodBase m) =>
        Harmony.GetPatchInfo(m)?.Owners.Contains(Plugin.Guid) ?? false;

    private IEnumerator TestSave()
    {
        var target = AccessTools.Method(typeof(Platform), nameof(Platform.RequestSaveFile));
        Log("RequestSaveFile patch owners: " + string.Join(", ", Harmony.GetPatchInfo(target)?.Owners ?? Enumerable.Empty<string>()));

        var save = Module<Save>.Self;
        float t = Time.realtimeSinceStartup;
        while (!save.CanSave() && Time.realtimeSinceStartup - t < 60) yield return new WaitForSecondsRealtime(1);
        if (!save.CanSave()) { Check("game allows saving", false, save.GetLockedInfo()); yield break; }

        var me = Module<SummaryModule>.Self.GetCurPlayerSummary();
        if (me?.PlayerName != player) { Check("save test runs on " + player, false, "current player " + me?.PlayerName); yield break; }
        int slot = Enumerable.Range(0, me.ManualCount).First(i => me.Get(i, true) == null);

        var before = SaveFiles();
        bool started = save.RequestManual(slot, false);
        yield return WaitSaved();
        var first = SaveFiles().Except(before).ToList();
        Check("save writes one new file", started && first.Count == 1 && !before.Except(SaveFiles()).Any(), $"slot {slot}: " + string.Join(", ", first));
        if (first.Count != 1) yield break;

        if (SaveFix.PendingOldFile == null) { Log("Save fix not active; overwrite checks skipped."); yield break; }

        // The save window sets this field before it overwrites a slot.
        SaveFix.PendingOldFile.SetValue(null, first[0]);
        Platform.RequestResult result = (r, h) => { };
        SaveFix.DeleteOldAfterSave(ProjectPath.Archive, "failed.save", ref result);
        result(Platform.IOResult.Failed, 0);
        yield return new WaitForSecondsRealtime(2);
        Check("failed overwrite keeps the old file", SaveFiles().Contains(first[0]));

        SaveFix.PendingOldFile.SetValue(null, first[0]);
        started = save.RequestManual(slot, true);
        yield return WaitSaved();
        var second = SaveFiles().Except(before).ToList();
        Check("overwrite replaces the old file", started && second.Count == 1 && second[0] != first[0], string.Join(", ", second));
        Check("other saves still there", !before.Except(SaveFiles()).Any(), before.Count + " files before");
        Check("pending file cleared", SaveFix.PendingOldFile.GetValue(null) == null);
        Module<ArchiveMgr>.Self.Delete(second[0]);
        yield return new WaitForSecondsRealtime(2);
        Check("test save removed", SaveFiles().OrderBy(x => x).SequenceEqual(before.OrderBy(x => x)));
    }

    // Permanent stats have to survive a save, and the Back list must not.
    private IEnumerator TestReload()
    {
        float hp = Game.Actor.GetAttr(ActorAttrType.HpMax), def = Game.Actor.GetAttr(ActorAttrType.Def);
        int level = Game.Actor.GetLevel();
        var before = SaveFiles();
        var me = Module<SummaryModule>.Self.GetCurPlayerSummary();
        Module<Save>.Self.RequestManual(Enumerable.Range(0, me.ManualCount).First(i => me.Get(i, true) == null), false);
        yield return WaitSaved();
        var made = SaveFiles().Except(before).ToList();
        if (made.Count != 1) { Check("save for the reload test", false, made.Count + " new files"); yield break; }
        Travel.BackStack.Add(Travel.Here);
        var old = Game.Actor;
        yield return LoadSave(made[0]);
        yield return new WaitForSecondsRealtime(8);
        var a = Game.Actor;
        Check("a loaded save has a new player", a != null && a != old);
        Check("permanent stats and level survive a reload", a.GetAttr(ActorAttrType.HpMax) == hp && a.GetAttr(ActorAttrType.Def) == def && a.GetLevel() == level, $"health {hp} -> {a.GetAttr(ActorAttrType.HpMax)}, defence {def} -> {a.GetAttr(ActorAttrType.Def)}, level {a.GetLevel()}");
        Check("Back list is empty after loading a save", Travel.BackStack.Count == 0);

        // An automatic save goes through the same repaired call.
        Module<Save>.Self.RequestAuto();
        yield return WaitSaved();
        var auto = SaveFiles().Except(before).Except(made).ToList();
        Check("automatic save writes a file", auto.Count == 1 && auto[0].StartsWith("Auto"), string.Join(", ", auto));
        foreach (var f in made.Concat(auto)) Module<ArchiveMgr>.Self.Delete(f);
        yield return new WaitForSecondsRealtime(3);
        Check("reload test saves removed", SaveFiles().OrderBy(x => x).SequenceEqual(before.OrderBy(x => x)));
    }

    private static List<string> SaveFiles() =>
        Directory.GetFiles(ProjectPath.Archive, "*.save", SearchOption.AllDirectories).Select(Path.GetFileName).ToList();

    private static IEnumerator WaitSaved()
    {
        float t = Time.realtimeSinceStartup;
        while (Module<ArchiveMgr>.Self.IsSaving && Time.realtimeSinceStartup - t < 60) yield return null;
        yield return new WaitForSecondsRealtime(3);
    }

    private IEnumerator TestFeatures()
    {
        Check("features registered", Features.All.Count >= 7, Features.All.Count + " features; broken: " + string.Join(",", Features.Broken));
        var a = Game.Actor;

        foreach (var (id, attr) in new[] { ("god", ActorRunTimeAttrType.Hp), ("stamina", ActorRunTimeAttrType.Sp), ("endurance", ActorRunTimeAttrType.Cp) })
        {
            float before = a.GetAttr(attr);
            a.SetAttrMax(attr);
            float max = a.GetAttr(attr);
            a.SetAttr(attr, Mathf.Max(1, max * 0.25f));
            F(id).SetOn(true);
            yield return null; yield return null;
            float now = a.GetAttr(attr);
            Check(id + " refills " + attr, Mathf.Approximately(now, max), $"max {max}, after tick {now}");
            if (id == "god") Check("god installs the death guard", Patched(AccessTools.Method(typeof(Actor), nameof(Actor.SetDead))));
            F(id).SetOn(false);
            a.SetAttr(attr, Mathf.Max(1, max * 0.5f));
            yield return null; yield return null;
            Check(id + " off stops refilling", a.GetAttr(attr) < max, "value " + a.GetAttr(attr));
            if (id == "god") Check("god off removes the death guard", !Patched(AccessTools.Method(typeof(Actor), nameof(Actor.SetDead))));
            a.SetAttr(attr, before);
        }

        float run0 = a.GetRunSpeed(), walk0 = a.GetWalkSpeed();
        F("speed").SetValue(2f);
        Check("speed 2x run", Mathf.Abs(a.GetRunSpeed() - run0 * 2) < 0.01f, $"{run0} -> {a.GetRunSpeed()}");
        Check("speed 2x walk", Mathf.Abs(a.GetWalkSpeed() - walk0 * 2) < 0.01f, $"{walk0} -> {a.GetWalkSpeed()}");
        F("speed").SetValue(1f);
        Check("speed back to normal", Mathf.Approximately(a.GetRunSpeed(), run0) && !Patched(AccessTools.Method(typeof(Actor), nameof(Actor.GetRunSpeed))));

        var exp = AccessTools.Method(typeof(Actor), nameof(Actor.AddExp));
        F("xp").SetValue(2f);
        Check("xp multiplier installs its patch", Patched(exp));
        F("xp").SetValue(1f);
        Check("xp multiplier off removes its patch", !Patched(exp));

        int gold0 = Game.Bag.Gold;
        string msg = F("gols").Run();
        Check("add gols", Game.Bag.Gold - gold0 == 10000, msg);
        Game.Bag.ChangeGold(-10000);

        float hp0 = a.GetAttr(ActorRunTimeAttrType.Hp);
        a.SetAttrMax(ActorRunTimeAttrType.Hp);
        float hpMax = a.GetAttr(ActorRunTimeAttrType.Hp);
        a.SetAttr(ActorRunTimeAttrType.Hp, 1);
        F("refill").Run();
        Check("refill action", Mathf.Approximately(a.GetAttr(ActorRunTimeAttrType.Hp), hpMax), $"1 -> {a.GetAttr(ActorRunTimeAttrType.Hp)} of {hpMax}");
        a.SetAttr(ActorRunTimeAttrType.Hp, hp0);
    }

    private IEnumerator TestPlayerExtras()
    {
        var a = Game.Actor;
        float max = a.GetAttr(ActorAttrType.HpMax);
        a.SetAttr(ActorRunTimeAttrType.Hp, max * 0.5f);
        F("regen").SetOn(true);
        yield return new WaitForSeconds(3.5f);
        float healed = a.GetAttr(ActorRunTimeAttrType.Hp);
        F("regen").SetOn(false);
        Check("regen heals about 1% a second", healed > max * 0.515f && healed < max * 0.56f, $"{max * 0.5f:0} -> {healed:0} of {max:0}");

        F("fall").SetOn(true);
        yield return null; yield return null;
        bool locked = a.motorCmpt.fallInjuryLock.IsLocked();
        F("fall").SetOn(false);
        Check("no fall damage locks and unlocks", locked && !a.motorCmpt.fallInjuryLock.IsLocked());

        foreach (var (id, attr, add) in new[] { ("maxhp", ActorAttrType.HpMax, 50f), ("maxsp", ActorAttrType.SpMax, 20f), ("maxcp", ActorAttrType.CpMax, 10f), ("attack", ActorAttrType.Att_u, 5f), ("defence", ActorAttrType.Def, 5f) })
        {
            float was = a.GetAttr(attr);
            string msg = F(id).Run();
            Check("permanent " + attr, a.GetAttr(attr) >= was + add - 0.5f, $"{was} -> {a.GetAttr(attr)} :: {msg}");
        }

        int level = a.GetLevel();
        string up = F("level").Run();
        Check("level up", a.GetLevel() == level + 1, $"{level} -> {a.GetLevel()} :: {up}");

        var prof = Module<ProficiencyModule>.Self;
        int Points() => prof.proficiencyPoints.Values.Sum(p => p.point);
        int points = Points();
        string pts = F("points").Run();
        Check("knowledge points", Points() == points + 4, $"{points} -> {Points()} :: {pts}");

        var fight = prof.proficiencyPoints[ProficiencyType.Fight];
        float Gain(float mult)
        {
            F("kxp").SetValue(mult);
            float was = fight.exp;
            prof.ChangeProficiencyExp(ProficiencyType.Fight, 1f);
            return fight.exp - was;
        }
        float g1 = Gain(1f), g3 = Gain(3f);
        F("kxp").SetValue(1f);
        Check("knowledge multiplier", g1 > 0 && Mathf.Abs(g3 - g1 * 3) < 0.05f, $"1x {g1}, 3x {g3}");

        yield return Guard(TestDamage());
    }

    private IEnumerator TestDamage()
    {
        var a = Game.Actor;
        var target = AccessTools.GetDeclaredMethods(typeof(Actor)).Single(m => m.Name.EndsWith(".ApplyHpChange"));
        float Hit(float taken)
        {
            F("taken").SetValue(taken);
            a.SetAttrMax(ActorRunTimeAttrType.Hp);
            float before = a.GetAttr(ActorRunTimeAttrType.Hp);
            var hp = new HpChange { value = -100f, hideEffect = true };
            ((ISkillTarget)a).ApplyHpChange(a.GetCasterHandle(), ref hp, new HitResult { hitPos = a.GamePos, hitDir = Vector3.forward }, 0);
            return before - a.GetAttr(ActorRunTimeAttrType.Hp);
        }
        float full = Hit(1f), half = Hit(0.5f), none = Hit(0f);
        F("taken").SetValue(1f);
        a.SetAttrMax(ActorRunTimeAttrType.Hp);
        Check("damage taken scales", full > 0 && Mathf.Abs(half - full / 2) <= 1f && none == 0f, $"1x {full}, 0.5x {half}, 0x {none}");
        yield return null;

        // Runs the patch body on a bystander without hurting them.
        var victim = People.List("All", "")[0].Npc.actor;
        F("dealt").SetValue(3f);
        bool patched = Patched(target);
        var args = new object[] { victim, a.GetCasterHandle(), new HpChange { value = -10f } };
        AccessTools.Method(typeof(PlayerFeatures), "ScaleDamage").Invoke(null, args);
        F("dealt").SetValue(1f);
        float dealt = ((HpChange)args[2]).value;
        Check("damage dealt recognises the player as attacker", patched && !Patched(target) && Mathf.Approximately(dealt, -30f), "-10 -> " + dealt);
    }

    private bool gathered;

    // A hit on a real tree or rock, with the damage the game reads from the player.
    private IEnumerator TestGather()
    {
        if (gathered) yield break;
        var rock = UnityEngine.Object.FindObjectsOfType<Pathea.ResourcePointNs.CatchableResourcePoint>().FirstOrDefault(x => x.ResourcePointData != null && x.ResourcePointData.currentHp > 8f);
        var tree = UnityEngine.Object.FindObjectsOfType<Pathea.TerrainTree.TerrainTreeObject>().FirstOrDefault(x => x.Config != null && !x.isStump);
        if (rock == null && tree == null) { Log("No tree or rock loaded here."); yield break; }
        var target = rock != null ? (Pathea.CatchNs.ICatchTarget)rock : tree;
        float Damage() => rock != null ? -rock.ResourcePointData.currentHp : Module<Pathea.TerrainTree.TerrainTreeModule>.Self.GetTreeDatas(tree.TerrainKey)[tree.Index].damagedHealth;
        var a = Game.Actor;
        float had = a.attrData.gatherDamage;
        a.attrData.gatherDamage = 0.5f;
        var read = AccessTools.GetDeclaredMethods(typeof(Actor)).Single(m => m.Name.EndsWith(".GetCatchDamage"));
        float Hit(float mult)
        {
            F("gather").SetValue(mult);
            float before = Damage();
            target.DoCatched((float)read.Invoke(a, null));
            return Damage() - before;
        }
        float one = Hit(1f), five = Hit(5f);
        F("gather").SetValue(1f);
        a.attrData.gatherDamage = had;
        gathered = true;
        Check("a real tree or rock takes 5x damage", one > 0f && Mathf.Abs(five - one * 5f) < 0.01f, $"{(rock != null ? rock.name : tree.name)}: {one} -> {five}");
        yield return null;
    }

    private IEnumerator TestJump()
    {
        var p = Game.Player;
        var peak = new float[2];
        bool open = !Physics.Raycast(p.GamePos + Vector3.up * 0.3f, Vector3.up, 12f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < 2; i++)
        {
            F("jump").SetValue(i == 0 ? 1f : 2f);
            float y0 = p.GamePos.y, t = Time.time;
            p.SetJump(true);
            while (Time.time - t < 2.5f) { peak[i] = Mathf.Max(peak[i], p.GamePos.y - y0); yield return null; }
            p.SetJump(false);
            yield return new WaitForSeconds(0.5f);
        }
        F("jump").SetValue(1f);
        if (open)
        {
            var a = Game.Actor;
            float drop = Module<GlobalModule>.Self.GlobalMisc.fallInjuryHeight + 6f;
            var ground = p.GamePos;
            var lost = new float[2];
            for (int i = 0; i < 2; i++)
            {
                F("fall").SetOn(i == 1);
                a.SetAttrMax(ActorRunTimeAttrType.Hp);
                yield return null;
                float hp = a.GetAttr(ActorRunTimeAttrType.Hp), t = Time.time;
                a.motorCmpt.MoveTo(ground + Vector3.up * drop, setGroundState: false);
                yield return new WaitForSeconds(0.5f);
                while (p.GamePos.y > ground.y + 0.5f && Time.time - t < 15f) yield return null;
                yield return new WaitForSeconds(1f);
                lost[i] = hp - a.GetAttr(ActorRunTimeAttrType.Hp);
                p.GamePos = ground;
                yield return new WaitForSeconds(1f);
            }
            F("fall").SetOn(false);
            a.SetAttrMax(ActorRunTimeAttrType.Hp);
            Check("no fall damage on a real fall", lost[0] > 0f && lost[1] <= 0f, $"{drop:0} m fall: lost {lost[0]:0} health, with the switch {lost[1]:0}");
        }
        Check("jump height 2x", peak[0] > 0.3f && peak[1] > peak[0] * 1.6f, $"1x {peak[0]:0.00} m, 2x {peak[1]:0.00} m, open sky {open}");
    }

    // The game's own queue with a stand-in machine, so the result does not
    // depend on what this save has built.
    private sealed class TestProduction : MachineProduction
    {
        public int Made;
        private readonly MachineProductionType type;
        public TestProduction(MachineProductionType type) : base(new MachineAttribute())
        {
            this.type = type;
            AddQueue();
            GetQueue(0).Add(5, 60f, null);
        }
        public override MachineProductionType ProductionType => type;
        public override void DeserializeUserData(SafeReader reader, out object userData) => userData = null;
        public override void SerializeUserData(SafeWriter writer, object userData) { }
        public override void Output(MachineProductQueue queue, ProductInfo info, int count, int remainingCount) => Made += count;
    }

    private static (int Made, float Charged) WorkTenMinutes(MachineProductionType type)
    {
        var p = new TestProduction(type);
        float charged = p.Update(10f);
        return (p.Made, charged);
    }

    private IEnumerator TestWorkshop()
    {
        const MachineProductionType craft = MachineProductionType.Synthetic, cook = MachineProductionType.Cooking, crops = MachineProductionType.Planting;
        var plain = WorkTenMinutes(craft);
        F("icraft").SetOn(true);
        var c = WorkTenMinutes(craft); var cCook = WorkTenMinutes(cook); var cCrops = WorkTenMinutes(crops);
        F("icraft").SetOn(false);
        Check("instant crafting finishes the queue", plain.Made == 0 && c.Made == 5 && c.Charged <= 10f, $"off {plain.Made}, on {c.Made} of 5, charged {c.Charged} of 10 min");
        Check("instant crafting leaves cooking and crops alone", cCook.Made == 0 && cCrops.Made == 0);
        F("icook").SetOn(true);
        var k = WorkTenMinutes(cook); var kCraft = WorkTenMinutes(craft);
        F("icook").SetOn(false);
        Check("instant cooking", k.Made == 5 && kCraft.Made == 0);
        F("pspeed").SetValue(6f);
        var s6 = WorkTenMinutes(craft);
        F("pspeed").SetValue(1f);
        Check("production speed 6x", s6.Made == 1 && s6.Charged <= 10f, $"made {s6.Made} in 10 min, charged {s6.Charged}");
        Check("production back to normal", WorkTenMinutes(craft).Made == 0 && !Patched(AccessTools.Method(typeof(MachineProductQueue), nameof(MachineProductQueue.Work))));

        var machines = Module<MachineModule>.Self.machines;
        var supports = machines.SelectMany(m => m.supports.Where(x => x != null && x.PerMinuteCost > 0f)).ToList();
        Log($"Machines in the save: {machines.Count}, using fuel or water: {supports.Count}");
        if (supports.Count > 0)
        {
            var sup = supports[0];
            float original = sup.CurrentValue;
            sup.Add(sup.MaximumValue);
            float v0 = sup.CurrentValue;
            F("fuel").SetOn(true);
            sup.Update(10f);
            float held = sup.CurrentValue;
            sup.Add(-sup.CurrentValue);
            float minutes = sup.GetSupportMinutes(10f);
            F("fuel").SetOn(false);
            sup.Add(original);
            Check("no fuel or water needed", v0 > 0 && held == v0 && minutes == 10f, $"{sup.SupportType}: {v0} -> {held}, empty machine runs {minutes} of 10 min");
        }

        var smith = machines.FirstOrDefault(m => m.GetProduction() is MachineSyntheticProduction p && (p.QueueCount == 0 || p.GetQueue(0).Count == 0));
        Log("Machines: " + string.Join(", ", machines.Select(m => Game.ItemName(m.Config.id) + " (" + m.Config.productionType + ")")));
        var simple = Module<SyntheticModule>.Self.Configs.First(r => Game.ItemName(r.itemId) == "Copper Bars");
        if (smith == null) Log("No idle crafting machine in this save.");
        else
        {
            var prod = (MachineSyntheticProduction)smith.GetProduction();
            if (prod.QueueCount == 0) prod.AddQueue();
            prod.Add(simple.id, 3, new List<ItemInstance>(), new Pathea.GeneratorNs.GradeCalculator(), 0);
            float minutes = prod.GetQueue(0).GetTotalRemainingMinutes();
            F("fuel").SetOn(true); F("icraft").SetOn(true);
            float t = Time.time;
            while (prod.GetQueue(0).Count > 0 && Time.time - t < 10f) yield return null;
            F("icraft").SetOn(false); F("fuel").SetOn(false);
            Check("a real machine finishes at once", prod.GetQueue(0).Count == 0, $"{Game.ItemName(smith.Config.id)}: {minutes:0} game minutes of work in {Time.time - t:0.0} s");
        }

        var recipe = Module<SyntheticModule>.Self.Configs.First(r => r.rawMaterials.Any(m => m.y > 1));
        int Need() => recipe.Materials.Max(m => m.y);
        int n0 = Need(); F("minmat").SetOn(true); int n1 = Need(); F("minmat").SetOn(false); int n2 = Need();
        Check("one of each ingredient", n0 > 1 && n1 == 1 && n2 == n0, $"{Game.ItemName(recipe.itemId)}: {n0}, on {n1}, off {n2}");

        F("asm").SetOn(true); bool free = CreationBuilder.isFreeAssembly; F("asm").SetOn(false);
        Check("free assembly flag", free && !CreationBuilder.isFreeAssembly);

        var bp = Module<BluePrintModule>.Self;
        string b = F("blueprints").Run();
        Check("blueprints unlocked", bp.Configs.All(x => bp.IsUnlocked(x.id)), $"{b} {bp.GetUnlockCount()} in total, {bp.Configs.Count()} in the table");
        var ck = Module<CookingModule>.Self;
        string rmsg = F("recipes").Run();
        Check("recipes unlocked", ck.FormulaConfigs.Where(x => x.isActive && ck.GetCookingConfigByFormula(x.id) != null).All(x => ck.IsCookingFormulaUnlock(x.id)), rmsg);
        yield return null;
    }

    private IEnumerator TestStorage()
    {
        if (Storages.All().All(x => x.Unit == null)) Log("Placed a test box: " + PlaceBox());
        yield return null;
        var all = Storages.All();
        Log("Storages: " + all.Count + " :: " + string.Join("; ", all.Select(x => x.Name + " (" + x.Where + (x.Unit == null ? ", cabinet" : "") + ")")));
        var copper = ItemCatalog.All.First(e => e.Name == "Copper Bars");
        var box = all.FirstOrDefault(x => x.Unit != null);
        if (box != null)
        {
            box.Items.Add(Module<ItemInstance.Module>.Self.Create(copper.Id, 7, copper.Grades[0], gradeClamp: true), false);
            yield return null;
            Check("storage search finds a new item", Storages.Holding(copper.Id).Any(h => h.Storage.Items == box.Items && h.Count >= 7), box.Name);
        }
        int bag = Game.BagCount(copper.Id), stored = Storages.Holding(copper.Id).Sum(h => h.Count);
        Storages.Owned().TryGetValue(copper.Id, out int total);
        Check("owned total matches bag and storage", total == bag + stored && total > 0, $"bag {bag}, stored {stored}, total {total}");
    }

    // In memory only, like everything after the save test.
    private static string PlaceBox()
    {
        var near = Unit.allTypeUnits.FirstOrDefault(u => u.InRegion != null && u is MachineUnit);
        if (near == null) return "no machine to place it beside";
        var cfg = Module<StorageConfigMgr>.Self.cfgs.First(c => c.storageType == StorageType.StorageBox && c.isPlayerStorage && Module<UnitConfigModule>.Self.GetConfig(c.id) != null);
        var at = near.area[0];
        for (int r = 1; r < 15; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    var cell = new CellIndex(at.x + dx, at.y + dy);
                    if (!near.InRegion.IsValidCell(cell)) continue;
                    var item = Module<ItemInstance.Module>.Self.Create(cfg.id, 1, GradeType.Grade_0, gradeClamp: true);
                    if (near.InRegion.PutDownUnit(new ItemPutInfo { cellIndex = cell }, item)) return Game.ItemName(cfg.id) + " in " + near.InRegion.Scene;
                }
        return "no free cell";
    }

    private IEnumerator TestPeople()
    {
        var all = People.List("All", "");
        Check("people listed", all.Count > 10, all.Count + " :: " + string.Join("; ", all.Take(12).Select(p => $"{p.Name}, {p.Tier} {p.Favor}, {p.Where}")));
        int romance = People.List("Can romance", "").Count;
        Check("romance filter", romance > 0 && romance < all.Count, romance + " people");

        var who = all.First(p => !p.Here && !p.Away);
        var scene = who.Npc.scene; var pos = who.Npc.actor.GamePos;
        string msg = People.Summon(who);
        yield return new WaitForSeconds(2);
        Check("summon from another area", who.Here && who.Distance < 6f, $"{msg} :: from {scene}, now {who.Where}");
        yield return Shot("people-summoned");
        msg = Travel.Back();
        yield return null;
        float off = Vector3.Distance(who.Npc.actor.GamePos, pos);
        Check("back returns the person", who.Npc.scene == scene && off < 3f, $"{msg} :: {who.Npc.scene}, {off:0.0} m off");

        int f0 = who.Favor;
        msg = People.AddFavor(who, 100);
        Check("add favour", who.Favor >= f0 + 100, msg);
        float hpMax = Game.Actor.GetAttr(ActorAttrType.HpMax);
        msg = People.MaxFavor(who);
        Log($"Maximum health around max favour: {hpMax} -> {Game.Actor.GetAttr(ActorAttrType.HpMax)}");
        int top = SocialDataBase.GetTypeRange(Module<SocialModule>.Self.GetSocialType(who.Id)).y;
        Check("max favour", who.Favor == top, msg);
    }

    // Real pointer events at each control's place on screen, so a control that is
    // covered, off the window or not wired up fails here.
    private IEnumerator TestClicks()
    {
        host.OpenForTest();
        yield return null; yield return null;
        var menu = host.Menu.transform;
        var es = EventSystem.current;
        GameObject Top(Component c, out Vector2 at)
        {
            var rt = (RectTransform)c.transform;
            at = RectTransformUtility.WorldToScreenPoint(null, rt.TransformPoint(rt.rect.center));
            var hits = new List<RaycastResult>();
            es.RaycastAll(new PointerEventData(es) { position = at }, hits);
            return hits.Count > 0 ? hits[0].gameObject : null;
        }
        bool Click(Component c)
        {
            var top = Top(c, out var at);
            if (top == null || !top.transform.IsChildOf(c.transform)) return false;
            var e = new PointerEventData(es) { position = at, button = PointerEventData.InputButton.Left };
            return ExecuteEvents.ExecuteHierarchy(top, e, ExecuteEvents.pointerClickHandler) != null;
        }
        Button Named(string text) => menu.GetComponentsInChildren<Button>().FirstOrDefault(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text == text);

        foreach (var sec in new[] { "Player", "Items", "People", "Travel", "Quests", "Workshop", "World", "Settings" })
        {
            bool clicked = Click(Named(sec));
            yield return null; yield return null;
            var window = (RectTransform)menu.Find("Window");
            var controls = menu.GetComponentsInChildren<Selectable>().Cast<Component>().Concat(menu.GetComponentsInChildren<Switch>())
                .Where(c => RectTransformUtility.RectangleContainsScreenPoint(window, RectTransformUtility.WorldToScreenPoint(null, c.transform.position))).ToList();
            var covered = controls.Where(c => { var top = Top(c, out _); return top != null && !top.transform.IsChildOf(c.transform) && !c.transform.IsChildOf(top.transform) && c.GetComponentInParent<ScrollRect>() == null; }).Select(c => c.name).ToList();
            Check("clicking the " + sec + " tab", clicked && covered.Count == 0, controls.Count + " controls" + (covered.Count > 0 ? ", covered: " + string.Join(", ", covered) : ""));
        }

        Click(Named("Player"));
        yield return null; yield return null;
        var first = menu.GetComponentsInChildren<Switch>().First();
        bool on1 = Click(first) && F("god").On, off1 = Click(first) && !F("god").On;
        Check("clicking a switch", on1 && off1);

        host.Menu.Search("gain one level");
        yield return null; yield return null;
        int level = Game.Actor.GetLevel();
        Click(Named("Level up"));
        bool armed = Named("Confirm") != null && Game.Actor.GetLevel() == level;
        Click(Named("Confirm"));
        Check("second click before a level up", armed && Game.Actor.GetLevel() == level + 1, "level " + level + " -> " + Game.Actor.GetLevel());
        host.Menu.Search("");
        yield return null; yield return null;

        Click(Named("Settings"));
        yield return null; yield return null;
        bool keep = Plugin.KeepSwitches.Value;
        var keepSwitch = menu.GetComponentsInChildren<Switch>().First();
        Click(keepSwitch); bool flipped = Plugin.KeepSwitches.Value != keep;
        Click(keepSwitch);
        Check("settings switch", flipped && Plugin.KeepSwitches.Value == keep);

        var box = menu.GetComponentsInChildren<TMP_InputField>().First();
        box.Select(); box.ActivateInputField();
        yield return null; yield return null;
        bool typing = Host.IsTyping(KeyCode.M), insert = Host.IsTyping(KeyCode.Insert);
        box.DeactivateInputField(); es.SetSelectedGameObject(null);
        yield return null;
        Check("a letter key does not close the menu while typing", typing && !insert && !Host.IsTyping(KeyCode.M));

        Click(Named("People"));
        yield return null; yield return null;
        var scroll = menu.GetComponentsInChildren<ScrollRect>().First();
        scroll.content.anchoredPosition = new Vector2(0, 300);
        var far = People.List("All", "").Last();
        host.Menu.SelectPerson(far.Id);
        yield return null;
        Click(Named("+100 favour"));
        yield return null;
        Check("raising favour keeps the list in place", Mathf.Abs(scroll.content.anchoredPosition.y - 300) < 1f, far.Name + " " + far.Favor);
        Click(Named("Close"));
        Check("clicking Close", !host.Menu.Open);
    }

    // Last, because these open the game's own windows.
    private IEnumerator TestGameWindows()
    {
        var box = Storages.All().FirstOrDefault(x => x.Unit != null);
        if (box != null)
        {
            host.OpenForTest();
            yield return null; yield return null;
            host.CloseThen(box.Unit.OpenStorage);
            yield return new WaitForSecondsRealtime(3);
            Check("storage window opens from the menu", UISystemMgr().CurStateType.ToString() == "StorageBox" && !host.Menu.Open, "state " + UISystemMgr().CurStateType);
            yield return Shot("storage-open");
            UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming);
            yield return new WaitForSecondsRealtime(2);
            Check("free to act after the window closes", Game.Blocked == null, "state " + UISystemMgr().CurStateType);
        }

        var who = People.List("All", "").First(p => !p.Away && People.CannotGift(p) == null);
        People.Summon(who);
        yield return new WaitForSeconds(2);
        Check("close enough to talk after a summon", People.TooFar(who) == null, who.Name + ", " + who.Where);
        host.CloseThen(() => People.Gift(who));
        yield return new WaitForSecondsRealtime(3);
        Check("gift window opens", Module<SendGiftModule>.Self.IsSendingGift(), who.Name + ", state " + UISystemMgr().CurStateType);
        yield return Shot("gift-open");
        var stood = Game.PlayerPos;
        int spots = Travel.BackStack.Count;
        string refused = Travel.Go(new Spot { Scene = Game.Scene, Pos = stood + Vector3.right * 3f, Label = "test", Exact = true });
        Travel.Back();
        Check("travel waits while a game window is open", Game.Blocked != null && Vector3.Distance(Game.PlayerPos, stood) < 0.5f && Travel.BackStack.Count == spots, refused);
        Module<SendGiftModule>.Self.CancelSending();
        UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming);
        yield return new WaitForSecondsRealtime(2);
        host.CloseThen(() => People.Talk(who));
        yield return new WaitForSecondsRealtime(2);
        Check("conversation starts", Module<ConversationManager>.Self.InTalking(who.Id), who.Name);
        yield return Shot("talk-open");
        Module<ConversationManager>.Self.ClearTalkingState();
        UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming);
        yield return new WaitForSecondsRealtime(2);
    }

    private IEnumerator TestWorld()
    {
        var time = Game.Time;
        F("freeze").SetOn(true);
        yield return null;
        var t0 = time.CurrentTime;
        yield return new WaitForSecondsRealtime(2);
        bool still = time.CurrentTime == t0;
        F("freeze").SetOn(false);
        yield return new WaitForSecondsRealtime(2);
        Check("freeze time", still && time.CurrentTime > t0, $"frozen {still}, then {(time.CurrentTime - t0).TotalMinutes:0.0} min in 2 s");

        var h0 = time.CurrentTime;
        string msg = F("hour").Run();
        Check("skip one hour", Math.Abs((time.CurrentTime - h0).TotalMinutes - 60) < 1, msg);

        int locks = time.pauseLock.list.Count;
        host.OpenForTest();
        yield return null;
        var m0 = time.CurrentTime;
        yield return new WaitForSecondsRealtime(2);
        bool paused = time.CurrentTime == m0;
        host.Menu.Close();
        yield return new WaitForSecondsRealtime(1);
        Check("the clock pauses with the menu open", paused && time.CurrentTime > m0 && time.pauseLock.list.Count == locks);

        var a = Game.Actor;
        float had = a.attrData.gatherDamage;
        a.attrData.gatherDamage = 10f;
        var read = AccessTools.GetDeclaredMethods(typeof(Actor)).Single(m => m.Name.EndsWith(".GetCatchDamage"));
        float g1 = (float)read.Invoke(a, null);
        F("gather").SetValue(3f);
        float g3 = (float)read.Invoke(a, null);
        F("gather").SetValue(1f);
        float back = (float)read.Invoke(a, null);
        a.attrData.gatherDamage = had;
        Check("gathering damage 3x", g1 == 10f && g3 == 30f && back == 10f, $"{g1} -> {g3} -> {back}");

        var digs = AccessTools.Method(typeof(Player), nameof(Player.GetDigRadius));
        F("dig").SetValue(2f); bool digOn = Patched(digs); F("dig").SetValue(1f);
        var fish = AccessTools.Method(typeof(Pathea.SandFishingNs.SandFishingGame), "GetCurFailFactor");
        F("fish").SetOn(true); bool fishOn = Patched(fish); F("fish").SetOn(false);
        Check("dig radius and fishing install and remove", digOn && fishOn && !Patched(digs) && !Patched(fish), "patch state only");

        // A table that always gives the same thing, so amounts can be compared.
        var gen = Module<Pathea.GeneratorNs.ItemGeneratorModule>.Self;
        var group = Module<Pathea.GeneratorNs.GeneratorModule>.Self.Configs.First(c => c.elements.Length == 1 && c.elements[0].idWeights.Length == 1
            && gen.GetConfig(c.elements[0].idWeights[0].id) is var g && g != null && g.randomType == Pathea.GeneratorNs.RandomType.Num && g.parameters[0] >= 1f && Module<ItemPrototypeModule>.Self.Get(g.itemId) != null);
        int Drop(float mult)
        {
            F("drops").SetValue(mult);
            int n = 0;
            Module<ItemDropMgr>.Self.CreateDropItem(group.id, Game.PlayerPos, Vector3.zero, changeItemAction: l => n = l.Sum(i => i.Count));
            return n;
        }
        int d1 = Drop(1f), d5 = Drop(5f), d0 = Drop(1f);
        Check("drop amounts 5x", d1 > 0 && d5 == d1 * 5 && d0 == d1, $"table {group.id}: {d1} -> {d5} -> {d0}");

        F("god").SetOn(true); F("speed").SetValue(2f);
        AccessTools.Field(typeof(Host), "lastCharacter").SetValue(host, (Guid?)Guid.NewGuid());
        AccessTools.Field(typeof(Host), "lastActor").SetValue(host, null);
        yield return null; yield return null;
        Check("switches go off for a different character", Features.All.All(f => !f.Active));
        F("god").SetOn(true);
        AccessTools.Field(typeof(Host), "lastActor").SetValue(host, null);
        yield return null; yield return null;
        bool kept = F("god").On;
        F("god").SetOn(false);
        Check("switches stay on for the same character", kept);
    }

    private IEnumerator TestQuests()
    {
        var all = Quests.Running();
        Log("Running quests: " + string.Join("; ", all.Select(q => $"{q.Name} [{q.Group}] {q.StepText}, {Quests.Objectives(q.Mission).Count} markers, skip: {(Quests.Plan(q.Mission) is var p && p.Can ? "yes" : p.Why)}")));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var q in all) { Quests.Plan(q.Mission); Quests.Objectives(q.Mission); }
        Log($"Working out {all.Count} quests took {watch.Elapsed.TotalMilliseconds:0.0} ms over {Module<Story>.Self.ScriptMgr.CurScript.Count} loaded scripts");
        Check("running quests listed", all.Count > 0 && all.All(q => q.Name.Length > 0));

        var one = all[0];
        bool was = one.Tracked;
        Quests.ToggleTrack(one); bool flipped = one.Tracked != was; Quests.ToggleTrack(one);
        Check("track and untrack", flipped && one.Tracked == was, one.Name);

        var marked = all.FirstOrDefault(q => Quests.Objectives(q.Mission).Count > 0);
        if (marked == null) Log("No quest has a marker.");
        else
        {
            var home = Game.Scene;
            var spot = Quests.Objectives(marked.Mission)[0];
            string msg = Quests.GoTo(marked);
            if (spot.Scene != home) yield return WaitLoaded(spot.Scene); else yield return new WaitForSecondsRealtime(1);
            float d = Vector3.Distance(Flat(Game.PlayerPos), Flat(spot.Pos));
            Check("go to a quest marker", Game.Scene == spot.Scene && d < 22f, $"{msg} :: {spot.Scene}, {d:0.0} m away");
            Travel.Back();
            if (spot.Scene != home) yield return WaitLoaded(home); else yield return new WaitForSecondsRealtime(1);
        }

        var bring = all.FirstOrDefault(q => q.Step is MissionTargetGetItem && Quests.Plan(q.Mission).Can);
        if (bring == null) Log("No quest is waiting for items.");
        else
        {
            var step = bring.Step;
            string said = null;
            // Room for the item: the earlier tests fill this save's small bag.
            foreach (string spare in new[] { "Copper Bars", "Action Boots" })
            {
                int n = 999;
                foreach (var e in ItemCatalog.All.Where(x => x.Name == spare)) Game.Bag.Remove(e.Id, ref n, false);
            }
            yield return Quests.Skip(bring, m => said = m);
            yield return new WaitForSecondsRealtime(1);
            Check("skip a bring-items step", bring.Step != step || step.canSubmit, $"{said} :: {bring.StepText}");
        }

        int files = System.IO.Directory.Exists(Quests.BackupFolder) ? System.IO.Directory.GetFiles(Quests.BackupFolder).Length : 0;
        string backup = Quests.BackUpSave();
        var copies = new DirectoryInfo(Quests.BackupFolder).GetFiles().OrderBy(f => f.Name).ToList();
        Check("save backup", copies.Count == files + 1 && copies.Last().Length > 100000, backup);
        copies.Last().Delete();

        // Real quests this save has not reached, started in memory only.
        yield return StartStep(1700160, 1700161, 3);
        yield return SkipCount("a count finished by a second trigger", 1700160);
        // Two steps in a row that warn first, the first one through the menu.
        yield return StartStep(1800366, 1800367, 1);
        var warned = Find(1800366);
        string risk = Quests.Plan(warned.Mission).Risk;
        host.OpenForTest();
        host.Menu.ShowSection("Quests");
        yield return null;
        var click = AccessTools.Method(typeof(Ui.Menu), "SkipClicked");
        click.Invoke(host.Menu, new object[] { warned });
        yield return null; yield return null;
        bool asked = warned.Step.targetId == 1 && !warned.Step.canSubmit && host.Menu.GetComponentsInChildren<TextMeshProUGUI>().Any(t => t.text == "Confirm skip");
        yield return Shot("quest-warning");
        click.Invoke(host.Menu, new object[] { warned });
        for (int i = 0; i < 120 && warned.Step.targetId == 1; i++) yield return null;
        if (host.Menu.Open) host.Menu.Close();
        Check("a risky skip warns, then works on the second click", risk != null && asked && warned.Step.targetId == 2, $"{risk} :: now {warned.StepText}");
        yield return SkipCount("the next risky step", 1800366);

        yield return StartStep(1200068, 1200069, 2);
        var own = Quests.Plan(Find(1200068).Mission);
        Check("refuses a step with its own chain", !own.Can, own.Why);
        yield return StartStep(1200060, 1200061, 2);
        var none = Quests.Plan(Find(1200060).Mission);
        Check("refuses a step nothing counts", !none.Can, none.Why);
        foreach (int id in new[] { 1200068, 1200060, 1700160, 1800366 })
        {
            var mission = Module<MissionManager>.Self.GetRunningMission(id);
            if (mission != null) Module<MissionManager>.Self.GetMissionRunning().Remove(mission);
        }
    }

    private static Quest Find(int id) => new Quest { Mission = Module<MissionManager>.Self.GetRunningMission(id) };

    // Starts a quest and puts it on the given step, with the same script and
    // step data the game uses.
    private static IEnumerator StartStep(int mission, int script, int target)
    {
        var mm = Module<MissionManager>.Self;
        mm.DeliverMission(mission, 0, "", 0, "");
        mm.StartMission(mission);
        var mgr = Module<Story>.Self.ScriptMgr;
        if (!mgr.IsScriptLoading(script)) mgr.AddToLoadList(script);
        float t = Time.realtimeSinceStartup;
        while (mgr.FindScriptById(script) == null && Time.realtimeSinceStartup - t < 10f) yield return null;
        yield return null; yield return null;
        if (mm.GetRunningMission(mission).curTarget?.targetId == target) yield break;
        IEnumerable<Porting.XmlValues> Walk(Porting.XmlValues n) => new[] { n }.Concat(n.childNodes.SelectMany(Walk));
        string Get(Porting.XmlValues n, string k) => n.TryGetString(k, out var v) ? v : "";
        var made = Walk(Module<Story>.Self.GetScriptNode(script)).First(n => Get(n, "stmt") == "UPDATE MISSION INFO" && Get(n, "missionId") == mission.ToString() && Get(n, "targetId") == target.ToString());
        mm.AddMissionTarget(mission, target, int.Parse(Get(made, "type")), int.Parse(Get(made, "title")), int.Parse(Get(made, "desc")), Get(made, "reqTarget"), int.Parse(Get(made, "npc")));
        yield return null;
    }

    private IEnumerator SkipCount(string name, int mission)
    {
        var q = Find(mission);
        var step = q.Step;
        var plan = Quests.Plan(q.Mission);
        string before = q.StepText, said = null;
        yield return Quests.Skip(q, m => said = m);
        for (int i = 0; i < 60 && q.Step == step; i++) yield return null;
        bool moved = q.Step != step || plan.Finish.Any(t => !t.IsListening) || Module<Story>.Self.ScriptMgr.CurScript.SelectMany(s => s.AllTriggers)
            .Any(t => t.mInfo.childNodes.Where(c => c.Name == "EVENTS").SelectMany(c => c.childNodes).Any(s => s.TryGetString("stmt", out var n) && n == "ON MISSION TARGET CAN SUBMIT" && s.TryGetString("missionId", out var id) && id == mission.ToString() && s.TryGetString("targetId", out var tg) && tg == step.targetId.ToString()) && !t.IsListening);
        Check("skip " + name, step.canSubmit && moved, $"{before} -> {said} risk: {plan.Risk ?? "none"}; now: {(q.Mission.curTarget != null ? q.StepText : "ended")}");
    }

    // Last, because the quest goes on into a scene of its own.
    private IEnumerator TestFinalSkip()
    {
        Check("free to act before the last skip", Game.Blocked == null, "state " + UISystemMgr().CurStateType);
        yield return StartStep(1200239, 1200240, 1);
        yield return SkipCount("a count the quest waits for", 1200239);
        yield return new WaitForSecondsRealtime(1);
        yield return Shot("after-skip");
    }

    // The runner script presses real keys when it sees the request file and the
    // game is the window in front.
    private IEnumerator TestPlayKeys()
    {
        Check("period is free and on Back", Plugin.BackKey.Value == KeyCode.Period && Hotkeys.UsedBy(KeyCode.Period, Plugin.BackKey) == null);
        string f5 = Ui.Menu.BindKey(Plugin.BackKey, KeyCode.F5), taken = Ui.Menu.BindKey(Plugin.MarkerKey, KeyCode.Period);
        Check("refuses keys already in use", Plugin.BackKey.Value == KeyCode.Period && Plugin.MarkerKey.Value == KeyCode.None, f5 + " / " + taken);
        string set = Ui.Menu.BindKey(Plugin.MarkerKey, KeyCode.Comma);
        bool bound = Plugin.MarkerKey.Value == KeyCode.Comma;
        Ui.Menu.BindKey(Plugin.MarkerKey, KeyCode.Delete);
        Check("sets and clears a key", bound && Plugin.MarkerKey.Value == KeyCode.None, set);

        F("god").SetOn(true); F("speed").SetValue(2f); F("drops").SetValue(3f);
        yield return new WaitForSecondsRealtime(0.6f);
        var bar = host.QuickBar;
        Check("quick bar lists what is on", bar.Visible && bar.Shown.Contains("God mode") && bar.Shown.Contains("2.0×"), bar.Shown);
        Check("quick bar cannot take clicks", bar.GetComponentInParent<GraphicRaycaster>() == null && bar.GetComponentsInChildren<Graphic>(true).All(g => !g.raycastTarget));
        yield return Shot("quick-bar");
        host.OpenForTest();
        yield return new WaitForSecondsRealtime(0.6f);
        bool hidden = !bar.Visible;
        host.Menu.Close();
        F("god").SetOn(false); F("speed").SetValue(1f); F("drops").SetValue(1f);
        yield return new WaitForSecondsRealtime(0.6f);
        Check("quick bar hides", hidden && !bar.Visible);

        var start = Game.PlayerPos;
        Travel.Go(new Spot { Scene = Game.Scene, Pos = start + Game.Player.GameRot * Vector3.forward * 1.5f, Label = "test", Exact = true });
        int spots = Travel.BackStack.Count;
        yield return PressKey("period", () => Travel.BackStack.Count < spots);
        if (keyPressed) Check("pressing period goes back", Travel.BackStack.Count == spots - 1 && Vector3.Distance(Game.PlayerPos, start) < 0.5f);
        yield return PressKey("insert", () => host.Menu.Open);
        if (keyPressed) Check("pressing Insert opens the menu", host.Menu.Open);
        if (host.Menu.Open)
        {
            yield return PressKey("escape", () => !host.Menu.Open);
            yield return new WaitForSecondsRealtime(0.5f);
            if (keyPressed) Check("pressing Esc closes only the menu", !host.Menu.Open && Game.Blocked == null, "state " + UISystemMgr().CurStateType);
        }
    }

    private bool keyPressed;

    private IEnumerator PressKey(string key, Func<bool> worked)
    {
        string ask = Path.Combine(dir, "press-" + key), sent = Path.Combine(dir, "sent-" + key);
        File.WriteAllText(ask, "");
        float t = Time.realtimeSinceStartup;
        while (!File.Exists(sent) && Time.realtimeSinceStartup - t < 15f) yield return null;
        keyPressed = File.Exists(sent);
        File.Delete(ask);
        if (!keyPressed) { Log("Key " + key + " was not pressed; the game was probably not in front."); yield break; }
        File.Delete(sent);
        t = Time.realtimeSinceStartup;
        while (!worked() && Time.realtimeSinceStartup - t < 3f) yield return null;
    }

    private IEnumerator TestItems()
    {
        var all = ItemCatalog.All;
        Check("item catalogue", all.Count > 500, all.Count + " items; categories " + string.Join(", ", all.GroupBy(e => e.Category).Select(g => g.Key + " " + g.Count())));
        Log("Sample items: " + string.Join("; ", all.Take(8).Select(e => $"{e.Id} {e.Name} [{e.Category}] icon={e.Icon}")));
        var copper = all.FirstOrDefault(e => e.Name == "Copper Bars") ?? all.First(e => e.Category == "Materials");
        int n0 = Game.BagCount(copper.Id);
        Game.GiveItem(copper.Id, 5, copper.Grades[0]);
        yield return null;
        int n1 = Game.BagCount(copper.Id);
        Check("give item " + copper.Name, n1 - n0 == 5, $"{n0} -> {n1}");
        var graded = all.FirstOrDefault(e => e.Grades.Length > 1 && e.Category == "Equipment");
        if (graded != null)
        {
            int g0 = Game.BagCount(graded.Id);
            Game.GiveItem(graded.Id, 1, graded.Grades.Last());
            yield return null;
            Check("give graded item " + graded.Name + " at " + ItemCatalog.GradeName(graded.Grades.Last()), Game.BagCount(graded.Id) - g0 == 1);
        }
        Check("search finds items", ItemCatalog.Filter("All", "copper").Any(), string.Join(", ", ItemCatalog.Filter("All", "copper").Take(5).Select(e => e.Name)));
    }

    private IEnumerator TestTravel()
    {
        var places = Travel.Places();
        Check("places listed", places.Count > 0, places.Count + " places: " + string.Join("; ", places.GroupBy(p => p.Group).Select(g => g.Key + " " + g.Count())));
        var origin = Game.Scene;

        // Leaving an interior means a scene change through the game's loader.
        if (Game.Scene != AdditiveScene.Main)
        {
            var stop = places.FirstOrDefault(p => p.Group == "Bus stops" && p.Spot.Scene == AdditiveScene.Main);
            if (stop == null) { Check("scene change", false, "no bus stop in Main"); yield break; }
            string m = Travel.Go(stop.Spot);
            yield return WaitLoaded(AdditiveScene.Main);
            float d0 = Vector3.Distance(Flat(Game.PlayerPos), Flat(stop.Spot.Pos));
            Check($"scene change {origin} -> Main ({stop.Name})", Game.Scene == AdditiveScene.Main && d0 < 10, $"{m} :: scene {Game.Scene}, {d0:0.0} m from target");
            yield return Shot("travel-scene-change");
            places = Travel.Places();
        }

        var start = Game.PlayerPos;
        var targets = places.Where(p => p.Spot.Scene == Game.Scene && Vector3.Distance(p.Spot.Pos, start) > 30)
            .GroupBy(p => p.Group).Select(g => g.OrderBy(p => Vector3.Distance(p.Spot.Pos, start)).First()).Take(3).ToList();
        if (targets.Count == 0) { Check("same-scene teleport", false, "no place 30 m away in " + Game.Scene); yield break; }
        string msg = null;
        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            msg = Travel.Go(target.Spot);
            yield return new WaitForSecondsRealtime(2);
            var at = Game.PlayerPos;
            float d = Vector3.Distance(Flat(at), Flat(target.Spot.Pos));
            bool roof = Physics.Raycast(at + Vector3.up * 0.3f, Vector3.up, 4f, ~0, QueryTriggerInteraction.Ignore);
            Check($"teleport to {target.Group}/{target.Name}", d < 22 && !roof, $"{msg} :: {d:0.0} m from icon, y {at.y:0.0} vs {target.Spot.Pos.y:0.0}, roof {roof}");
            yield return Shot("travel-arrived-" + i);
            yield return Guard(TestGather());
            if (i == targets.Count - 1) yield return Guard(TestJump());
        }
        for (int i = 1; i < targets.Count; i++) { Travel.Back(); yield return new WaitForSecondsRealtime(1); }

        var near = People.List("In this area", "").OrderByDescending(p => p.Distance).First();
        msg = People.GoTo(near);
        yield return new WaitForSecondsRealtime(1);
        float arrived = near.Distance;
        var stoodAt = Game.PlayerPos;
        yield return new WaitForSecondsRealtime(2);
        Check("go to a person in this area", arrived < 6f && near.Distance < 6f, $"{msg} :: {near.Name}, {arrived:0.0} m away on arrival, {near.Distance:0.0} m after 2 s; player moved {Vector3.Distance(stoodAt, Game.PlayerPos):0.0} m");
        Travel.Back();
        yield return new WaitForSecondsRealtime(1);
        var indoors = People.List("All", "").First(p => !p.Here && !p.Away && !Game.IsRuin(p.Npc.scene));
        var room = indoors.Npc.scene;
        msg = People.GoTo(indoors);
        yield return WaitLoaded(room);
        Check("go to a person in another area", Game.Scene == room && indoors.Distance < 10f, $"{msg} :: {indoors.Name} in {room}, now in {Game.Scene}, {indoors.Distance:0.0} m away");
        Travel.Back();
        yield return WaitLoaded(AdditiveScene.Main);

        msg = Travel.Back();
        yield return new WaitForSecondsRealtime(2);
        float back = Vector3.Distance(Flat(Game.PlayerPos), Flat(start));
        Check("back returns within the scene", back < 2, $"{msg} :: {back:0.0} m from start");

        if (origin != Game.Scene)
        {
            msg = Travel.Back();
            yield return WaitLoaded(origin);
            Check("back returns to " + origin, Game.Scene == origin, msg + " :: scene " + Game.Scene);
        }
        Check("map marker lookup runs", true, Travel.TryMapMarker(out var mk) ? "marker at " + mk.Pos : "no marker set");
    }

    private IEnumerator WaitLoaded(AdditiveScene scene)
    {
        float t = Time.realtimeSinceStartup;
        yield return new WaitForSecondsRealtime(1);
        while ((Game.Loading || Game.Scene != scene) && Time.realtimeSinceStartup - t < 90)
            yield return new WaitForSecondsRealtime(1);
        yield return new WaitForSecondsRealtime(4);
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

    private IEnumerator TestUi()
    {
        host.OpenForTest();
        yield return null; yield return null; yield return null;
        var mgr = Module<InputModule>.Self.Mgr;
        Check("menu takes game input", mgr.lastPeekReceiver is InputCapture, "top receiver " + mgr.lastPeekReceiver?.GetType().Name);
        Check("cursor visible", Cursor.visible, "lockState " + Cursor.lockState);
        foreach (var s in new[] { "Player", "Items", "People", "Travel", "Quests", "Workshop", "World", "Settings" })
        {
            host.Menu.ShowSection(s);
            yield return null;
            yield return Shot("section-" + s.ToLower());
        }
        host.Menu.ShowSection("Items");
        host.Menu.SelectItemByName("Copper Bars");
        yield return new WaitForSecondsRealtime(1);
        yield return Shot("items-copper");
        host.Menu.ShowSection("People");
        host.Menu.SelectPerson(People.List("All", "")[0].Id);
        yield return null;
        yield return Shot("people-detail");
        host.Menu.Search("pen");
        yield return null;
        yield return Shot("search-people");
        host.Menu.Search("copper");
        yield return null;
        yield return Shot("search-copper");
        host.Menu.Search("");
        host.Menu.Close();
        yield return null; yield return null; yield return null;
        Check("closing returns game input", !(mgr.lastPeekReceiver is InputCapture), "top receiver " + mgr.lastPeekReceiver?.GetType().Name);
    }

    private IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        string path = Path.Combine(dir, name + ".png");
        ScreenCapture.CaptureScreenshot(path);
        yield return null; yield return null;
        Log("screenshot " + name + ".png");
    }
}
