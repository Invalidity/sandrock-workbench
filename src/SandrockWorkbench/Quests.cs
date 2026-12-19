using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Pathea;
using Pathea.FrameworkNs;
using Pathea.ItemNs;
using Pathea.MissionNs;
using Pathea.NpcNs;
using Pathea.ScenarioNs;
using Pathea.StoryScript;
using Pathea.SummaryNs;
using Porting;
using UnityEngine;

namespace SandrockWorkbench;

// What a skip would do, worked out from the quest scripts that are loaded now.
internal sealed class SkipPlan
{
    public bool Can;
    public string Why;   // when it cannot
    public string Risk;  // when it can, but the step does more than count
    public List<Trigger> Run = new List<Trigger>();
    public List<Trigger> Finish = new List<Trigger>();
}

internal sealed class Quest
{
    public Mission Mission;
    public int Id => Mission.MissionId;
    public string Name => Mission.MissionNameStr;
    public MissionTargetBase Step => Mission.curTarget;
    public bool Tracked => Mission.IsTracing;
    public string Group => Mission.IsMain ? "Main story" : Mission.IsOrderType || Mission.IsMonsterType || Mission.IsRepairType || Mission.IsSandType ? "Commissions" : "Side quests";

    public string StepText
    {
        get
        {
            if (Step == null) return "No current step";
            Module<MissionManager>.Self.GenerateInfo(Mission, out _, out var parts);
            var counts = parts.Where(p => p.maxCount > 0).Select(p => p.info + " " + p.curCount + "/" + p.maxCount);
            return string.Join("  ·  ", new[] { Step.GetTitle() }.Concat(counts).Where(t => !string.IsNullOrEmpty(t)));
        }
    }
}

internal static class Quests
{
    private static readonly string[] Groups = { "Main story", "Side quests", "Commissions" };
    private static readonly Dictionary<(int Quest, int Step), int> NextMarker = new Dictionary<(int, int), int>();

    public static List<Quest> Running() =>
        Module<MissionManager>.Self.GetMissionRunning().Where(m => m != null && !string.IsNullOrEmpty(m.MissionNameStr))
            .Select(m => new Quest { Mission = m }).OrderBy(q => Array.IndexOf(Groups, q.Group)).ThenBy(q => q.Name).ToList();

    public static string ToggleTrack(Quest q)
    {
        Module<MissionManager>.Self.ToggleTrace(q.Mission);
        return q.Name + (q.Tracked ? " is now tracked." : " is no longer tracked.");
    }

    // Visits the quest's markers one after the other, hand-in person first.
    public static string GoTo(Quest q)
    {
        var spots = Objectives(q.Mission);
        if (spots.Count == 0) return "The game has no marker for this step of " + q.Name + ".";
        var key = (q.Id, q.Step?.targetId ?? -1);
        NextMarker.TryGetValue(key, out int i);
        i %= spots.Count;
        string message = Travel.Go(spots[i], out bool going);
        if (!going) return message;
        NextMarker[key] = i + 1;
        return spots.Count > 1 ? message + " Marker " + (i + 1) + " of " + spots.Count + "." : message;
    }

    public static List<Spot> Objectives(Mission m)
    {
        var list = new List<Spot>();
        void Person(int id)
        {
            var npc = id > 0 ? Module<NpcMgr>.Self.GetNpc(id) : null;
            if (npc?.actor != null && npc.scene != AdditiveScene.Faraway) list.Add(People.Beside(npc));
        }
        void Flags(List<DoubleValue<SceneFlag, Pathea.NaviMarks.Handle>> src)
        {
            if (src == null) return;
            foreach (var f in src)
            {
                var flags = SceneFlagManager.Instance;
                var t = flags.GetTransform(f.value0.scene, f.value0.flagName);
                // The game answers with the manager itself when it has no such flag.
                if (t != null && t != flags.transform) list.Add(new Spot { Scene = f.value0.scene, Pos = t.position, Label = m.MissionNameStr });
            }
        }
        void Positions(List<DoubleValue<ScenePos, Pathea.NaviMarks.Handle>> src)
        {
            if (src != null) foreach (var p in src) list.Add(new Spot { Scene = p.value0.scene, Pos = p.value0.pos, Label = m.MissionNameStr });
        }

        if (m.curTarget != null && m.curTarget.canSubmit) Person(m.curTarget.SubmitNpc);
        if (m.traceNpcList != null) foreach (var n in m.traceNpcList) Person(n.value0);
        Flags(m.traceSceneFlagList);
        Positions(m.traceScenePosList);
        if (m.traceSceneItemList != null)
            foreach (var s in m.traceSceneItemList)
            {
                var d = Module<SceneItemManager>.Self.GetSceneItemData(s.value0.type, s.value0.id);
                if (d != null) list.Add(new Spot { Scene = d.m_scene, Pos = d.m_pos, Label = m.MissionNameStr });
            }
        if (list.Count == 0) { Flags(m.relatedTraceSceneFlagList); Positions(m.relatedTraceScenePosList); }
        return list;
    }

    // ---- skipping ----

    private static readonly string[] Counting = { "MISSION TARGET COUNTER CHANGE", "MISSION TARGET COUNTER CHANGE EX", "MISSION TARGET COUNTER SET" };
    private static readonly string[] Bookkeeping = { "SET VAR", "GLOBAL BLACK BOARD SET", "GLOBAL BLACK BOARD REMOVE" };
    private static readonly string[] Dressing = { "CAMERA", "CUTSCENE UI", "DELAY MASK", "BUBBLE", "ICON", "TRACE", "FADE", "TIP", "STOPWATCH" };
    private static readonly string[] Interrupting = { "CONVERSATION", "CUTSCENE START", "PLAYER SET POS", "CHANGE SCENE", "LOAD SCENE" };

    public static SkipPlan Plan(Mission m)
    {
        var step = m.curTarget;
        if (step == null) return No("This quest has no current step.");
        if (step.canSubmit) return No("This step is done. Hand it in or wait for the next one.");
        if (step is MissionTargetGetItem items)
        {
            var need = items.GetItemInNeed();
            return need != null && need.Count > 0 ? new SkipPlan { Can = true } : No("You already have everything for this step.");
        }
        if (!(step is MissionTargetCounter)) return No("Only item and counting steps can be skipped. Go to this one instead.");

        var plan = new SkipPlan();
        bool waits = step.SubmitNpc > 0, counted = false, world = false, talks = false;
        var events = new HashSet<string>();
        var checkers = new List<Trigger>();
        foreach (var t in Module<Story>.Self.ScriptMgr.CurScript.SelectMany(s => s.AllTriggers))
        {
            if (t.IsFinished || t.mInfo == null) continue;
            waits |= Part(t, "EVENTS").Any(s => Name(s) == "ON MISSION TARGET CAN SUBMIT" && Concerns(s, m, step) && Int(s, "canSubmit") != 0);
            if (Part(t, "CONDITIONS").Any(s => Name(s) == "CHECK TARGET CAN SUBMIT" && Concerns(s, m, step) && Int(s, "canSubmit") != 0)) checkers.Add(t);
            if (!Part(t, "ACTIONS").Any(s => Counting.Contains(Name(s)) && Concerns(s, m, step) && Int(s, "isAdd") != 0)) continue;

            counted = true;
            events.UnionWith(Part(t, "EVENTS").Select(Signature));
            var actions = Part(t, "ACTIONS").Select(Name).ToList();
            bool interrupts = actions.Any(a => Interrupting.Any(a.Contains));
            talks |= interrupts;
            world |= actions.Any(a => !Counting.Contains(a) && !Bookkeeping.Contains(a) && !Dressing.Any(a.Contains) && !Interrupting.Any(a.Contains));
            if (!interrupts) plan.Run.Add(t);
        }
        // Some steps are finished by a second trigger on the same event that
        // looks whether the count is full. The event will not come again after a
        // skip, so that trigger has to be run as well.
        plan.Finish = checkers.Where(t => Part(t, "EVENTS").Any(s => events.Contains(Signature(s)))).ToList();

        if (!counted) return No("Nothing in the quest's scripts counts this step, so a skip could get it stuck.");
        if (!waits && plan.Finish.Count == 0) return No("This step moves on through its own events, so a skip could get it stuck.");
        plan.Can = true;
        var risks = new List<string>();
        if (world) risks.Add("also moves or removes things in the world");
        if (talks) risks.Add("leaves out a conversation or scene");
        if (risks.Count > 0) plan.Risk = "Skipping this step " + string.Join(" and ", risks) + ".";
        return plan;
    }

    private static SkipPlan No(string why) => new SkipPlan { Why = why };

    private static IEnumerable<XmlValues> Part(Trigger t, string name) =>
        t.mInfo.childNodes.Where(c => c.Name == name).SelectMany(Statements);

    private static string Signature(XmlValues s) =>
        string.Join("|", s.keys.Zip(s.values, (k, v) => k + "=" + v).Where(x => !x.StartsWith("order=") && !x.StartsWith("identity=")).OrderBy(x => x, StringComparer.Ordinal));

    private static IEnumerable<XmlValues> Statements(XmlValues node)
    {
        if (node.Name == "STMT") yield return node;
        foreach (var c in node.childNodes)
            foreach (var s in Statements(c)) yield return s;
    }

    private static string Name(XmlValues s) => s.TryGetString("stmt", out var v) ? v : "";

    // Null when the attribute is missing or is the name of a script variable.
    private static int? Int(XmlValues s, string key) => s.TryGetString(key, out var v) && int.TryParse(v, out int n) ? n : (int?)null;

    // -1 in a script means "any quest" or "the latest step".
    private static bool Concerns(XmlValues s, Mission m, MissionTargetBase step)
    {
        int? quest = Int(s, "missionId"), target = Int(s, "targetId");
        return (quest == m.MissionId || quest == -1) && (target == step.targetId || target == -1);
    }

    // A failure inside a game script must reach the player, not just the log.
    public static IEnumerator Skip(Quest q, Action<string> done)
    {
        var work = SkipSteps(q, done);
        while (true)
        {
            try { if (!work.MoveNext()) yield break; }
            catch (Exception e)
            {
                Plugin.Log.LogError(e);
                done("The skip of " + q.Name + " failed part way: " + e.Message + " Reload your last save if the quest looks wrong.");
                yield break;
            }
            yield return work.Current;
        }
    }

    private static IEnumerator SkipSteps(Quest q, Action<string> done)
    {
        string blocked = Game.Blocked;
        var plan = Plan(q.Mission);
        if (blocked != null || !plan.Can) { done(blocked ?? plan.Why); yield break; }

        var step = q.Step;
        if (step is MissionTargetGetItem items)
        {
            var need = items.GetItemInNeed();
            int had = need.Sum(n => Game.BagCount(n.id));
            foreach (var n in need) Game.GiveItem(n.id, n.count, n.grade);
            bool full = need.Sum(n => Game.BagCount(n.id)) - had < need.Sum(n => n.count);
            done("Added " + string.Join(", ", need.Select(n => n.count + " " + Game.ItemName(n.id))) + " for " + q.Name + "."
                + (full ? " Your bag is full, so some of it is at your feet. Make room and pick it up." : HandIn(step)));
            yield break;
        }

        // Run the step's own triggers as if their events had happened. Each one
        // still checks its conditions, so flags are set the way the game does.
        var counter = (MissionTargetCounter)step;
        int idle = 0;
        while (q.Step == step && !counter.canSubmit && idle < 10 && Game.Blocked == null)
        {
            int before = counter.progress.Sum(p => p.count);
            foreach (var t in plan.Run)
            {
                if (q.Step != step || counter.canSubmit) break;
                if (t.IsListening) t.OnEventTriggered();
            }
            if (counter.progress.Sum(p => p.count) > before) { idle = 0; continue; }
            idle++;
            yield return null;
        }
        // Whatever those could not reach, through the call the scripts use.
        if (q.Step == step && !counter.canSubmit)
            foreach (var want in counter.generalArgs.ToList())
                counter.OnCounterChanged(want.id, want.count);
        if (q.Step == step && counter.canSubmit)
            foreach (var t in plan.Finish)
                if (t.IsListening) t.OnEventTriggered();

        done(q.Step != step || counter.canSubmit ? "Skipped a step of " + q.Name + "." + HandIn(step) : "The step of " + q.Name + " did not accept the skip. Nothing else was changed.");
    }

    private static string HandIn(MissionTargetBase step)
    {
        var npc = step.SubmitNpc > 0 ? Module<NpcMgr>.Self.GetNpc(step.SubmitNpc) : null;
        return npc == null ? "" : " Hand in to " + npc.NpcName + ".";
    }

    // Outside the game's save folder, where the Epic cloud sync would overwrite
    // or restore it.
    public static string BackupFolder => Path.Combine(Paths.BepInExRootPath, "SandrockWorkbench-backups");

    public static string BackUpSave()
    {
        var slot = Module<SummaryModule>.Self.GetCurPlayerSummary()?.GetNewestSlot();
        if (string.IsNullOrEmpty(slot?.fileName)) return "This character has no save yet. Save the game first.";
        string source = Directory.GetFiles(ProjectPath.Archive, "*.save", SearchOption.AllDirectories).FirstOrDefault(f => Path.GetFileName(f) == slot.fileName);
        if (source == null) return "The save file " + slot.fileName + " is not on disk. Save the game first.";
        Directory.CreateDirectory(BackupFolder);
        File.Copy(source, Path.Combine(BackupFolder, DateTime.Now.ToString("yyyy-MM-dd HHmmss ") + slot.fileName));
        return "Copied your newest save, from " + File.GetLastWriteTime(source).ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ", to BepInEx\\SandrockWorkbench-backups.";
    }
}
