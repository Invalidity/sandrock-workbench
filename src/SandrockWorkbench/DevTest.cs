using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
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
using Pathea.ItemAttrNs;
using Pathea.ItemContainers;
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
// names a player: loads that player's save from the title screen (the newest, or
// the pinned one from the runner script),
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

    // Written out at once, so a run that stops still shows how far it got.
    private void Log(string s) { report.AppendLine(s); Plugin.Log.LogInfo("[test] " + s); Flush(); }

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
        // The player's own remembered switches stay out of the test.
        Features.MemoryFolder = dir;
        // So do the player's keys and other settings. The runner script puts the
        // config file back afterwards.
        foreach (var setting in Plugin.Cfg.Select(c => c.Value).Where(c => c != Plugin.AutoTestPlayer).ToList()) setting.BoxedValue = setting.DefaultValue;
        // The game saves on its own at story steps and at bedtime, and deletes an
        // older save to make room.
        foreach (string save in new[] { nameof(Save.TryAuto), nameof(Save.TryStory) })
            new Harmony("sandrock.workbench.test").Patch(AccessTools.Method(typeof(Save), save), prefix: new HarmonyMethod(typeof(DevTest), nameof(NoAutosave)));
        // The player's own theme, keys and pins would change the results. The
        // runner script puts the settings file back afterwards.
        foreach (var setting in Plugin.Cfg.Where(s => s.Value != Plugin.AutoTestPlayer).ToList()) setting.Value.BoxedValue = setting.Value.DefaultValue;
        Theme.Use(Plugin.MenuTheme.Value);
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
        // The runner can hand over a fixed save, so that results do not depend on
        // how far the player has got. The game takes a name relative to its save
        // folder, which lets it read the file without putting it there.
        string load = slot.fileName, pinned = Path.Combine(dir, "pinned", player + ".save");
        if (File.Exists(pinned))
        {
            string folder = Path.GetDirectoryName(Directory.GetFiles(ProjectPath.Archive, slot.fileName, SearchOption.AllDirectories).First());
            load = string.Concat(Enumerable.Repeat("..\\", folder.Split('\\').Length - 1)) + pinned.Substring(Path.GetPathRoot(pinned).Length);
        }
        Log($"Loading {foundName}: {(load == slot.fileName ? load : "the pinned save")}");
        yield return new WaitForSecondsRealtime(3);

        testSave = load;
        yield return LoadSave(load);
        if (!Game.InGame) { Log("The save did not load."); Flush(); yield break; }
        string loaded = Module<SummaryModule>.Self.GetCurPlayerSummary()?.PlayerName;
        if (loaded != player) { Log($"Loaded {loaded} instead of {player}. Stopping before anything is written."); Flush(); yield break; }
        Log($"In game: scene {Game.Scene}, position {Game.PlayerPos}");
        yield return new WaitForSecondsRealtime(12);

        var tests = new Func<IEnumerator>[]
        {
            TestSave, TestFeatures, TestPlayerExtras, TestReload, TestRestore, TestWorkshop, TestItems, TestStorage, TestPeople, TestTravel, TestWorld,
            TestQuests, TestUi, TestClicks, TestAmounts, TestPlayKeys, TestThemes, TestPins, TestCompatibility, TestCabinets, TestGiftGuide, TestBirthdays, TestDoors, TestJealousy, TestCritters,
            TestCamera, TestJetpack, TestMount, TestCombatExtras, TestShops, TestGameWindows, TestBigWindows, TestFinalSkip, TestStayUp, TestWeatherReload, TestRemoval
        };
        string only = Path.Combine(dir, "pinned", "only");
        if (File.Exists(only))
        {
            tests = File.ReadAllLines(only).Select(n => tests.Append(ReleaseShots).Append(TestAllSkips).First(x => x.Method.Name == n)).ToArray();
            Log("Only " + string.Join(", ", tests.Select(x => x.Method.Name)));
        }
        foreach (var test in tests) yield return Stage(test);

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
        // The title screen is not in between here, so the quest list on screen has
        // to be emptied by hand. A quest that is in it twice stops the game from
        // saving again.
        foreach (var list in Resources.FindObjectsOfTypeAll<Pathea.UISystemV2.UI.MissionTraceUI>()) list.Clear();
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

    private void Step(System.Action test)
    {
        try { test(); }
        catch (Exception e) { Check("step threw", false, e.ToString()); }
    }

    // The cabinet and door tests need placed furniture and doors around them.
    // Somewhere in town with nothing close by or overhead: walls push the camera
    // in, and roofs stop a climb.
    private IEnumerator OpenGround()
    {
        yield return GoOutside();
        bool Clear()
        {
            var eye = Game.PlayerPos + Vector3.up * 1.5f;
            return !Physics.Raycast(eye, Vector3.up, 20f, ~0, QueryTriggerInteraction.Ignore)
                && Enumerable.Range(0, 12).All(i => !Physics.SphereCast(eye, 0.3f, Quaternion.Euler(0, i * 30, 0) * Vector3.forward, out _, 9f, ~0, QueryTriggerInteraction.Ignore));
        }
        foreach (var place in Travel.Places().Where(p => p.Spot.Scene == AdditiveScene.Main))
        {
            if (Clear()) { Log("Open ground at " + Flat(Game.PlayerPos)); yield break; }
            Travel.Go(place.Spot);
            yield return new WaitForSecondsRealtime(2);
        }
        Check("open ground to test on", Clear());
    }

    private IEnumerator GoOutside()
    {
        if (Game.Scene == AdditiveScene.Main) yield break;
        Travel.Go(Travel.Places().First(p => p.Group == "Bus stops" && p.Spot.Scene == AdditiveScene.Main).Spot);
        yield return WaitLoaded(AdditiveScene.Main);
        Check("outside for the next tests", Game.Scene == AdditiveScene.Main, Game.Scene.ToString());
    }

    // Runs one test from a clean start. Nobody is there to close a window it
    // leaves open, and an open window pauses the game for every test after it.
    private IEnumerator Stage(Func<IEnumerator> test)
    {
        string name = test.Method.Name;
        yield return Settle(name);
        Log("== " + name);
        var steps = new Stack<IEnumerator>();
        steps.Push(Guard(test()));
        float start = Time.realtimeSinceStartup;
        while (steps.Count > 0)
        {
            if (Time.realtimeSinceStartup - start > (name == nameof(TestAllSkips) ? 3600 : StageLimit))
            {
                Check(name + " finishes in time", false, $"stopped after {StageLimit} s, screen {UISystemMgr().CurStateType}, time scale {Time.timeScale}, loading {Game.Loading}");
                yield return Shot("stuck-" + name);
                break;
            }
            // Waits are stepped here too, so the limit also ends one that never comes back.
            var top = steps.Peek();
            bool more;
            try { more = top.MoveNext(); }
            catch (Exception e) { Check("step threw in " + name, false, e.ToString()); break; }
            if (!more) steps.Pop();
            else if (top.Current is IEnumerator inner) steps.Push(inner);
            else yield return top.Current;
        }
        yield return Settle(null);
    }

    private const float StageLimit = 240;

    // Closing only the window leaves the game thinking it is still open, and
    // every later conversation then has no text.
    private static void CloseTalk()
    {
        var talk = Module<ConversationManager>.Self;
        if (talk.inDialog) talk.EndDialog();
        talk.ClearTalkingState();
        UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming);
    }

    // Back to plain play: no window, conversation or switch left over, and room
    // in the backpack. Nothing here reaches a save.
    private IEnumerator Settle(string before)
    {
        for (float t = Time.realtimeSinceStartup; Game.Loading && Time.realtimeSinceStartup - t < 90;) yield return null;
        if (host.Menu != null && host.Menu.Open) host.Menu.Close();
        for (int i = 0; i < 10 && Game.Blocked != null; i++)
        {
            Log($"Closing what was left open{(before == null ? "" : " before " + before)}: {UISystemMgr().CurStateType}");
            CloseTalk();
            yield return new WaitForSecondsRealtime(1);
        }
        if (Game.Blocked != null) Check("the screen is clear" + (before == null ? "" : " before " + before), false, UISystemMgr().CurStateType + ", " + Game.Blocked);
        foreach (var f in Features.All.Where(f => f.Active)) { Log("Turning off " + f.Id); if (f.Kind == FeatureKind.Toggle) f.SetOn(false); else f.SetValue(f.Default); }
        var bag = Game.Bag.storage;
        for (int i = bag.SlotCount - 1; i >= 0 && bag.FreeCount < 8; i--)
            if (bag.GetInfo(i).Count > 0 && !(ItemCatalog.All.FirstOrDefault(e => e.Id == bag.GetInfo(i).PrototypeId)?.Quest ?? true)) bag.RemoveAt(i, false);
    }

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
        var folders = BackupFolders();
        bool copied = SaveBackup.All(out string during);
        Check("full backup waits for a save", !copied && BackupFolders().SequenceEqual(folders), during);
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
        var slots = AddTestSlots();
        var friend = People.List("All", "").First(p => SocialDataBase.GetLevelIndex(Module<SocialModule>.Self.GetSocialLevel(p.Id)) > 0 && Module<SocialModule>.Self.CanAddFavor(p.Id));
        int favour0 = friend.Favor; string tier0 = friend.Tier;
        string lowered = People.StepLevel(friend, -1);
        int favour1 = friend.Favor; string tier1 = friend.Tier;
        Check("favour level goes down", favour1 < favour0 && tier1 != tier0, lowered);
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
        CheckTestSlots(slots);
        friend = People.List("All", "").First(p => p.Id == friend.Id);
        Check("a lowered favour level survives a reload", friend.Favor == favour1 && friend.Tier == tier1, $"{friend.Name}: {tier0} {favour0}, lowered to {tier1} {favour1}, loaded as {friend.Tier} {friend.Favor}");
        People.StepLevel(friend, 1);
        Check("favour level goes back up", friend.Tier == tier0, friend.Tier + " " + friend.Favor);

        // An automatic save goes through the same repaired call. With every
        // automatic slot taken the game would delete the player's oldest one.
        var auto = new List<string>();
        if (Module<SummaryModule>.Self.GetCurPlayerSummary().autoSlots.All(s => !string.IsNullOrEmpty(s.fileName))) Log("Both automatic slots are taken; automatic save skipped.");
        else
        {
            Module<Save>.Self.RequestAuto();
            yield return WaitSaved();
            auto = SaveFiles().Except(before).Except(made).ToList();
            Check("automatic save writes a file", auto.Count == 1 && auto[0].StartsWith("Auto"), string.Join(", ", auto));
        }
        foreach (var f in made.Concat(auto)) Module<ArchiveMgr>.Self.Delete(f);
        yield return new WaitForSecondsRealtime(3);
        Check("reload test saves removed", SaveFiles().OrderBy(x => x).SequenceEqual(before.OrderBy(x => x)));
    }

    // Puts an item in the last of the added slots. No part of the mod touches
    // loading, so what comes back is what the game keeps without it.
    private List<(string Name, int Slots, int Item)> AddTestSlots()
    {
        if (!Storages.All().Any(x => x.Unit is StorageUnit)) Log("Placed a test box: " + Place(StorageType.StorageBox));
        var added = new List<(string, int, int)>();
        var item = ItemCatalog.All.First(e => e.Name == "Copper Bars");
        foreach (var (name, items) in SlotTargets())
        {
            int had = items.SlotCount, free = items.FreeCount;
            string msg = Storages.SlotActions().First(f => f.Label == "Add slots: " + name).Run();
            int last = items.SlotCount - 1;
            if (had < Storages.MostSlots) Check("slots added to " + name, last == had + 9 && items.FreeCount == free + 10, msg);
            items.AddToIndex(Module<ItemInstance.Module>.Self.Create(item.Id, 5, item.Grades[0], gradeClamp: true), last, false);
            added.Add((name, items.SlotCount, item.Id));
        }
        return added;
    }

    private void CheckTestSlots(List<(string Name, int Slots, int Item)> added)
    {
        var now = SlotTargets();
        for (int i = 0; i < added.Count; i++)
        {
            var (name, slots, item) = added[i];
            var items = now[i].Items;
            var last = items.GetInfo(items.SlotCount - 1);
            Check("added slots and what is in them survive a reload: " + name, now[i].Name == name && items.SlotCount == slots && last.PrototypeId == item && last.Count == 5, $"{slots} -> {items.SlotCount} slots, last slot {last.Count} x {Game.ItemName(item)}");
        }
    }

    private static List<(string Name, ItemContainer Items)> SlotTargets()
    {
        var box = Storages.All().First(x => x.Unit is StorageUnit);
        return new List<(string, ItemContainer)> { ("Backpack", Game.Bag.storage), (box.Name, box.Items) };
    }

    // Backs up every save, copies one of Esme's back through the menu and loads it.
    private IEnumerator TestRestore()
    {
        var folders = BackupFolders();
        var own = new List<string>();
        yield return SaveNew(own);
        var before = SaveFiles();
        var hashes = HashSaves(ProjectPath.Archive);
        SaveBackup.All(out string message);
        string folder = BackupFolders().Except(folders).Single();
        // As an automatic save, which has to land in a manual slot. It holds the
        // state of now, so the tests after this one are not affected.
        string auto = Path.Combine(folder, "Auto" + own[0].Substring(own[0].IndexOf('_')));
        File.Move(Path.Combine(folder, own[0]), auto);
        var set = SaveBackup.Sets().First();
        var all = set.Files.Select(f => (File: f, Info: SaveBackup.Read(f))).ToList();
        Check("a backup lists every save of every slot", set.Path == folder && all.Count == before.Count && all.All(x => x.Info != null), message + " " + string.Join(", ", all.GroupBy(x => x.Info?.playerName).Select(g => g.Key + " " + g.Count())));

        host.OpenForTest();
        host.Menu.ShowSection("Settings");
        yield return new WaitForSecondsRealtime(0.5f);
        Button Named(string text) => host.Menu.GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text == text);
        Named("Show backups").onClick.Invoke();
        yield return Shot("restore-list");
        Named("Show saves").onClick.Invoke();
        yield return Shot("restore-saves");
        var rows = host.Menu.GetComponentsInChildren<Button>().Where(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text == "Copy to an empty slot").ToList();
        var ordered = all.OrderByDescending(x => x.Info.systemTime).ToList();
        int pick = ordered.FindIndex(x => x.File == auto);
        rows[pick].onClick.Invoke();
        yield return new WaitForSecondsRealtime(3);
        host.Menu.Close();
        var made = SaveFiles().Except(before).ToList();
        bool same = made.Count == 1 && File.ReadAllBytes(Directory.GetFiles(ProjectPath.Archive, made[0], SearchOption.AllDirectories)[0]).SequenceEqual(File.ReadAllBytes(ordered[pick].File));
        bool untouched = HashSaves(ProjectPath.Archive).Count == hashes.Count + 1 && hashes.All(h => HashSaves(ProjectPath.Archive).Contains(h));
        var slots = Module<SummaryModule>.Self.GetPlayerSummarys().First(p => p.Id == ordered[pick].Info.playerIdentity).manualSlots;
        Check("a restored save is a new slot and changes no other", same && untouched && slots.Count(s => made.Contains(s.fileName)) == 1, Path.GetFileName(ordered[pick].File) + " -> " + string.Join(", ", made));
        if (made.Count != 1) yield break;
        yield return LoadSave(made[0]);
        yield return new WaitForSecondsRealtime(5);
        Check("the restored save loads", Game.Player.name == player && Game.Actor.GetLevel() == ordered[pick].Info.playerLevel, $"{Game.Player.name}, level {Game.Actor.GetLevel()}, expected {ordered[pick].Info.playerLevel}");
        Module<ArchiveMgr>.Self.Delete(made[0]);
        Module<ArchiveMgr>.Self.Delete(own[0]);
        yield return new WaitForSecondsRealtime(3);
        Check("restore test saves removed", SaveFiles().OrderBy(x => x).SequenceEqual(before.Except(own).OrderBy(x => x)));
        Directory.Delete(folder, true);
    }

    private IEnumerator TestWeatherReload()
    {
        yield return LoadSave(testSave);
        yield return new WaitForSecondsRealtime(5);
        yield return Settle(null);
        var weather = Module<Pathea.WeatherNs.WeatherModule>.Self;
        Log("Before staying up, can save: " + Module<Save>.Self.CanSave() + " " + Module<Save>.Self.GetLockedInfo());
        // The first days of the story have fixed weather, so this goes on to a
        // day that has none.
        F("stayup").SetOn(true);
        for (int h = 0; h < 24 * 14 && (weather.GetFixedWeather(Game.Time.CurrentLogicDate) != Pathea.WeatherNs.Weather.Max || Game.Time.CurrentTime.Hour != 9); h++)
        {
            Game.Time.JumpTime(GameTimeSpan.FromHours(1));
            yield return null;
        }
        F("stayup").SetOn(false);
        yield return new WaitForSecondsRealtime(2);
        yield return Settle(null);
        var day = Game.Time.CurrentLogicDate;
        Log($"{day.Month}/{day.Day}, can save: {Module<Save>.Self.CanSave()} {Module<Save>.Self.GetLockedInfo()}");
        var pick = weather.CurWeather == Pathea.WeatherNs.Weather.Rain ? Pathea.WeatherNs.Weather.HotDay : Pathea.WeatherNs.Weather.Rain;
        string said = F("weather").Pick((int)pick);
        var festival = Enumerable.Range(1, 111).Select(d => day.AddDays(d)).Where(d => weather.GetFixedWeather(d) != Pathea.WeatherNs.Weather.Max).ToList();
        var fixedBefore = festival.Select(weather.GetWeatherAtTime).ToList();
        var made = new List<string>();
        yield return SaveNew(made);
        if (made.Count == 0) { Check("saving works after staying up", false, "see the line above"); yield break; }
        yield return LoadSave(made[0]);
        yield return new WaitForSecondsRealtime(5);
        var now = Game.Time.CurrentLogicDate;
        Check("chosen weather survives a reload", weather.CurWeather == pick && weather.GetWeatherAtTime(now) == pick && now.Month == day.Month && now.Day == day.Day, said + " Loaded: " + weather.CurWeather);
        Check("days with weather of their own keep it", festival.Count > 0 && festival.Select(weather.GetWeatherAtTime).SequenceEqual(fixedBefore), festival.Count + " days in a year");
        Module<ArchiveMgr>.Self.Delete(made[0]);
        yield return new WaitForSecondsRealtime(3);
        Check("weather test save removed", !SaveFiles().Contains(made[0]));
    }

    // Saves with everything the mod can leave in a save, takes every patch out
    // and loads it, which is what happens after the plugin folder is deleted.
    // Nothing works after this, so it runs last.
    private IEnumerator TestRemoval()
    {
        // The test before this one ends asleep, where the game does not save.
        yield return LoadSave(testSave);
        yield return new WaitForSecondsRealtime(5);
        yield return Settle(null);
        var weather = Module<Pathea.WeatherNs.WeatherModule>.Self;
        F("maxhp").Run(); F("gols").Run(); F("level").Run(); F("points").Run();
        var slots = AddTestSlots();
        var friend = People.List("All", "").First(p => Module<SocialModule>.Self.CanAddFavor(p.Id) && p.Favor < 500);
        People.AddFavor(friend, 33);
        string State() => $"health {Game.Actor.GetAttr(ActorAttrType.HpMax)}, level {Game.Actor.GetLevel()}, {Game.Bag.Gold} gols, {friend.Name} {People.List("All", "").First(p => p.Id == friend.Id).Favor}, weather {weather.CurWeather}, date {Game.Time.CurrentTime.Month}/{Game.Time.CurrentTime.Day}, backpack {Game.Bag.storage.SlotCount}";
        string saved = State();
        var made = new List<string>();
        yield return SaveNew(made);
        Plugin.Harmony.UnpatchSelf();
        int left = Harmony.GetAllPatchedMethods().Count(m => Harmony.GetPatchInfo(m).Owners.Contains(Plugin.Guid));
        yield return LoadSave(made[0]);
        yield return new WaitForSecondsRealtime(8);
        Check("a save loads whole without the mod", left == 0 && State() == saved, $"{left} patches left, saved: {saved}; loaded: {State()}");
        CheckTestSlots(slots);
        Module<ArchiveMgr>.Self.Delete(made[0]);
        yield return new WaitForSecondsRealtime(3);
        Check("removal test save removed", !SaveFiles().Contains(made[0]));
    }

    private IEnumerator SaveNew(List<string> made)
    {
        var before = SaveFiles();
        var me = Module<SummaryModule>.Self.GetCurPlayerSummary();
        // The story blocks saving during some scenes.
        for (float t = Time.realtimeSinceStartup; !Module<Save>.Self.CanSave() && Time.realtimeSinceStartup - t < 30f;) yield return null;
        if (!Module<Save>.Self.CanSave()) { Log("The game does not save now: " + Module<Save>.Self.GetLockedInfo()); yield break; }
        Module<Save>.Self.RequestManual(Enumerable.Range(0, me.ManualCount).First(i => me.Get(i, true) == null), false);
        yield return WaitSaved();
        made.Add(SaveFiles().Except(before).Single());
    }

    private static List<string> SaveFiles() =>
        Directory.GetFiles(ProjectPath.Archive, "*.save", SearchOption.AllDirectories).Select(Path.GetFileName).ToList();

    private static List<string> BackupFolders() =>
        Directory.Exists(SaveBackup.Folder) ? Directory.GetDirectories(SaveBackup.Folder).OrderBy(d => d).ToList() : new List<string>();

    private static List<string> HashSaves(string root)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        return Directory.GetFiles(root, "*.save", SearchOption.AllDirectories)
            .Select(f => Path.GetFileName(f) + " " + BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(f)))).OrderBy(x => x).ToList();
    }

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
        F("gols").Amount = 12345;
        F("gols").Run();
        F("gols").Amount = 10000;
        Check("add an amount of your own", Game.Bag.Gold - gold0 == 22345, "12,345 gols");
        Game.Bag.ChangeGold(gold0 - Game.Bag.Gold);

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
        yield return new WaitForSecondsRealtime(3.5f);
        float healed = a.GetAttr(ActorRunTimeAttrType.Hp);
        F("regen").SetOn(false);
        Check("regen heals about 1% a second", healed > max * 0.515f && healed < max * 0.56f, $"{max * 0.5f:0} -> {healed:0} of {max:0}");

        F("fall").SetOn(true);
        yield return null; yield return null;
        // The game holds this lock too, for 10 seconds after a load among others.
        var holders = a.motorCmpt.fallInjuryLock.list;
        bool locked = holders.Contains(PlayerFeatures.FallLock);
        F("fall").SetOn(false);
        Check("no fall damage locks and unlocks", locked && !holders.Contains(PlayerFeatures.FallLock), holders.Count + " held by the game");

        foreach (var (id, attr, add) in new[] { ("maxhp", ActorAttrType.HpMax, 50f), ("maxsp", ActorAttrType.SpMax, 20f), ("maxcp", ActorAttrType.CpMax, 10f), ("attack", ActorAttrType.Att_u, 5f), ("defence", ActorAttrType.Def, 5f) })
        {
            float was = a.GetAttr(attr);
            string msg = F(id).Run();
            Check("permanent " + attr, a.GetAttr(attr) >= was + add - 0.5f, $"{was} -> {a.GetAttr(attr)} :: {msg}");
        }

        int level = a.GetLevel();
        string up = F("level").Run();
        Check("level up", a.GetLevel() == level + 1, $"{level} -> {a.GetLevel()} :: {up}");
        F("level").Amount = 5;
        up = F("level").Run();
        F("level").Amount = 1;
        Check("five levels", a.GetLevel() == level + 6, $"{level + 1} -> {a.GetLevel()} :: {up}");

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

    private bool moved;

    // Real ground covered, because the game has one speed for the animation and
    // another for the movement.
    private IEnumerator TestMove()
    {
        if (moved) yield break;
        var p = Game.Player;
        var start = p.GamePos;
        const float Clear = 20f;
        bool Open(Vector3 d) => !Physics.CapsuleCast(start + Vector3.up * 0.7f, start + Vector3.up * 1.5f, 0.4f, d, Clear, ~0, QueryTriggerInteraction.Ignore)
            && Enumerable.Range(1, 10).All(i => Physics.Raycast(start + d * (Clear / 10 * i) + Vector3.up * 1.5f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore));
        var ways = Enumerable.Range(0, 24).Select(i => Quaternion.Euler(0, i * 15, 0) * Vector3.forward).Where(Open).ToList();
        if (ways.Count == 0) { Log("No 20 m of open ground here."); yield break; }

        var locker = new Locker();
        p.moveInputLock.Add(locker);
        var speed = new float[3];
        for (int i = 0; i < 3; i++)
        {
            F("speed").SetValue(i == 1 ? 2f : 1f);
            p.GamePos = start;
            yield return new WaitForSecondsRealtime(0.5f);
            float t = Time.time, t0 = 0;
            Vector3 from = start;
            while (Time.time - t < 1.2f)
            {
                var d = Quaternion.Euler(0, -p.cameraTrans.eulerAngles.y, 0) * ways[0];
                p.UpdateMoveState(new Vector2(d.x, d.z));
                if (t0 == 0 && Time.time - t > 0.7f) { t0 = Time.time; from = p.GamePos; }
                yield return null;
            }
            speed[i] = Vector3.Distance(Flat(from), Flat(p.GamePos)) / (Time.time - t0);
            p.UpdateMoveState(Vector2.zero);
        }
        p.moveInputLock.Remove(locker);
        p.GamePos = start;
        yield return new WaitForSecondsRealtime(0.5f);
        moved = true;
        Check("running really is 2x as fast", speed[0] > 1f && speed[1] > speed[0] * 1.7f && Mathf.Abs(speed[2] - speed[0]) < speed[0] * 0.2f, $"1x {speed[0]:0.0} m/s, 2x {speed[1]:0.0} m/s, back to {speed[2]:0.0} m/s");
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
            yield return new WaitForSecondsRealtime(0.5f);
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
                yield return new WaitForSecondsRealtime(0.5f);
                while (p.GamePos.y > ground.y + 0.5f && Time.time - t < 15f) yield return null;
                yield return new WaitForSecondsRealtime(1f);
                lost[i] = hp - a.GetAttr(ActorRunTimeAttrType.Hp);
                p.GamePos = ground;
                yield return new WaitForSecondsRealtime(1f);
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
            bool left = false;
            F("fuel").SetOn(true);
            Singleton<ChoiceTipModule>.Instance.StartChoiceTip(TextMgr.GetStr(1609), () => { }, () => left = true);
            F("fuel").SetOn(false);
            Check("no fuel prompt when leaving a machine", left);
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

        Step(() => TestCosts(supports));
        Step(TestCrops);
        Step(TestTokens);
        yield return Guard(TestCommissions());

        var recipe = Module<SyntheticModule>.Self.Configs.First(r => r.rawMaterials.Any(m => m.y > 1));
        int Need() => recipe.Materials.Max(m => m.y);
        int n0 = Need(); F("minmat").SetOn(true); int n1 = Need(); F("minmat").SetOn(false); int n2 = Need();
        Check("one of each ingredient", n0 > 1 && n1 == 1 && n2 == n0, $"{Game.ItemName(recipe.itemId)}: {n0}, on {n1}, off {n2}");

        F("asm").SetOn(true); bool free = CreationBuilder.isFreeAssembly; F("asm").SetOn(false);
        Check("free assembly flag", free && !CreationBuilder.isFreeAssembly);

        var bp = Module<BluePrintModule>.Self;
        var locked = Module<SyntheticModule>.Self.Configs.FirstOrDefault(r => bp.Configs.Exists(r.itemId) && !bp.IsUnlocked(r.itemId));
        string hidden = locked == null ? "" : ItemSources.Made(locked.itemId).First();
        string b = F("blueprints").Run();
        Check("blueprints unlocked", bp.Configs.All(x => bp.IsUnlocked(x.id)), $"{b} {bp.GetUnlockCount()} in total, {bp.Configs.Count()} in the table");
        if (locked == null) Log("Every recipe is already unlocked; the hidden recipe check is left out.");
        else
        {
            string shown = ItemSources.Made(locked.itemId).First();
            Check("sources hide a recipe until it is unlocked", hidden.EndsWith(ItemSources.NoRecipe) && shown.Contains(Game.ItemName(locked.Materials[0].x)), $"{Game.ItemName(locked.itemId)}: \"{hidden}\", then \"{shown}\"");
        }
        var ck = Module<CookingModule>.Self;
        string rmsg = F("recipes").Run();
        Check("recipes unlocked", ck.FormulaConfigs.Where(x => x.isActive && ck.GetCookingConfigByFormula(x.id) != null).All(x => ck.IsCookingFormulaUnlock(x.id)), rmsg);
        yield return null;
    }

    private IEnumerator TestStorage()
    {
        if (!Storages.All().Any(x => x.Unit is StorageUnit)) Log("Placed a test box: " + Place(StorageType.StorageBox));
        yield return null;
        var all = Storages.All();
        Log("Storages: " + all.Count + " :: " + string.Join("; ", all.Select(x => x.Name + " (" + x.Where + (x.Unit is CabinetUnit ? ", cabinet" : "") + ")")));
        var copper = ItemCatalog.All.First(e => e.Name == "Copper Bars");
        var box = all.FirstOrDefault(x => x.Unit is StorageUnit);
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
    private static string Place(StorageType type)
    {
        var cfg = Module<StorageConfigMgr>.Self.cfgs.FirstOrDefault(c => c.storageType == type && (c.isPlayerStorage || type == StorageType.FishFarming) && Module<UnitConfigModule>.Self.GetConfig(c.id) != null);
        if (cfg == null) return "the game has none for the player";
        // The areas that have something in them first, then the floors of the house.
        var regions = Unit.allTypeUnits.Where(u => u.InRegion != null).OrderBy(u => u is MachineUnit ? 0 : 1).Select(u => u.InRegion)
            .Concat(Unit<HomeCombineUnit>.unitList.Where(u => u?.RegionContainer?.ItemOnFloorRegion != null).Select(u => (Region)u.RegionContainer.ItemOnFloorRegion)).Distinct().ToList();
        var allowed = Module<UnitConfigModule>.Self.GetConfig(cfg.id);
        foreach (var region in regions.Where(r => allowed.ContainsRegionType(r.RegionType)))
        {
            var units = Unit.allTypeUnits.Where(u => u.InRegion == region).ToList();
            var at = units.Count > 0 ? units[0].area[0] : new CellIndex(0, 0);
            for (int r = 1; r < 25; r++)
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        var cell = new CellIndex(at.x + dx, at.y + dy);
                        if (!region.IsValidCell(cell)) continue;
                        var item = Module<ItemInstance.Module>.Self.Create(cfg.id, 1, GradeType.Grade_0, gradeClamp: true);
                        var info = new ItemPutInfo { cellIndex = cell };
                        if (region.PutDownUnit(info, item)) return Game.ItemName(cfg.id) + " in " + region.Scene;
                        // A fish tank is too big for the ground this early save has
                        // unlocked, so that one may stand on locked ground.
                        if (type != StorageType.FishFarming) continue;
                        var unit = new ItemInstanceUnitDataProvider(item);
                        var area = unit.GetArea(info, region);
                        if (area == null || region.HasUnit(area) || Enumerable.Range(0, area.Length).Any(i => !region.IsValidCell(area[i]))) continue;
                        region.PutDownOperation(info, unit, false);
                        return Game.ItemName(cfg.id) + " in " + region.Scene + " on locked ground";
                    }
        }
        return "no free cell. It can stand in " + string.Join(", ", Enum.GetValues(typeof(HomeRegionType)).Cast<HomeRegionType>().Where(allowed.ContainsRegionType)) + "; areas here: " + string.Join(", ", regions.Select(r => r.RegionType).Distinct());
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
        yield return new WaitForSecondsRealtime(2);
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

        var lost = Features.All.Where(f => !Ui.Menu.Sections.Contains(f.Section)).Select(f => f.Id).ToList();
        Check("every setting is in a section the menu shows", lost.Count == 0, string.Join(", ", lost));
        foreach (var sec in Ui.Menu.Sections)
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

        host.Menu.Search("gain levels");
        yield return null; yield return null;
        int level = Game.Actor.GetLevel();
        var backups = BackupFolders();
        Ui.Menu.BackupOffered.Clear();
        Click(Named("Level up"));
        yield return null; yield return null;
        bool asked = Named("Cancel") != null, covered1 = !Click(Named("Level up"));
        yield return Shot("backup-prompt");
        Click(Named("Cancel"));
        yield return null; yield return null;
        Check("first write asks, and Cancel changes nothing", asked && covered1 && Named("Cancel") == null && !Ui.Menu.OfferedHere && Game.Actor.GetLevel() == level && BackupFolders().SequenceEqual(backups));

        Click(Named("Level up"));
        yield return null; yield return null;
        Click(Named("Back up and continue"));
        yield return null; yield return null;
        var added = BackupFolders().Except(backups).ToList();
        Check("back up and continue does both", added.Count == 1 && HashSaves(added[0]).SequenceEqual(HashSaves(ProjectPath.Archive)) && Game.Actor.GetLevel() == level + 1 && Named("Cancel") == null, added.Count + " backups, level " + level + " -> " + Game.Actor.GetLevel());
        foreach (string d in added) Directory.Delete(d, true);

        // Another character, for this frame only.
        var summary = Module<SummaryModule>.Self;
        var self = summary.curPlayerIdentity;
        summary.curPlayerIdentity = new PlayerIdentity(Guid.NewGuid(), DateTime.Now);
        bool other = Ui.Menu.OfferedHere;
        summary.curPlayerIdentity = self;
        Check("another character is asked again", !other && Ui.Menu.OfferedHere);

        Ui.Menu.BackupOffered.Clear();
        level = Game.Actor.GetLevel();
        Click(Named("Level up"));
        yield return null; yield return null;
        Click(Named("Continue without backup"));
        yield return null; yield return null;
        Check("continue without makes no backup", Game.Actor.GetLevel() == level + 1 && BackupFolders().SequenceEqual(backups), "level " + level + " -> " + Game.Actor.GetLevel());

        level = Game.Actor.GetLevel();
        Click(Named("Level up"));
        bool armed = Named("Confirm") != null && Game.Actor.GetLevel() == level;
        Click(Named("Confirm"));
        Check("second click before a level up", armed && Game.Actor.GetLevel() == level + 1, "level " + level + " -> " + Game.Actor.GetLevel());
        host.Menu.Search("");
        yield return null; yield return null;

        Click(Named("Settings"));
        yield return null; yield return null;
        bool keep = Features.Remembered;
        var keepSwitch = menu.GetComponentsInChildren<Switch>().First();
        Click(keepSwitch); bool flipped = Features.Remembered != keep;
        Click(keepSwitch);
        Check("settings switch", flipped && Features.Remembered == keep);
        var size = menu.GetComponentsInChildren<Slider>().First();
        var frame = (RectTransform)menu.Find("Window");
        float scale = Plugin.MenuScale.Value;
        var area = (RectTransform)size.transform;
        var drag = new PointerEventData(es) { button = PointerEventData.InputButton.Left };
        void DragTo(float part)
        {
            drag.position = RectTransformUtility.WorldToScreenPoint(null, area.TransformPoint(new Vector3(Mathf.Lerp(area.rect.xMin, area.rect.xMax, part), area.rect.center.y)));
        }
        DragTo(0.5f);
        ExecuteEvents.Execute(size.gameObject, drag, ExecuteEvents.pointerDownHandler);
        DragTo(0.75f);
        ExecuteEvents.Execute(size.gameObject, drag, ExecuteEvents.dragHandler);
        yield return null;
        float picked = Plugin.MenuScale.Value;
        bool still = frame.localScale.x == scale && picked > scale;
        ExecuteEvents.Execute(size.gameObject, drag, ExecuteEvents.pointerUpHandler);
        Check("menu scale waits for the mouse to let go", still && frame.localScale.x == picked, $"{scale:0.0} -> {picked:0.0}, window {frame.localScale.x:0.0}");
        Plugin.MenuScale.Value = scale;
        frame.localScale = Vector3.one * scale;
        // Opening the folder is left to a hand test: Explorer would take the
        // front from the game and the key checks would be skipped.
        Check("settings shows the versions", Regex.IsMatch(Ui.Menu.Versions, @"^Game V\d+(\.\w+)+ \(Epic\), Workbench \d+\.\d+\.\d+, BepInEx 5\.\d+\.\d+\.\d+$")
            && menu.GetComponentsInChildren<TextMeshProUGUI>().Any(t => t.text == Ui.Menu.Versions) && Named("Open log folder") != null
            && File.Exists(Path.Combine(Paths.BepInExRootPath, "LogOutput.log")), Ui.Menu.Versions);
        menu.GetComponentsInChildren<ScrollRect>().First().verticalNormalizedPosition = 0;
        yield return Shot("settings-bottom");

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
        Click(Named("Add favour"));
        yield return null;
        Check("raising favour keeps the list in place", Mathf.Abs(scroll.content.anchoredPosition.y - 300) < 1f, far.Name + " " + far.Favor);
        Click(Named("Close"));
        Check("clicking Close", !host.Menu.Open);
    }

    // Moves one person's birthday to today and tomorrow and compares with the game's own check.
    private IEnumerator TestBirthdays()
    {
        var list = People.List("Birthdays", "");
        var npcs = Module<Pathea.NpcNs.NpcMgr>.Self;
        var wrong = list.Where(p => !npcs.IsBirthDay(p.Id, Game.Time.CurrentTime.AddDays(p.DaysToBirthday))).Select(p => p.Name).ToList();
        Check("birthday list matches the game's calendar", list.Count > 10 && wrong.Count == 0, string.Join("; ", list.Take(5).Select(p => $"{p.Name} {p.Birthday} in {p.DaysToBirthday}")) + (wrong.Count > 0 ? " :: wrong: " + string.Join(", ", wrong) : ""));

        var who = list.Last();
        var real = who.Npc.birthTime;
        who.Npc.birthTime = Game.Time.CurrentTime;
        bool today = npcs.IsBirthDay(who.Id) && PeopleFeatures.BirthdayTips().Contains(who.Name + "'s birthday is today.");
        F("birthdays").SetOn(true);
        yield return new WaitForSecondsRealtime(1);
        yield return Shot("birthday-tip");
        F("birthdays").SetOn(false);
        who.Npc.birthTime = Game.Time.CurrentTime.AddDays(1);
        bool tomorrow = PeopleFeatures.BirthdayTips().Contains(who.Name + "'s birthday is tomorrow.");
        who.Npc.birthTime = real;
        Check("birthday reminder names the person", today && tomorrow, $"today {today}, tomorrow {tomorrow}, look at the screenshot for the tip");
    }

    // Puts each kind of lock on a real door and walks the player's collider into it.
    private IEnumerator TestDoors()
    {
        yield return GoOutside();
        var now = Game.Time.CurrentTime.TimeOfDay;
        var shut = new BeginEndTime(new GameTimeSpan((now.Hours + 2) % 24, 0, 0), new GameTimeSpan((now.Hours + 3) % 24, 0, 0));
        var body = UnityEngine.Object.FindObjectsOfType<ActorViewModel>().First(v => v.actor == Game.Actor).GetComponent<Collider>();
        var door = UnityEngine.Object.FindObjectsOfType<AutoDoor>().FirstOrDefault(d => d.ComeInSide != null && d.guardNpcId.Count == 0 && d.IsClose());
        if (door == null) Check("doors open with the switch", false, "no closed door in " + Game.Scene);
        else
        {
            var pos = Game.PlayerPos;
            var (condition, level) = (door.condition, door.guardNpcFavorRelationship);
            bool Opens()
            {
                Game.PlayerPos = door.ComeInSide.position;
                door.TryOpenDoor(body);
                bool open = !door.IsClose();
                door.OnTriggerExit(body);
                return open;
            }
            var stranger = People.List("All", "").Last();
            void Lock(string kind)
            {
                door.guardNpcId.Clear();
                door.condition = null;
                if (kind == "favour") { door.guardNpcId.Add(stranger.Id); door.guardNpcFavorRelationship = SocialLevel.LoverDeepest; }
                if (kind == "hours") door.condition = new AutoDoorCondition_DayTime(new Vector2Int(shut.beginTime.Hours, 0), new Vector2Int(shut.endTime.Hours, 0));
                if (kind == "story") door.condition = new AutoDoorCondition_GlobalTag("workbench-test-no-such-tag");
            }
            foreach (string kind in new[] { "none", "favour", "hours", "story" })
            {
                Lock(kind);
                bool off = Opens();
                F("doors").SetOn(true);
                bool on = Opens();
                F("doors").SetOn(false);
                Check("door lock: " + kind, off == (kind == "none") && on == (kind != "story"), $"{door.name}: opens without the switch {off}, with it {on}");
            }
            (door.condition, door.guardNpcFavorRelationship) = (condition, level);
            door.guardNpcId.Clear();
            Game.PlayerPos = pos;
        }

        var store = Module<Pathea.StoreNs.StoreModule>.Self.GetAllStore().First();
        var hours = store.data.openTime;
        store.data.openTime = new Pathea.TimeNs.TimeGuardSegment[0];
        bool closed = !store.IsOpen();
        F("doors").SetOn(true);
        bool counter = store.IsOpen();
        F("doors").SetOn(false);
        store.data.openTime = hours;
        Check("a closed shop counter serves", closed && counter);

        var home = new Spot { Scene = Game.Scene, Pos = Game.PlayerPos, Label = "test start", Exact = true };
        var infos = Module<Pathea.SceneInfoNs.SceneInfoMgr>.Self;
        var entrance = UnityEngine.Object.FindObjectsOfType<Portal>().FirstOrDefault(p =>
            infos.GetInfoByName<Pathea.SceneInfoNs.SceneExtranceInst>(p.curExtranceName) is var e && e != null && e.exitArea.scene != Game.Scene && !Game.IsRuin(e.exitArea.scene));
        if (entrance == null) { Check("a closed entrance lets you in", false, "no entrance in " + Game.Scene); yield break; }
        var to = infos.GetInfoByName<Pathea.SceneInfoNs.SceneExtranceInst>(entrance.curExtranceName).exitArea.scene;
        var area = Module<ScenarioModule>.Self.GetSceneConfig(to);
        var real = area.openTime;
        area.openTime = shut;
        entrance.ChangeScene();
        yield return new WaitForSecondsRealtime(3);
        bool refused = Game.Scene == home.Scene && !Game.Loading;
        F("doors").SetOn(true);
        entrance.ChangeScene();
        bool restored = area.openTime.beginTime == shut.beginTime && area.openTime.endTime == shut.endTime;
        for (float t = 0; t < 40 && (Game.Scene != to || Game.Blocked != null); t += Time.unscaledDeltaTime) yield return null;
        F("doors").SetOn(false);
        area.openTime = real;
        Check("a closed entrance lets you in", refused && restored && Game.Scene == to, $"to {to}: refused {refused}, then in {Game.Scene}, hours put back {restored}");
        Travel.Go(home, out _);
        for (float t = 0; t < 40 && (Game.Scene != home.Scene || Game.Blocked != null); t += Time.unscaledDeltaTime) yield return null;
    }

    // A date with one person while a partner stands next to it. The date is built
    // by hand, without its scenes; the check and the partner are the game's own.
    private IEnumerator TestJealousy()
    {
        var social = Module<SocialModule>.Self;
        var two = People.List("Can romance", "").Where(p => !p.Away && !social.IsLover(p.Id)).Take(2).ToList();
        if (two.Count < 2) { Check("no jealousy", false, "needs two people who can be romanced"); yield break; }
        Person partner = two[0], other = two[1];
        People.Summon(partner);
        yield return new WaitForSecondsRealtime(2);
        People.Summon(other);
        yield return new WaitForSecondsRealtime(2);
        social.mMarriageData.AddLover(partner.Id, 0);
        var date = (Pathea.SocialNs.EngagementNs.Engagement)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Pathea.SocialNs.EngagementNs.Engagement));
        (date.mDate, date.mNpcId, date.mNpc, date.mTarget, date.mState) = (true, other.Id, other.Npc, Game.Actor, Pathea.SocialNs.EngagementNs.EGState.Event);
        bool off = date.CanJealous(partner.Id);
        F("jealousy").SetOn(true);
        bool on = date.CanJealous(partner.Id);
        F("jealousy").SetOn(false);
        bool again = date.CanJealous(partner.Id);
        social.mMarriageData.RemoveLover(partner.Id);
        Check("no jealousy", off && !on && again, $"{partner.Name} sees a date with {other.Name}: {off}, with the switch {on}, after it {again}");
        Travel.Back();
        Travel.Back();
    }

    // Plays whole games through the module behind the card table.
    private IEnumerator TestCritters()
    {
        var game = Module<Pathea.AnimalCardFight.AnimalCardFightModule>.Self;
        var social = Module<SocialModule>.Self;
        var who = People.List("All", "").Where(p => !p.Away && social.CanAddFavor(p.Id) && Pathea.AnimalCardFight.AnimalCardFightDialog.Get(p.Id) != null && game.CanAnimalCardFightInteractEnable(p.Id)).OrderBy(p => p.Favor).First();
        var cards = new Pathea.AnimalCardFight.IAnimalCard[] { new Pathea.AnimalCardFight.MiceCard(), new Pathea.AnimalCardFight.CatsCard(), new Pathea.AnimalCardFight.WolvesCard(), new Pathea.AnimalCardFight.ElephantsCard() };
        F("critters").SetOn(true);
        int before = who.Favor;
        game.BeginGame(who.Id);
        yield return new WaitForSecondsRealtime(1);
        foreach (var card in cards) game.CompareAnimalCard(card);
        string score = game.PlayerScore + " to " + game.NPCScore;
        bool won = game.PlayerScore == 4 && game.NPCScore == 0 && game.Flag == Pathea.AnimalCardFight.SettlementType.perfectwin;
        game.EndGame();
        yield return new WaitForSecondsRealtime(1);
        Check("critters: every round won and paid", won && who.Favor > before, $"{score} against {who.Name}, favour {before} to {who.Favor}");
        F("critters").SetOn(false);
        // Chance decides again: 40 rounds in a row won would be one in 10 to the 20th.
        int wins = 0;
        for (int i = 0; i < 40; i++)
        {
            game.animalCardSystem.ResetAnimalCardSystem();
            if (game.animalCardSystem.CompareAnimalCard(cards[i % 4], out _) == 1) wins++;
        }
        Check("critters: normal with the switch off", wins < 40, wins + " of 40 rounds won");
        CloseTalk();
        yield return new WaitForSecondsRealtime(1);
    }

    // Runs each kind of tank for ten minutes at the normal and at half the cost.
    private void TestCosts(List<MachineSupport> supports)
    {
        foreach (var (type, id) in new[] { (MachineSupportType.Fuel, "fuelcost"), (MachineSupportType.Water, "watercost"), (MachineSupportType.Manure, "manurecost") })
        {
            var tank = supports.FirstOrDefault(s => s.SupportType == type && s.MaximumValue > 0f);
            bool built = tank == null;
            if (built)
            {
                // Not part of any machine, so nothing in the save sees it.
                var modules = Module<MachineModule>.Self;
                var parts = modules.machines[0].Attribute;
                tank = type == MachineSupportType.Water ? new MachineWaterSupport(parts, 1f, 100f)
                    : (MachineSupport)new MachineManureSupport(modules.typeOfConfigs.Values.SelectMany(c => c).First(c => c.maxManure > 0), parts);
                if (type == MachineSupportType.Manure) tank.SetPerMinuteCost(1f);
            }
            float original = tank.CurrentValue;
            bool shared = tank.CanCostGlobal;
            tank.CanCostGlobal = false;
            float Used()
            {
                tank.Add(tank.MaximumValue);
                float full = tank.CurrentValue;
                tank.Update(10f);
                return full - tank.CurrentValue;
            }
            float Lasts()
            {
                tank.Add(-tank.CurrentValue);
                tank.Add(tank.PerMinuteCost * 4f);
                return tank.GetSupportMinutes(100f);
            }
            float used = Used(), lasts = Lasts();
            F(id).SetValue(0.5f);
            float usedHalf = Used(), lastsHalf = Lasts();
            F(id).SetValue(1f);
            float usedAfter = Used();
            tank.Add(-tank.CurrentValue);
            tank.Add(original);
            tank.CanCostGlobal = shared;
            bool Near(float a, float b) => Mathf.Abs(a - b) < 0.02f * Mathf.Max(1f, b);
            Check("half the cost: " + type + (built ? " (a tank built for the test)" : ""), used > 0f && Near(usedHalf * 2f, used) && Near(lastsHalf, lasts * 2f) && Near(usedAfter, used), $"10 minutes use {used:0.00}, at half {usedHalf:0.00}, after {usedAfter:0.00}; the same tank lasts {lasts:0.0}, then {lastsHalf:0.0} minutes");
        }
    }

    // Has the mahjong table pay out its prize for losing, then spends tokens.
    private void TestTokens()
    {
        const int id = ItemInstanceConstant.MiniGameMoneyId;
        var bag = Game.Bag;
        var chance = Module<MiniGameModule>.Self.randomGains;
        var extras = chance.ToList();
        chance.Clear(); // random bonus tokens from perks would blur the count
        int start = bag.GetCurrency(id);
        int Paid()
        {
            int had = bag.GetCurrency(id);
            Module<Pathea.Mahjong.MahjongModule>.Self.AddNoGainScoreRewardToPlayer();
            return bag.GetCurrency(id) - had;
        }
        int plain = Paid();
        F("tokens").SetValue(5f);
        int more = Paid(), before = bag.GetCurrency(id);
        bag.ChangeCurrency(id, -1);
        int spent = before - bag.GetCurrency(id);
        F("tokens").SetValue(1f);
        int after = Paid();
        chance.AddRange(extras);
        bag.ChangeCurrency(id, start - bag.GetCurrency(id));
        Check("Game Center tokens 5x", plain > 0 && more == plain * 5 && after == plain && spent == 1, $"mahjong pays {plain}, at 5x {more}, after {after}; a price of 1 takes {spent}");
    }

    // Accepts commissions through the game's own call until it refuses, then
    // with the higher limit, then hands one in.
    private IEnumerator TestCommissions()
    {
        var missions = Module<MissionManager>.Self;
        var orders = Module<OrderMissionManager>.Self;
        var guild = Module<Pathea.GuildRanking.GuildRankingManager>.Self.GetPlayerWorkshop();
        int counted = orders.TodayReceivedCount;
        var taken = new List<Mission>();
        bool Take()
        {
            for (int tries = 0; tries < 8; tries++)
            {
                var m = WorkFeatures.OpenOrders().FirstOrDefault();
                if (m == null) { F("board").Run(); continue; }
                var seat = Module<SceneItemManager>.Self.GetMissionBoard(1).allBoardItemSeat.First(s => s.missionId == m.MissionId);
                if (!missions.StartMission(m.MissionId, seat.chooseIndex, _ => { })) return false;
                Module<SceneItemManager>.Self.RemoveMissionFromMissionBoard(m);
                taken.Add(m);
                return true;
            }
            throw new InvalidOperationException("The board stayed empty after 8 refreshes.");
        }

        var first = WorkFeatures.OpenOrders().Select(m => m.MissionId).ToList();
        string msg = F("board").Run();
        if (msg.StartsWith("The ")) { Log("Commissions not tested: " + msg); yield break; }
        var second = WorkFeatures.OpenOrders();
        if (second.Count == 0) { msg = F("board").Run(); second = WorkFeatures.OpenOrders(); }
        Check("board refresh puts up new commissions", second.Count > 0 && first.All(id => missions.GetActivedMission(id) == null || second.Any(m => m.MissionId == id)), $"{first.Count} before. {msg}");

        while (taken.Count < 20 && Take()) { }
        int limit = taken.Count;
        F("orders").SetValue(3f);
        int extra = 0;
        while (extra < 10 && Take()) extra++;
        F("orders").SetValue(0f);
        Check("more commissions at once", limit < 20 && extra == 3 && !Take(), $"{limit} accepted at the normal limit, {extra} more at +3, refused again after");

        F("board").Run();
        orders.OnDayBegin();
        Check("accepted commissions survive a refresh and a new day", taken.All(m => missions.GetRunningMission(m.MissionId) != null), $"{taken.Count(m => missions.GetRunningMission(m.MissionId) != null)} of {taken.Count} still running");

        var job = Quests.Running().First(q => q.Id == taken[0].MissionId);
        string skipped = "Everything was already in the bag.";
        if (Quests.Plan(job.Mission).Can) yield return Quests.Skip(job, m => skipped = m);
        yield return null;
        bool ready = job.Step.canSubmit;
        int gold = Game.Bag.Gold, done = missions.GetOrderFinishCountRecent(1);
        int points = guild.yearValue;
        bool ended = ready && missions.SubmitMission(job.Id);
        yield return new WaitForSecondsRealtime(1);
        Check("a skipped commission pays and counts for the guild", ended && Game.Bag.Gold > gold && guild.yearValue > points && missions.GetOrderFinishCountRecent(1) == done + 1, $"{skipped} Ready {ready}, gold {gold} -> {Game.Bag.Gold}, workshop points {points} -> {guild.yearValue}, finished {done} -> {missions.GetOrderFinishCountRecent(1)}");

        foreach (var m in taken.Where(m => missions.GetRunningMission(m.MissionId) != null)) missions.CloseMission(m);
        orders.TodayReceivedCount = counted;
    }

    // A real seed in the game's own growth call, outside any planting box.
    private void TestCrops()
    {
        var entry = ItemCatalog.All.First(e => Module<Pathea.Plants.PlantConfigModule>.Self.GetConfig(e.Id) is var c && c != null && c.totalPoint > 0 && c.GetGrowthRatePerMin() * 100f < c.totalPoint);
        var item = Module<ItemInstance.Module>.Self.Create(entry.Id, 1, GradeType.Grade_0, true);
        (float Grown, float Water, float Food) Grow(float water, float food)
        {
            var plant = new Pathea.Plants.Plant(item, null, 1, 1);
            plant.UpdateGrowth(10f, ref water, ref food);
            return (plant.CurrentPlantGrowValue, water, food);
        }
        float normal = Grow(1000f, 1000f).Grown;
        F("growth").SetValue(5f);
        float fast = Grow(1000f, 1000f).Grown;
        F("growth").SetValue(1f);
        float after = Grow(1000f, 1000f).Grown;
        Check("growth speed 5x", normal > 0f && Mathf.Abs(fast - normal * 5f) < 0.01f * fast && after == normal, $"{entry.Name}, 10 minutes: {normal:0.00}, at 5x {fast:0.00}, after {after:0.00}");
        float dry = Grow(0f, 0f).Grown;
        F("soil").SetOn(true);
        var free = Grow(0f, 0f);
        var kept = Grow(7f, 3f);
        F("soil").SetOn(false);
        Check("crops need no water or fertiliser", dry == 0f && free.Grown == normal && kept.Water == 7f && kept.Food == 3f, $"dry soil {dry:0.00}, with the switch {free.Grown:0.00}, soil 7 and 3 stays {kept.Water} and {kept.Food}");
    }

    // Hands over a real gift through the call behind the gift window's button.
    private IEnumerator TestGiftGuide()
    {
        var gifts = Module<Pathea.SendGiftNs.SendGiftModule>.Self;
        var guide = People.List("All", "").Where(p => !p.Away && People.CannotGift(p) == null && !GiftGuide.StoryRule(p) && Module<SocialModule>.Self.CanAddFavor(p.Id)
                && !Module<SocialModule>.Self.IsEngagementJealous(p.Id) && p.Favor < 50)
            .Select(p => (Person: p, Best: GiftGuide.For(p))).Where(x => x.Best.Count > 0).Take(3).ToList();
        if (guide.Count == 0) { Check("gift guide lists gifts", false); yield break; }
        foreach (var (who, best) in guide)
        {
            var g = best[0];
            Game.GiveItem(g.Item.Id, 1, g.Item.Grades[0]);
            var slot = Game.Bag.storage.Find(i => i.PrototypeId == g.Item.Id && i.Grade == g.Item.Grades[0]).FirstOrDefault();
            if (slot == null) { Check("gift guide matches the game", false, g.Item.Name + " did not reach the backpack"); continue; }
            gifts.curNpc = who.Npc;
            gifts.curItem = slot;
            int before = who.Favor;
            gifts.resultSendFavor = true;
            Pathea.SendGiftNs.SendGiftController.DoSendGift(who.Npc, slot, true, _ => { });
            yield return new WaitForSecondsRealtime(2);
            Check("gift guide matches the game", who.Favor - before == g.Favour, $"{g.Item.Name} to {who.Name}: guide {g.Favour} ({GiftGuide.KindName(g.Kind)}), game {who.Favor - before}");
            gifts.Cancel();
            CloseTalk();
            yield return new WaitForSecondsRealtime(1);
        }
    }

    // Every kind of cabinet, opened from another area and used through the
    // handler behind a click on an item in the game's window.
    private IEnumerator TestCabinets()
    {
        yield return GoOutside();
        var kinds = new (StorageType Type, Type Unit)[] { (StorageType.Cabinet, typeof(CabinetUnit)), (StorageType.PartyTable, typeof(PartyTableUnit)), (StorageType.FishFarming, typeof(FishFarmingUnit)), (StorageType.Equipment, typeof(EquipmentUnit)) };
        StorageEntry Find(Type unit) => Storages.All().FirstOrDefault(s => s.Unit.GetType() == unit);
        foreach (var kind in kinds)
            if (Find(kind.Unit) == null) Log($"Placed a {kind.Type}: {Place(kind.Type)}");
        yield return new WaitForSecondsRealtime(8);

        var stand = Find(typeof(EquipmentUnit));
        if (stand == null || Storages.CannotOpen(stand) != null) Log("NOT TESTED: equipment stand, " + (stand == null ? "none in this save" : Storages.CannotOpen(stand)));
        else
        {
            Storages.Open(stand);
            yield return new WaitForSecondsRealtime(3);
            Check("equipment stand opens in its area", UISystemMgr().CurStateType == Pathea.UISystemV2.UI.StateType.EquipmentCabinet, "state " + UISystemMgr().CurStateType);
            yield return Shot("equipment-stand-open");
            UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming);
            yield return new WaitForSecondsRealtime(2);
        }

        var home = Game.Scene;
        var away = People.List("All", "").First(p => !p.Here && !p.Away && !Game.IsRuin(p.Npc.scene)).Npc.scene;
        People.GoTo(People.List("All", "").First(p => !p.Away && p.Npc.scene == away));
        yield return WaitLoaded(away);
        if (stand != null) Check("equipment stand says why it stays shut", Storages.CannotOpen(stand) != null, Storages.CannotOpen(stand) ?? "it would open");
        foreach (var kind in kinds.Where(k => k.Type != StorageType.Equipment))
        {
            var s = Find(kind.Unit);
            if (s == null || Storages.CannotOpen(s) != null) { Log($"NOT TESTED: {kind.Type}, {(s == null ? "none in this save" : Storages.CannotOpen(s))}"); continue; }
            yield return Guard(TestCabinet(kind.Type, s, away));
        }
        Travel.Back();
        yield return WaitLoaded(home);
    }

    private IEnumerator TestCabinet(StorageType type, StorageEntry s, AdditiveScene here)
    {
        var cabinet = (CabinetUnit)s.Unit;
        var rules = cabinet.limitTagsFoSlot;
        if (type != StorageType.FishFarming)
        {
            cabinet.limitTagsFoSlot = null;
            Check(type + " stays shut without its slot rules", Storages.CannotOpen(s) != null);
            cabinet.limitTagsFoSlot = rules;
        }
        int slot = s.Items.FindFreeSlot();
        if (slot < 0) { Log($"NOT TESTED: {type}, it is full."); yield break; }
        bool Fits(ItemPrototype p) => cabinet.CanAdd(p.itemTag) && (rules == null || rules.Count == 0 || rules[slot].tags.Length == 0 || rules[slot].tags.Any(p.HasItemTag));
        var protos = ItemCatalog.All.Where(e => !e.Quest).Select(e => Module<ItemPrototypeModule>.Self.Get(e.Id)).Where(p => p.itemTag != null).ToList();
        var good = protos.FirstOrDefault(Fits);
        var bad = protos.FirstOrDefault(p => !cabinet.CanAdd(p.itemTag));
        if (good == null) { Check(type + " takes some item", false, "no item matches its rules"); yield break; }

        int BagSlot(int id) => Enumerable.Range(0, Game.Bag.storage.SlotCount).First(i => Game.Bag.storage.GetInfo(i).PrototypeId == id);
        Game.GiveItem(good.id, 1, GradeType.Grade_0);
        if (bad != null) Game.GiveItem(bad.id, 1, GradeType.Grade_0);
        Storages.Open(s);
        // The game loads this window the first time it is opened.
        var opening = AccessTools.Field(typeof(CabinetUnit), "OnOpenCabinet");
        for (float t = 0; t < 30 && !(UISystemMgr().CurStateType == Pathea.UISystemV2.UI.StateType.Cabinet && opening.GetValue(null) != null); t += Time.unscaledDeltaTime) yield return null;
        yield return new WaitForSecondsRealtime(3);
        var opened = (Delegate)opening.GetValue(null);
        if (opened == null) { Check(type + " window opens", false, "state " + UISystemMgr().CurStateType); UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming); yield break; }
        var window = opened.GetInvocationList().Select(d => d.Target).OfType<Pathea.UISystemV2.UIControl.CabinetControl>().Single().PartControl;
        bool shown = UISystemMgr().CurStateType == Pathea.UISystemV2.UI.StateType.Cabinet;
        yield return Shot("cabinet-open-" + type);

        int bag0 = Game.BagCount(good.id), box0 = s.Items.GetItemCount(good.id);
        window.PlayerStorageControl_OnFastInteract(BagSlot(good.id));
        int bag1 = Game.BagCount(good.id), box1 = s.Items.GetItemCount(good.id);
        int at = Enumerable.Range(0, s.Items.SlotCount).FirstOrDefault(i => s.Items.GetInfo(i).PrototypeId == good.id);
        window.StorageBoxControl_OnFastInteract(at);
        int bag2 = Game.BagCount(good.id), box2 = s.Items.GetItemCount(good.id);
        Check(type + " opens from another area and moves an item in and out", shown && s.Unit.GetScene() != here && bag1 == bag0 - 1 && box1 == box0 + 1 && bag2 == bag0 && box2 == box0,
            $"{s.Name} in {s.Unit.GetScene()}, player in {here}, {Game.ItemName(good.id)}: bag {bag0} -> {bag1} -> {bag2}, box {box0} -> {box1} -> {box2}");
        if (bad != null)
        {
            int had = Game.BagCount(bad.id), used = s.Items.FreeCount;
            window.PlayerStorageControl_OnFastInteract(BagSlot(bad.id));
            Check(type + " refuses an item that does not belong", Game.BagCount(bad.id) == had && s.Items.FreeCount == used, Game.ItemName(bad.id));
        }
        UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming);
        yield return new WaitForSecondsRealtime(2);
        Check("free to act after closing " + type, Game.Blocked == null, "state " + UISystemMgr().CurStateType);
    }

    // Last, because these open the game's own windows.
    private IEnumerator TestGameWindows()
    {
        var box = Storages.All().FirstOrDefault(x => x.Unit is StorageUnit);
        if (box != null)
        {
            host.OpenForTest();
            yield return null; yield return null;
            host.CloseThen(() => Storages.Open(box));
            yield return new WaitForSecondsRealtime(3);
            Check("storage window opens from the menu", UISystemMgr().CurStateType.ToString() == "StorageBox" && !host.Menu.Open, "state " + UISystemMgr().CurStateType);
            yield return Shot("storage-open");
            UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming);
            yield return new WaitForSecondsRealtime(2);
            Check("free to act after the window closes", Game.Blocked == null, "state " + UISystemMgr().CurStateType);
        }

        var who = People.List("All", "").First(p => !p.Away && People.CannotGift(p) == null);
        People.Summon(who);
        yield return new WaitForSecondsRealtime(2);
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
        yield return Guard(TestTalkPause());
        CloseTalk();
        yield return new WaitForSecondsRealtime(2);
    }

    private IEnumerator TestCombatExtras()
    {
        yield return GoOutside();
        var guns = Module<Pathea.Gun.GunModule>.Self;
        var make = Module<ItemInstance.Module>.Self;
        var gun = ItemCatalog.All.Select(e => make.Create(e.Id, 1, e.Grades[0], gradeClamp: true)).FirstOrDefault(i => i != null && guns.IsGun(i) && guns.NeedAmmo(i) && guns.GetMagazine(i) > 3);
        if (gun == null) Check("a gun to fire", false, "none in the item list");
        else
        {
            guns.Reload(gun, guns.GetReloadNeed(gun));
            int full = guns.GetLeftAmmo(gun);
            guns.Fire(gun, false);
            int normal = guns.GetLeftAmmo(gun);
            F("ammo").SetOn(true);
            bool fires = guns.Fire(gun, false) && guns.Fire(gun, false);
            int kept = guns.GetLeftAmmo(gun);
            F("ammo").SetOn(false);
            guns.Fire(gun, false);
            int after = guns.GetLeftAmmo(gun);
            Check("guns use no ammo", full > 0 && normal == full - 1 && fires && kept == normal && after == normal - 1, $"{Game.ItemName(gun.PrototypeId)}: {full}, one shot {normal}, two with the switch {kept}, one after {after}");
        }

        var a = Game.Actor;
        var equipment = Game.Player.equipment;
        var gear = ItemCatalog.All.Select(e => make.Create(e.Id, 1, e.Grades[0], gradeClamp: true)).FirstOrDefault(i => i != null && Module<Pathea.EquipmentNs.EquipmentRequireModule>.Self.GetRequireLevel(i) > a.GetLevel() && equipment.CanEquip(i));
        if (gear == null) Check("equipment above this level", false, "none found at level " + a.GetLevel());
        else
        {
            int needs = Module<Pathea.EquipmentNs.EquipmentRequireModule>.Self.GetRequireLevel(gear);
            // The game's windows ask this before they put something on.
            bool Wears() => equipment.CheckLevel(gear);
            bool before = Wears();
            F("gearlevel").SetOn(true);
            bool during = Wears();
            F("gearlevel").SetOn(false);
            Check("equipment of any level goes on", !before && during && !Wears(), $"{Game.ItemName(gear.PrototypeId)} needs {needs}, player is {a.GetLevel()}: {before} -> {during}");
        }

        // Whom an enemy goes for is the game's own hatred list, so this gives a
        // nearby character a grudge and reads its target.
        var hatred = Module<Pathea.HatredNs.HatredModule>.Self;
        int me = a.InstanceId;
        int foe = hatred.idxs.Keys.FirstOrDefault(id => id != me && hatred.GetHatred(id) == -1 && Angry(id));
        bool Angry(int id)
        {
            hatred.AddHatredDamage(id, me, 10f);
            bool angry = hatred.HasHatred(id, me);
            hatred.ClearHatred(id, false);
            return angry;
        }
        if (foe == 0) Check("someone who can turn on the player", false, hatred.idxs.Count + " candidates");
        else
        {
            hatred.AddHatredDamage(foe, me, 10f);
            bool angry = hatred.HasHatred(foe, me);
            F("ignored").SetOn(true);
            bool forgot = !hatred.HasHatred(foe, me);
            hatred.AddHatredDamage(foe, me, 10f);
            hatred.AddHatred(foe, me);
            bool ignores = !hatred.HasHatred(foe, me);
            F("ignored").SetOn(false);
            bool again = Angry(foe);
            Check("enemies ignore you", angry && forgot && ignores && again, $"actor {foe}: target before {angry}, dropped {forgot}, stays off after a hit {ignores}, back after {again}");
        }
    }

    private IEnumerator TestShops()
    {
        var stores = Module<Pathea.StoreNs.StoreModule>.Self.GetAllStore().Where(s => s.singleProducts.Count + s.groupProducts.Count > 0).ToList();
        var store = stores.FirstOrDefault(s => s.singleProducts.Any(p => !p.IsSoldOut));
        if (store == null) { Check("a shop with goods", false, stores.Count + " shops with product lists"); yield break; }
        foreach (var p in store.singleProducts) p.sellProductItem.Clear();
        store.Money = 0;
        string said = F("restock").Run();
        int goods = store.singleProducts.Count(p => !p.IsSoldOut);
        Check("an empty shop is restocked", goods > 0 && store.Money > 0, $"{store.Name}: 0 -> {goods} goods, 0 -> {store.Money} gols :: {said}");
        yield return null;
    }

    private IEnumerator TestMount()
    {
        yield return OpenGround();
        var p = Game.Player;
        var rides = Module<Pathea.RideNs.RideModule>.Self;
        // Owned by the player for this test only, and never saved.
        var mount = rides.GetGetRideProtos().Select(proto => rides.CreateRidable(proto.id, p.GamePos + Vector3.right * 2f, Vector3.zero, ownerID: 8000, additiveScene: Game.Scene, grade: 0)).FirstOrDefault(m => m?.ridable is Actor);
        if (mount == null) { Check("a mount to ride", false, "none could be made"); yield break; }
        yield return new WaitForSecondsRealtime(3);
        p.GetOnRidable(mount.ridable);
        for (float t = Time.realtimeSinceStartup; Time.realtimeSinceStartup - t < 15 && Game.Actor.curRideState != Pathea.RideNs.RideState.Ridding;) yield return null;
        bool riding = Game.Actor.isRiding && p.currentRidable != null;
        var speed = new float[3];
        if (riding)
        {
            var start = p.GamePos;
            var locker = new Locker();
            p.moveInputLock.Add(locker);
            // The way with the most room. The first ride only gets the mount going.
            var way = Enumerable.Range(0, 24).Select(i => Quaternion.Euler(0, i * 15, 0) * Vector3.forward)
                .OrderByDescending(d => Physics.SphereCast(start + Vector3.up * 1.2f, 0.5f, d, out var hit, 60f, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : 60f).First();
            for (int i = -1; i < 3; i++)
            {
                F("mountspeed").SetValue(i == 1 ? 2f : 1f);
                p.GamePos = start;
                p.GameRot = Quaternion.LookRotation(way);
                yield return new WaitForSecondsRealtime(1);
                float began = Time.time, mark = began;
                var from = p.GamePos;
                while (Time.time - began < 2f)
                {
                    var d = Quaternion.Euler(0, -p.cameraTrans.eulerAngles.y, 0) * way;
                    p.UpdateMoveState(new Vector2(d.x, d.z));
                    if (Time.time - mark > 0.25f)
                    {
                        if (i >= 0) speed[i] = Mathf.Max(speed[i], Vector3.Distance(Flat(from), Flat(p.GamePos)) / (Time.time - mark));
                        mark = Time.time;
                        from = p.GamePos;
                    }
                    yield return null;
                }
                p.UpdateMoveState(Vector2.zero);
            }
            yield return Shot("mount");
            p.moveInputLock.Remove(locker);
            p.GamePos = start;
            p.GetOffRidable(true);
            yield return new WaitForSecondsRealtime(2);
        }
        rides.DestroyRidable(mount);
        Check("a mount really is 2x as fast", riding && speed[0] > 1f && speed[1] > speed[0] * 1.7f && Mathf.Abs(speed[2] - speed[0]) < speed[0] * 0.2f && !Game.Actor.isRiding,
            $"{mount.ridableData.ridableName}, riding {riding}: 1x {speed[0]:0.0} m/s, 2x {speed[1]:0.0} m/s, back to {speed[2]:0.0} m/s");
    }

    private IEnumerator TestJetpack()
    {
        yield return OpenGround();
        IEnumerator Climb(List<float> heights)
        {
            float ground = Game.PlayerPos.y, top = 0;
            Game.Player.StartJetPack();
            for (float t = Time.realtimeSinceStartup; Time.realtimeSinceStartup - t < 1.5f;) { top = Mathf.Max(top, Game.PlayerPos.y - ground); yield return null; }
            if (heights.Count == 1) yield return Shot("jetpack");
            Game.Player.EndJetPack();
            for (float t = Time.realtimeSinceStartup; Time.realtimeSinceStartup - t < 10 && !Game.Actor.IsGrounded();) yield return null;
            yield return new WaitForSecondsRealtime(2);
            heights.Add(top);
        }
        var climbs = new List<float>();
        yield return Climb(climbs);
        F("jetpack").SetOn(true);
        // The game loads the model the first time it is worn.
        float began = Time.realtimeSinceStartup;
        while ((Game.Player.JetPackComponent == null || !Game.Player.JetPackComponent.canJet) && Time.realtimeSinceStartup - began < 20f) yield return null;
        float ready = Time.realtimeSinceStartup - began;
        yield return new WaitForSecondsRealtime(1);
        yield return Climb(climbs);
        F("jetpack").SetOn(false);
        yield return new WaitForSecondsRealtime(2);
        yield return Climb(climbs);
        Check("jetpack in " + Game.Scene, climbs[0] < 0.3f && climbs[1] > 3f && climbs[2] < 0.3f && !Game.Player.isEquipedJetPack, $"ready after {ready:0.0} s; metres climbed without, with and after: " + string.Join(", ", climbs.Select(c => c.ToString("0.0"))));
    }

    // Measures the picture itself: where the camera ends up and how wide it sees.
    private IEnumerator TestCamera()
    {
        yield return OpenGround();
        var camera = Module<Pathea.CameraNs.CameraModule>.Self.mainCamera;
        var result = new List<(float Far, float High, float View)>();
        IEnumerator Read(string id, float value)
        {
            if (id != null) F(id).SetValue(value);
            yield return new WaitForSecondsRealtime(3);
            var d = camera.transform.position - Game.PlayerPos;
            result.Add((new Vector2(d.x, d.z).magnitude, d.y, camera.fieldOfView));
            if (id != null) { yield return Shot("camera-" + id); F(id).SetValue(F(id).Default); }
        }
        yield return Read(null, 0);
        yield return Read("camdist", 2f);
        yield return Read("camheight", 1f);
        yield return Read("camzoom", 2f);
        yield return Read(null, 0);
        var (n, far, high, close, after) = (result[0], result[1], result[2], result[3], result[4]);
        string all = string.Join("; ", result.Select(r => $"{r.Far:0.0} m back, {r.High:0.0} m up, {r.View:0}° view"));
        Check("camera distance 2x", far.Far > n.Far * 1.5f, all);
        Check("camera height +1 m", high.High > n.High + 0.5f);
        Check("zoom 2x", close.View < n.View * 0.6f);
        Check("camera back to normal", Mathf.Abs(after.Far - n.Far) < 0.3f && Mathf.Abs(after.High - n.High) < 0.3f && Mathf.Abs(after.View - n.View) < 0.5f);
    }

    private static bool NoAutosave() => false;

    private IEnumerator TestPace()
    {
        var time = Game.Time;
        double Passed(GameDateTime from) => (time.CurrentTime - from).TotalSeconds;
        double[] minutes = new double[3];
        for (int i = 0; i < 3; i++)
        {
            F("clock").SetValue(i == 1 ? 0.5f : 1f);
            yield return null;
            var from = time.CurrentTime;
            float t = Time.time;
            yield return new WaitForSecondsRealtime(3);
            minutes[i] = Passed(from) / (Time.time - t);
        }
        Check("clock at half speed", minutes[0] > 0 && Math.Abs(minutes[1] / minutes[0] - 0.5) < 0.05 && Math.Abs(minutes[2] / minutes[0] - 1) < 0.05,
            $"game seconds per second: {minutes[0]:0.0}, at half {minutes[1]:0.0}, after {minutes[2]:0.0}");
    }

    private IEnumerator TestWeather()
    {
        var weather = Module<Pathea.WeatherNs.WeatherModule>.Self;
        var start = weather.CurWeather;
        var today = Game.Time.CurrentLogicDate;
        if (weather.GetFixedWeather(today) != Pathea.WeatherNs.Weather.Max) Log("The game sets today's weather, so changing it is not tested.");
        else
        {
            var pick = start == Pathea.WeatherNs.Weather.Rain ? Pathea.WeatherNs.Weather.SandStorm : Pathea.WeatherNs.Weather.Rain;
            string said = F("weather").Pick((int)pick);
            yield return new WaitForSecondsRealtime(6);
            yield return Shot("weather-" + pick);
            // The game asks this again on every load and every morning.
            Check("weather today changes", weather.CurWeather == pick && weather.GetWeatherAtTime(today) == pick, $"{start} -> {weather.CurWeather}. {said}");
            weather.isWeatherDirty = true;
            weather.ApplyWeatherChange();
            Check("the game keeps the chosen weather", weather.CurWeather == pick, weather.CurWeather.ToString());
            F("weather").Pick((int)start);
        }

        List<Pathea.WeatherNs.Weather> Year() => Enumerable.Range(1, 100).Select(d => today.AddDays(d)).Where(d => weather.GetFixedWeather(d) == Pathea.WeatherNs.Weather.Max && !weather.assignedHistoryWeathers.ContainsKey((int)Game.Time.GetTotalDaysIgnoreHMS(d, false))).Select(weather.GetWeatherAtTime).ToList();
        // Early in the story only sunny days are unlocked.
        var unlocked = Module<Pathea.WeatherNs.WeatherModule>.Self.activatedWeathers;
        var had = unlocked.ToList();
        foreach (Pathea.WeatherNs.Weather w in Enum.GetValues(typeof(Pathea.WeatherNs.Weather))) if ((int)w >= 0 && (int)w < 6 && !unlocked.Contains(w)) unlocked.Add(w);
        var before = Year();
        F("norandom").SetOn(true);
        var sunny = Year();
        F("norandom").SetOn(false);
        Check("no random weather", before.Distinct().Count() > 1 && sunny.All(w => w == Pathea.WeatherNs.Weather.Sunshine) && Year().SequenceEqual(before), $"{before.Distinct().Count()} kinds in {before.Count} days, with the switch only {string.Join(", ", sunny.Distinct())}");
        unlocked.Clear();
        foreach (var w in had) unlocked.Add(w);
        var set = Enumerable.Range(0, 112).Select(d => new GameDateTime(today.Year, 1, 1).AddDays(d)).FirstOrDefault(d => weather.GetFixedWeather(d) != Pathea.WeatherNs.Weather.Max);
        if (set != default)
        {
            F("norandom").SetOn(true);
            Check("days the game sets keep their weather", weather.GetWeatherAtTime(set) == weather.GetFixedWeather(set), $"{set.Month}/{set.Day}: {weather.GetFixedWeather(set)}");
            F("norandom").SetOn(false);
        }
    }

    // Runs a whole night awake, then a night that ends in bed. It comes last,
    // because a new day changes people, shops and quests.
    private IEnumerator TestStayUp()
    {
        var time = Game.Time;
        var sleep = Module<Pathea.SleepNs.SleepModule>.Self;
        var weather = Module<Pathea.WeatherNs.WeatherModule>.Self;
        int days = 0;
        System.Action count = () => days++;
        sleep.AfterPlayerWakeUpEvent += count;
        IEnumerator Until(int hour, int minute)
        {
            for (int i = 0; i < 90 && !(time.CurrentTime.Hour == hour && time.CurrentTime.Minute >= minute); i++)
            {
                time.JumpTime(GameTimeSpan.FromMinutes(time.CurrentTime.Hour == (hour + 23) % 24 || time.CurrentTime.Hour == hour ? 5 : 60));
                yield return null;
            }
        }
        F("stayup").SetOn(true);
        yield return Until(3, 5);
        yield return new WaitForSecondsRealtime(2);
        Check("awake at 3 AM", time.CurrentTime.Hour == 3 && !sleep.isSleeping && days == 0, $"{time.CurrentTime.Hour}:{time.CurrentTime.Minute:00}, asleep {sleep.isSleeping}, new days {days}");
        yield return Until(7, 5);
        yield return new WaitForSecondsRealtime(3);
        Check("the new day starts once at 7 AM", days == 1 && !sleep.isSleeping && weather.CurWeather == weather.GetWeatherAtTime(time.CurrentLogicDate), $"new days {days}, weather {weather.CurWeather}, expected {weather.GetWeatherAtTime(time.CurrentLogicDate)}");
        yield return Shot("awake-morning");
        yield return Until(4, 0);
        days = 0;
        sleep.PlayerSleep();
        for (float t = 0; t < 40 && (days == 0 || sleep.isSleeping || sleep.coroutine != null); t += 0.5f) yield return new WaitForSecondsRealtime(0.5f);
        Check("going to bed at 4 AM starts one new day", days == 1 && time.CurrentTime.Hour == 7, $"new days {days}, {time.CurrentTime.Hour}:{time.CurrentTime.Minute:00}");
        F("stayup").SetOn(false);
        days = 0;
        yield return Until(3, 0);
        yield return new WaitForSecondsRealtime(1);
        Check("back to passing out at 3 AM", sleep.isSleeping, "asleep " + sleep.isSleeping);
        sleep.AfterPlayerWakeUpEvent -= count;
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
        yield return Guard(TestPause());
        yield return Guard(TestPace());
        yield return Guard(TestWeather());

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
        yield return Guard(TestFish());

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
        yield return Guard(TestPickup(gen.GetConfig(group.elements[0].idWeights[0].id).itemId));

        F("god").SetOn(true); F("speed").SetValue(2f);
        AccessTools.Field(typeof(Host), "lastCharacter").SetValue(host, (Guid?)Guid.NewGuid());
        AccessTools.Field(typeof(Host), "lastActor").SetValue(host, null);
        yield return null; yield return null;
        Check("switches go off for a different character", Features.All.All(f => !f.Active));

        var self = Module<SummaryModule>.Self.GetCurPlayerGuid();
        bool Only() => F("god").On && F("speed").Value == 2f && Features.All.Count(f => f.Active) == 2;
        F("god").SetOn(true); F("speed").SetValue(2f);
        Features.Remember(self, true);
        // Through the same path as a load: the file is read again from disk.
        AccessTools.Field(typeof(Host), "lastCharacter").SetValue(host, (Guid?)Guid.NewGuid());
        AccessTools.Field(typeof(Host), "lastActor").SetValue(host, null);
        Features.AllOff();
        bool cleared = Features.All.All(f => !f.Active);
        yield return null; yield return null;
        Check("remembered switches come back", cleared && Features.Remembered && Only(), string.Join(", ", Features.All.Where(f => f.Active).Select(f => f.Id)));
        Features.AllOff();
        Features.Recall(Guid.NewGuid());
        bool none = !Features.Remembered && Features.All.All(f => !f.Active);
        Features.Recall(self);
        Check("another character starts with none and leaves them alone", none && Only());
        Features.Remember(self, false);
        Features.AllOff();
        Features.Recall(self);
        Check("nothing comes back with the setting off", !File.Exists(Features.MemoryFile(self)) && !Features.Remembered && Features.All.All(f => !f.Active));
        F("god").SetOn(true);
        AccessTools.Field(typeof(Host), "lastActor").SetValue(host, null);
        yield return null; yield return null;
        bool kept = F("god").On;
        F("god").SetOn(false);
        Check("switches stay on for the same character", kept);
    }

    // Real drops on the ground, judged by what reaches the bag. The drop amounts
    // test leaves its own item lying around, so this uses another one.
    private IEnumerator TestPickup(int otherItem)
    {
        var item = ItemCatalog.All.First(e => e.Category == "Materials" && e.Stack > 1 && e.Id != otherItem);
        void Put(float metres, float reach) => Module<ItemDropMgr>.Self.CreateDropItem(
            Module<ItemInstance.Module>.Self.Create(item.Id, 1, item.Grades[0], gradeClamp: true),
            Game.PlayerPos + Vector3.up + Vector3.forward * metres, Vector3.zero, Vector3.zero, 0f, reach, isKinematic: true);

        int had = Game.BagCount(item.Id);
        Put(6f, 3f);
        yield return new WaitForSecondsRealtime(4);
        int normal = Game.BagCount(item.Id) - had;
        F("pullrange").SetValue(3f);
        yield return new WaitForSecondsRealtime(4);
        int wide = Game.BagCount(item.Id) - had;
        F("pullrange").SetValue(1f);
        Put(6f, 3f);
        yield return new WaitForSecondsRealtime(4);
        int back = Game.BagCount(item.Id) - had;
        Check("loot pickup range 3x", normal == 0 && wide == 1 && back == 1, $"{item.Name} 6 m away with a 3 m reach: {normal} in the bag, {wide} at 3x, {back} after a second one at 1x");
        // Collects the one left on the ground.
        F("pullrange").SetValue(5f);
        yield return new WaitForSecondsRealtime(4);
        F("pullrange").SetValue(1f);

        var times = new List<float>();
        foreach (float mult in new[] { 1f, 4f, 1f })
        {
            F("pullspeed").SetValue(mult);
            int before = Game.BagCount(item.Id);
            float t = Time.time;
            Put(12f, 20f);
            while (Game.BagCount(item.Id) == before && Time.time - t < 8f) yield return null;
            times.Add(Time.time - t);
        }
        F("pullspeed").SetValue(1f);
        Check("loot pickup speed 4x", times[0] < 8f && times[1] < times[0] / 2.5f && Mathf.Abs(times[2] - times[0]) < 0.3f, $"12 m in {times[0]:0.00} s, {times[1]:0.00} s at 4x, {times[2]:0.00} s back at 1x");
    }

    // Fish in a real pond, loaded the way the game does when the player comes near.
    private IEnumerator TestFish()
    {
        var module = Module<Pathea.SandFishNs.SandFishModule>.Self;
        var info = module.fishpondInfos.First(p => !module.IsFishpondLoaded(p.id) && p.fishIds.Length > 0);
        module.LoadFishpond(info.id);
        Pathea.SandFishNs.Fishpond Pond() => module.loadedFishponds.Where(p => p.id == info.id).Select(p => p.go.GetComponent<Pathea.SandFishNs.SandFishConfig>().fishpond).FirstOrDefault();
        float t = Time.realtimeSinceStartup;
        while ((Pond() == null || Pond().Fishes.Count < 2) && Time.realtimeSinceStartup - t < 40f) yield return null;
        int count = Pond() == null ? 0 : Pond().Fishes.Count;
        int Fled()
        {
            int n = 0;
            foreach (var f in Pond().Fishes.ToList())
                for (int i = 0; i < 100; i++)
                    if (f.TryEscapeByFishNet(f.Position + f.Forward * 0.05f, -f.Forward)) n++;
            return n;
        }
        if (count > 0)
        {
            int off = Fled();
            F("fish").SetOn(true); int on = Fled(); F("fish").SetOn(false);
            Check("fish do not flee the net", off > 0 && on == 0 && Fled() > 0, $"{count} fish, net thrown {count * 100} times: {off} fled, {on} with the switch");
        }
        else Check("fish do not flee the net", false, "no fish appeared in pond " + info.id);
        module.UnloadFishpond(info.id);
    }

    private IEnumerator TestPause()
    {
        var time = Game.Time;
        var chosen = Plugin.Pause.Value;
        float ran = 0, clock = 0;
        // Game time and clock minutes that pass in one real second.
        IEnumerator Second()
        {
            yield return null; yield return null;
            float t = Time.time; var c = time.CurrentTime;
            yield return new WaitForSecondsRealtime(1);
            ran = Time.time - t; clock = (float)(time.CurrentTime - c).TotalMinutes;
        }
        string Seen() => $"{ran:0.00} s of game time, {clock:0.0} min on the clock";

        Plugin.Pause.Value = PauseMode.WholeGame;
        host.OpenForTest();
        yield return Second();
        Check("whole game stops with the menu open", ran == 0 && clock == 0 && Time.timeScale == 0f, Seen());

        var here = Game.PlayerPos;
        Travel.Go(new Spot { Scene = Game.Scene, Pos = here + Vector3.up * 0.2f, Label = "test", Exact = true });
        yield return null;
        bool jumped = Vector3.Distance(Game.PlayerPos, here) > 0.1f;
        Travel.Back();

        // A load needs time to run, so the pause has to let go by itself.
        var away = People.List("All", "").First(p => !p.Away && p.Npc.scene != Game.Scene && !Game.IsRuin(p.Npc.scene));
        var home = Game.Scene;
        var to = People.Beside(away.Npc);
        string said = Travel.Go(to);
        yield return WaitLoaded(to.Scene);
        Check("travel works from the paused menu", jumped && Game.Scene == to.Scene && Time.timeScale == (host.Menu.Open ? 0f : 1f), $"{said} :: scene {Game.Scene}, menu open {host.Menu.Open}");
        host.Menu.Close();
        yield return Second();
        Check("the game runs on after closing", ran > 0.5f && clock > 0 && Time.timeScale == 1f, Seen());
        Travel.Back();
        yield return WaitLoaded(home);

        F("freeze").SetOn(true);
        host.OpenForTest();
        yield return null; yield return null;
        host.Menu.Close();
        yield return Second();
        Check("freeze time still holds after the menu closes", ran > 0.5f && clock == 0, Seen());
        F("freeze").SetOn(false);

        Plugin.Pause.Value = PauseMode.ClockOnly;
        host.OpenForTest();
        yield return Second();
        Check("clock only leaves the game running", ran > 0.5f && clock == 0, Seen());
        Plugin.Pause.Value = PauseMode.Nothing;
        yield return Second();
        Check("nothing paused", ran > 0.5f && clock > 0, Seen());
        Plugin.Pause.Value = chosen;

        // The menu disappearing without its own closing code, as after an error.
        Plugin.Pause.Value = PauseMode.WholeGame;
        yield return null; yield return null;
        bool held = Time.timeScale == 0f;
        var menu = host.Menu;
        AccessTools.Property(typeof(Host), "Menu").SetValue(host, null);
        yield return Second();
        Check("a lost menu does not leave the game paused", held && ran > 0.5f, Seen());
        AccessTools.Property(typeof(Host), "Menu").SetValue(host, menu);
        menu.Close();
        Plugin.Pause.Value = chosen;
    }

    // Text and sound do not follow the game's time, so both are watched here.
    private IEnumerator TestTalkPause()
    {
        var chosen = Plugin.Pause.Value;
        Plugin.Pause.Value = PauseMode.WholeGame;
        Pathea.UISystemV2.UI.UITextAutoShow typing = null;
        for (float t = 0; t < 15 && typing == null; t += 0.5f)
        {
            typing = UnityEngine.Object.FindObjectsOfType<Pathea.UISystemV2.UI.UITextAutoShow>().FirstOrDefault();
            yield return new WaitForSecondsRealtime(0.5f);
        }
        if (typing == null) { Check("a conversation shows its text", false, "nothing on screen after 15 s, state " + UISystemMgr().CurStateType); Plugin.Pause.Value = chosen; yield break; }
        typing.SetAutoInfo(string.Concat(Enumerable.Repeat("This line is here to be typed out slowly. ", 8)), 0.05f);
        int letters = 0; uint sound = 0;
        IEnumerator Second()
        {
            yield return new WaitForSecondsRealtime(0.5f);
            int n = typing.displayCharactorCount; uint b = AkSoundEngine.GetBufferTick();
            yield return new WaitForSecondsRealtime(1);
            letters = typing.displayCharactorCount - n; sound = AkSoundEngine.GetBufferTick() - b;
        }
        // A suspended engine still lets out a few single buffers (10 ms each)
        // before it goes silent, so this waits for a whole second without any.
        int strays = 0;
        IEnumerator Quiet()
        {
            float t = Time.realtimeSinceStartup, last = t;
            uint b = AkSoundEngine.GetBufferTick();
            strays = 0;
            while (Time.realtimeSinceStartup - last < 1f && Time.realtimeSinceStartup - t < 5f)
            {
                yield return null;
                uint now = AkSoundEngine.GetBufferTick();
                if (now != b) { strays += (int)(now - b); b = now; last = Time.realtimeSinceStartup; }
            }
        }
        string Seen() => $"{letters} letters, {sound} sound buffers in a second";

        // The runner script reads it from the Windows volume mixer.
        float loud = -1f;
        IEnumerator Listen()
        {
            string ask = Path.Combine(dir, "ask-loudness"), heard = Path.Combine(dir, "loudness");
            File.WriteAllText(ask, "");
            for (float t = Time.realtimeSinceStartup; !File.Exists(heard) && Time.realtimeSinceStartup - t < 8f;) yield return null;
            yield return new WaitForSecondsRealtime(0.1f);
            loud = File.Exists(heard) ? float.Parse(File.ReadAllText(heard), System.Globalization.CultureInfo.InvariantCulture) : -1f;
            File.Delete(ask);
            File.Delete(heard);
        }

        yield return Second();
        yield return Listen();
        float playing = loud;
        Check("a conversation types and sounds", letters > 5 && sound > 5 && playing > 0.001f, Seen() + ", loudness " + playing);
        host.OpenForTest();
        yield return Quiet();
        yield return Second();
        yield return Listen();
        Check("conversation and sound stop with the menu open", letters == 0 && loud >= 0f && loud < 0.0001f, $"{letters} letters in a second, loudness {loud} in {Game.Scene}, {strays} stray buffers");
        // What the game does when its window loses and regains focus.
        AkSoundEngine.WakeupFromSuspend();
        host.SendMessage("OnApplicationFocus", true);
        yield return Quiet();
        yield return Listen();
        Check("sound stays off after switching windows", loud >= 0f && loud < 0.0001f, $"loudness {loud}, {strays} stray buffers");
        host.Menu.Close();
        yield return Second();
        yield return Listen();
        Check("conversation and sound carry on after closing", letters > 5 && sound > 5 && loud > playing * 0.2f, Seen() + ", loudness " + loud);
        Plugin.Pause.Value = chosen;
    }

    private IEnumerator TestQuests()
    {
        // The newest save may have no quest that waits for items. This one is
        // started in memory only.
        if (!Quests.Running().Any(q => q.Step is MissionTargetGetItem && Quests.Plan(q.Mission).Can)) yield return StartStep(1200321, 1200322, 1);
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

        int files = System.IO.Directory.Exists(SaveBackup.Folder) ? System.IO.Directory.GetFiles(SaveBackup.Folder).Length : 0;
        string backup = SaveBackup.Newest();
        var copies = new DirectoryInfo(SaveBackup.Folder).GetFiles().OrderBy(f => f.Name).ToList();
        Check("save backup", copies.Count == files + 1 && copies.Last().Length > 100000, backup);
        copies.Last().Delete();

        var had = BackupFolders();
        SaveBackup.All(out string copyA);
        SaveBackup.All(out string copyB);
        backup = copyA + " / " + copyB;
        var made = BackupFolders().Except(had).ToList();
        var saves = HashSaves(ProjectPath.Archive);
        Check("two full backups hold every save", made.Count == 2 && saves.Count > 0 && made.All(d => HashSaves(d).SequenceEqual(saves)), saves.Count + " saves on disk :: " + backup);
        foreach (string d in made) System.IO.Directory.Delete(d, true);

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
        if (mm.GetRunningMission(mission) == null || mm.GetRunningMission(mission).curTarget?.targetId == target) yield break;
        IEnumerable<Porting.XmlValues> Walk(Porting.XmlValues n) => new[] { n }.Concat(n.childNodes.SelectMany(Walk));
        string Get(Porting.XmlValues n, string k) => n.TryGetString(k, out var v) ? v : "";
        var made = Walk(Module<Story>.Self.GetScriptNode(script)).First(n => Get(n, "stmt") == "UPDATE MISSION INFO" && int.TryParse(Get(n, "missionId"), out int m) && m == mission && int.TryParse(Get(n, "targetId"), out int t2) && t2 == target);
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
        // A step with someone to hand in to ends with that person, as in play.
        bool moved = q.Step != step || step.SubmitNpc > 0 || plan.Finish.Any(t => !t.IsListening) || Module<Story>.Self.ScriptMgr.CurScript.SelectMany(s => s.AllTriggers)
            .Any(t => t.mInfo.childNodes.Where(c => c.Name == "EVENTS").SelectMany(c => c.childNodes).Any(s => s.TryGetString("stmt", out var n) && n == "ON MISSION TARGET CAN SUBMIT" && s.TryGetString("missionId", out var id) && id == mission.ToString() && s.TryGetString("targetId", out var tg) && tg == step.targetId.ToString()) && !t.IsListening);
        Check("skip " + name, step.canSubmit && moved, $"{before} -> {said} risk: {plan.Risk ?? "none"}; now: {(q.Mission.curTarget != null ? q.StepText : "ended")}");
    }

    private string testSave;

    // Every counting step in the game's quest scripts: quest, script, step.
    private static readonly (int Quest, int Script, int Step)[] CountingSteps =
    {
        (1100081, 1100082, 0), (1100081, 1100082, 6), (1100081, 1100082, 10), (1100091, 1100092, 1), (1100093, 1100094, 1), (1100102, 1100103, 3),
        (1100106, 1100107, 0), (1100106, 1100107, 2), (1200009, 1200010, 0), (1200011, 1200012, 3), (1200028, 1200029, 1), (1200057, 1200058, 1),
        (1200060, 1200061, 2), (1200060, 1200061, 3), (1200060, 1200061, 4), (1200064, 1200065, 2), (1200068, 1200069, 2), (1200076, 1200077, 0),
        (1200094, 1200095, 0), (1200113, 1200114, 2), (1200138, 1200139, 11), (1200158, 1200159, 3), (1200171, 1200172, 1), (1200173, 1200174, 1),
        (1200173, 1200174, 4), (1200185, 1200186, 2), (1200195, 1200196, 2), (1200230, 1200231, 3), (1200230, 1200231, 4), (1200232, 1200233, 7),
        (1200234, 1200235, 2), (1200234, 1200235, 4), (1200239, 1200240, 1), (1200278, 1200279, 4), (1200287, 1200288, 3), (1200293, 1200294, 1),
        (1200295, 1200296, 1), (1200298, 1200299, 5), (1200315, 1200316, 2), (1200326, 1200327, 2), (1200329, 1200330, 2), (1200365, 1200366, 1),
        (1200376, 1200377, 1), (1200395, 1200396, 3), (1200399, 1200400, 5), (1300012, 1300013, 1), (1300018, 1300019, 0), (1300023, 1300024, 2),
        (1300032, 1300033, 3), (1300032, 1300033, 4), (1300395, 1300396, 3962), (1400370, 1400370, 437015), (1500328, 1500328, 532802), (1500357, 1500358, 535705),
        (1500383, 1500384, 538401), (1600145, 1600146, 0), (1600145, 1600146, 1), (1600150, 1600148, 0), (1600150, 1600148, 1), (1600151, 1600152, 0),
        (1600151, 1600152, 1), (1600332, 1600332, 0), (1600332, 1600332, 1), (1700117, 1700118, 1), (1700160, 1700161, 3), (1700171, 1700172, 3),
        (1700193, 1700194, 4), (1700193, 1700194, 44), (1700196, 1700197, 4), (1700198, 1700199, 6), (1700283, 1700284, 3), (1700333, 1700334, 7),
        (1800199, 1800200, 4), (1800230, 1800231, 1), (1800236, 1800237, 2), (1800240, 1800241, 1), (1800240, 1800241, 3), (1800240, 1800241, 5),
        (1800240, 1800241, 7), (1800248, 1800249, 4), (1800252, 1800253, 3), (1800280, 1800281, 3), (1800280, 1800281, 4), (1800286, 1800287, 53),
        (1800316, 1800317, 1), (1800328, 1800329, 3), (1800332, 1800333, 2), (1800336, 1800337, 4), (1800336, 1800337, 41), (1800342, 1800343, 2),
        (1800345, 1800346, 4), (1800352, 1800352, 1), (1800352, 1800353, 3), (1800358, 1800359, 4), (1800361, 1800362, 2), (1800366, 1800367, 1),
        (1800366, 1800367, 2), (1800370, 1800371, 31), (1800500, 1800501, 1), (1800502, 1800503, 3), (1800517, 1800518, 5), (1800535, 1800536, 3),
        (1900260, 1900261, 2), (1900260, 1900261, 5), (1900260, 1900261, 15), (1900368, 1900369, 1),
    };

    // Starts each of them and skips the ones the menu allows, from a fresh load
    // of the test save each time. Takes long, so it only runs by name.
    private IEnumerator TestAllSkips()
    {
        int allowed = 0, refused = 0, unknown = 0;
        bool fresh = true;
        foreach (var (quest, script, target) in CountingSteps)
        {
            string name = quest + " step " + target;
            if (!fresh)
            {
                // Some quests go on to another area after the skip, and loading a
                // save in the middle of that hangs the game.
                for (float quiet = Time.realtimeSinceStartup, t = quiet; Time.realtimeSinceStartup - quiet < 4f && Time.realtimeSinceStartup - t < 90f;)
                {
                    if (Game.Loading) quiet = Time.realtimeSinceStartup;
                    yield return null;
                }
                yield return Settle(null);
                yield return LoadSave(testSave);
                yield return new WaitForSecondsRealtime(3);
                yield return Settle(null);
                fresh = true;
            }
            yield return Guard(StartStep(quest, script, target));
            var mission = Module<MissionManager>.Self.GetRunningMission(quest);
            if (mission?.curTarget == null || mission.curTarget.targetId != target)
            {
                unknown++;
                Log($"NOT TESTED: {name}, the quest did not start on it");
                continue;
            }
            var plan = Quests.Plan(mission);
            if (!plan.Can) { refused++; Log($"refused: {name}, {plan.Why}"); continue; }
            allowed++;
            fresh = false;
            yield return Guard(SkipCount(name + " " + Find(quest).Name, quest));
        }
        Log($"{CountingSteps.Length} counting steps: {allowed} skipped, {refused} refused, {unknown} not tested");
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
        string set = Ui.Menu.BindKey(Plugin.MarkerKey, KeyCode.F7);
        bool bound = Plugin.MarkerKey.Value == KeyCode.F7;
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

    // Stands in for another mod: patches a method Workbench patches, and binds a key.
    private IEnumerator TestCompatibility()
    {
        Log("Game version " + Pathea.Version.GetDetailString() + ", shared with other mods: " + (Compatibility.Shared().Count == 0 ? "nothing" : string.Join("; ", Compatibility.Shared())));
        Check("an untested version is named on load", Compatibility.Warning("V1.4.3.0.1") != null && Compatibility.Warning("V1.4.2.1.118430") == null, Compatibility.Warning("V1.4.3.0.1"));
        Check("this game version is the tested one", Compatibility.TestedVersion, Pathea.Version.GetDetailString());
        int before = Compatibility.Shared().Count(s => s.Contains("some.other.mod"));
        var other = new Harmony("some.other.mod");
        var walk = AccessTools.Method(typeof(Actor), nameof(Actor.GetWalkSpeed));
        other.Patch(walk, postfix: new HarmonyMethod(typeof(DevTest), nameof(Nothing)));
        var shared = Compatibility.Shared();
        host.OpenForTest();
        host.Menu.ShowSection("Settings");
        yield return new WaitForSecondsRealtime(0.5f);
        bool shown = host.Menu.GetComponentsInChildren<TextMeshProUGUI>().Any(l => l.text.Contains("some.other.mod"));
        yield return Shot("compatibility");
        host.Menu.Close();
        other.Unpatch(walk, HarmonyPatchType.All, "some.other.mod");
        Check("a mod changing the same thing is named", before == 0 && shown && shared.Any(s => s.StartsWith("Movement › Speed and jumping") && s.Contains("some.other.mod")) && !Compatibility.Shared().Any(s => s.Contains("some.other.mod")), string.Join("; ", shared));

        var mod = BepInEx.Bootstrap.Chainloader.PluginInfos.Values.FirstOrDefault(i => i.Metadata.GUID != Plugin.Guid && !(i.Instance is null));
        Log("Other mods: " + string.Join(", ", BepInEx.Bootstrap.Chainloader.PluginInfos.Values.Where(i => i.Metadata.GUID != Plugin.Guid).Select(i => i.Metadata.Name + " " + i.Metadata.Version)));
        if (mod == null) { Log("No other mod installed, so the key check has nothing to look at."); yield break; }
        bool saves = mod.Instance.Config.SaveOnConfigSet;
        mod.Instance.Config.SaveOnConfigSet = false;
        var free = Compatibility.KeyUser(KeyCode.F11);
        var entry = mod.Instance.Config.Bind("WorkbenchTest", "Key", KeyCode.F11);
        string user = Hotkeys.UsedBy(KeyCode.F11, null);
        mod.Instance.Config.Remove(entry.Definition);
        mod.Instance.Config.SaveOnConfigSet = saves;
        Check("a key another mod uses is refused", free == null && user != null && user.Contains(mod.Metadata.Name) && Compatibility.KeyUser(KeyCode.F11) == null, user);
    }

    private static void Nothing() { }

    private IEnumerator TestThemes()
    {
        host.OpenForTest();
        Color Panel() => host.Menu.transform.Find("Window").GetComponent<Image>().color;
        Color Heading() => host.Menu.GetComponentsInChildren<TextMeshProUGUI>().First(l => l.text == "Sandrock Workbench").color;
        IEnumerator Press(string text)
        {
            host.Menu.ShowSection("Settings");
            yield return new WaitForSecondsRealtime(0.5f);
            host.Menu.GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text == text).onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.5f);
        }
        // The luminance contrast of text on the panel, as WCAG defines it.
        float Contrast()
        {
            float Light(Color c) { c = c.linear; return 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b + 0.05f; }
            return Light(Heading()) / Light(Panel());
        }
        Color cold = Panel();
        float first = Contrast();
        yield return Press("Warm workshop");
        Color warm = Panel();
        float second = Contrast();
        yield return Shot("theme-warm-settings");
        host.Menu.ShowSection("People");
        yield return new WaitForSecondsRealtime(1);
        yield return Shot("theme-warm-people");
        Check("the theme recolours the open window", host.Menu.Open && warm != cold && warm.r > warm.b && first > 7 && second > 7, $"{cold} -> {warm}, text contrast {first:0.0} and {second:0.0}");
        host.Menu.ShowSection("Settings");
        yield return new WaitForSecondsRealtime(0.5f);
        host.Menu.GetComponentsInChildren<Slider>().First(s => s.minValue == 0.5f && s.maxValue == 1f).value = 0.6f;
        yield return null;
        Check("background opacity 60%", Mathf.Abs(Panel().a - 0.6f) < 0.01f, Panel().a.ToString());
        yield return Shot("opacity-60");
        host.Menu.GetComponentsInChildren<Slider>().First(s => s.minValue == 0.5f && s.maxValue == 1f).value = 1f;
        yield return Press("Neutral dark");
        Check("the first theme comes back", Panel() == cold);
        host.Menu.Close();
        yield return null;
        Check("free to act after changing themes", Game.Blocked == null && Time.timeScale > 0f, "state " + UISystemMgr().CurStateType);
    }

    private IEnumerator TestPins()
    {
        var bar = host.QuickBar;
        Check("comma is free and on Pinned switches", Plugin.PinsKey.Value == KeyCode.Comma && Hotkeys.UsedBy(KeyCode.Comma, Plugin.PinsKey) == null);
        host.OpenForTest();
        host.Menu.ShowSection("Player");
        yield return new WaitForSecondsRealtime(0.5f);
        foreach (string id in new[] { "god", "speed" })
        {
            host.Menu.ShowSection(F(id).Section);
            yield return new WaitForSecondsRealtime(0.5f);
            host.Menu.GetComponentsInChildren<Transform>().First(x => x.name == id).GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TextMeshProUGUI>().text == "Pin").onClick.Invoke();
        }
        yield return Shot("pins-menu");
        host.Menu.Close();
        yield return new WaitForSecondsRealtime(0.5f);
        var input = Module<InputModule>.Self.Mgr;
        bool Taken() => input.specialReceivers.Any(r => r.receiver is InputCapture);
        yield return PressKey("comma", () => bar.Choosing);
        if (!keyPressed) bar.Choose();
        else Check("pressing comma opens the pinned switches", bar.Choosing);
        yield return new WaitForSecondsRealtime(0.5f);
        yield return Shot("pins-open");
        bool taken = Taken();
        bool listed = bar.Visible && bar.Shown.Contains("1  God mode") && bar.Shown.Contains("2  Move speed");
        float speed = F("speed").Value;
        bar.Change(0, false);
        bar.Change(1, false);
        bool up = F("god").On && F("speed").Value > speed;
        bar.Change(0, false);
        bar.Change(1, true);
        Check("pinned switches change with the menu closed", listed && up && !F("god").On && F("speed").Value == speed, bar.Shown.Replace("\n", " / "));
        bar.StopChoosing();
        yield return new WaitForSecondsRealtime(0.5f);
        Check("closing the pinned switches gives the keys back", taken && !Taken() && !bar.Choosing && !bar.Visible && Game.Blocked == null, $"held while open {taken}, after {Taken()}");
        for (int i = 0; i < 12; i++) Features.TogglePin(Features.All.Where(f => f.Kind == FeatureKind.Toggle).ElementAt(i + 3));
        Check("no more than nine pins", Features.Pinned.Count == Features.MostPins, Plugin.Pins.Value);
        Plugin.Pins.Value = "";
    }

    // Types and drags amounts in the open menu, then presses the button beside them.
    private IEnumerator TestAmounts()
    {
        Ui.Menu.BackupOffered.Add(Module<SummaryModule>.Self.GetCurPlayerGuid());
        host.OpenForTest();
        host.Menu.ShowSection("Player");
        yield return new WaitForSecondsRealtime(0.5f);
        var row = host.Menu.GetComponentsInChildren<Transform>().First(x => x.name == "gols");
        var box = row.GetComponentInChildren<TMP_InputField>();
        var slider = row.GetComponentInChildren<Slider>();
        var add = row.GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TextMeshProUGUI>().text == "Add gols");
        int had = Game.Bag.Gold;
        box.text = "12,345";
        add.onClick.Invoke();
        int typed = Game.Bag.Gold - had;
        slider.value = slider.maxValue;
        string shown = box.text;
        add.onClick.Invoke();
        int slid = Game.Bag.Gold - had - typed;
        box.text = "99999999999";
        box.onEndEdit.Invoke(box.text);
        string most = box.text;
        box.text = "";
        box.onEndEdit.Invoke(box.text);
        string least = box.text;
        Check("gols: a typed amount and the slider", typed == 12345 && slid == 1000000 && shown == 1000000.ToString("N0") && most == shown && least == "1", $"typed {typed}, slider {slid} shown as {shown}, too much becomes {most}, empty becomes {least}");
        slider.value = 2;
        Game.Bag.ChangeGold(had - Game.Bag.Gold);
        ((RectTransform)row).GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 0f;
        yield return Shot("amounts-player");

        host.Menu.ShowSection("Items");
        host.Menu.SelectItemByName("Copper Bars");
        yield return new WaitForSecondsRealtime(0.5f);
        int id = ItemCatalog.All.First(e => e.Name == "Copper Bars").Id, bars = Game.BagCount(id);
        host.Menu.GetComponentsInChildren<Transform>().First(x => x.name == "Qty").GetComponentInChildren<TMP_InputField>().text = "37";
        yield return Shot("amounts-items");
        host.Menu.GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text == "Add 37 to bag").onClick.Invoke();
        Check("items: a typed quantity", Game.BagCount(id) == bars + 37, $"{bars} -> {Game.BagCount(id)}");

        host.Menu.ShowSection("People");
        var who = People.List("All", "").First(p => Module<SocialModule>.Self.CanAddFavor(p.Id) && p.Favor < 50);
        host.Menu.SelectPerson(who.Id);
        yield return new WaitForSecondsRealtime(0.5f);
        int favour = who.Favor;
        host.Menu.GetComponentsInChildren<Transform>().First(x => x.name == "Favour").GetComponentInChildren<TMP_InputField>().text = "7";
        yield return Shot("amounts-people");
        host.Menu.GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text == "Add favour").onClick.Invoke();
        Check("favour: a typed amount", who.Favor == favour + 7, $"{who.Name}: {favour} -> {who.Favor}");
        host.Menu.Close();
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
        TestSources();
        Check("search finds items", ItemCatalog.Filter("All", "copper").Any(), string.Join(", ", ItemCatalog.Filter("All", "copper").Take(5).Select(e => e.Name)));
    }

    // Compared with what the machines and shops in this save really offer.
    private void TestSources()
    {
        var all = ItemCatalog.All.ToDictionary(e => e.Id, e => ItemSources.For(e.Id));
        var bad = all.Where(x => x.Value.Any(l => string.IsNullOrWhiteSpace(l) || l.Contains("Error_") || l.Contains("undefined"))).ToList();
        var none = ItemCatalog.All.Where(e => all[e.Id].Count == 0).ToList();
        Check("item sources read cleanly", bad.Count == 0 && none.Count < all.Count, $"{all.Count - none.Count} of {all.Count} items have a source; broken: " + string.Join("; ", bad.Take(5).Select(x => x.Key + " " + string.Join(" / ", x.Value))));
        Log("Items without a source: " + string.Join(", ", none.GroupBy(e => e.Category).Select(g => g.Key + " " + g.Count())) + ". First: " + string.Join(", ", none.Take(10).Select(e => e.Name)));

        var recipes = Module<MachineModule>.Self.typeOfConfigs.Values.SelectMany(c => c).Where(c => c.productionType == MachineProductionType.Synthetic)
            .SelectMany(m => Module<SyntheticModule>.Self.GetSyntheticConfigsByMachineIdWithOutLevel(m.id).Select(r => (Machine: m, Recipe: r))).Where(x => all.ContainsKey(x.Recipe.itemId)).ToList();
        var wrong = recipes.Where(x => !all[x.Recipe.itemId].Any(l => l.StartsWith("Made at: ") && x.Recipe.Materials.All(n => l.Contains(n.y + " " + Game.ItemName(n.x))))).ToList();
        Check("sources match what the machines offer", recipes.Count > 0 && wrong.Count == 0, $"{recipes.Count} recipes on the crafting machines; missing: " + string.Join(", ", wrong.Take(5).Select(x => Game.ItemName(x.Recipe.itemId) + " at " + Game.ItemName(x.Machine.id))));

        // The list the shop window shows, which also has goods this menu leaves out.
        int seen = 0;
        var missing = new List<string>();
        foreach (var store in Module<Pathea.StoreNs.StoreModule>.Self.GetAllStore().Where(s => !s.Islocked))
        {
            store.RefreshNewProduct();
            foreach (int id in ItemSources.InStock(store).Where(all.ContainsKey))
            {
                seen++;
                if (!ItemSources.Sold(id).Contains("Sold at: " + store.Name + ", in stock now")) missing.Add(Game.ItemName(id) + " at " + store.Name);
            }
        }
        Check("sources match the stock in the shops", seen > 0 && missing.Count == 0, $"{seen} goods in stock; missing: " + string.Join(", ", missing.Take(5)));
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
            yield return Guard(TestMove());
            if (i == targets.Count - 1) yield return Guard(TestJump());
        }
        if (!moved) Check("running really is 2x as fast", false, "no open ground at any of the places");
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

    // Opens the game's windows on a container of the largest size.
    private IEnumerator TestBigWindows()
    {
        var box = Storages.All().First(x => x.Unit is StorageUnit);
        foreach (var f in new[] { "Backpack", box.Name })
            for (int i = 0; i < Storages.MostSlots / 10; i++) Storages.SlotActions().First(x => x.Label == "Add slots: " + f).Run();
        Check("slots stop at the limit", Game.Bag.storage.SlotCount == Storages.MostSlots && box.Items.SlotCount == Storages.MostSlots, $"backpack {Game.Bag.storage.SlotCount}, {box.Name} {box.Items.SlotCount}");
        Storages.Open(box);
        yield return new WaitForSecondsRealtime(3);
        var ui = UnityEngine.Object.FindObjectOfType<Pathea.UISystemV2.UI.StorageBoxPartUI>();
        Check("storage window opens with " + Storages.MostSlots + " slots", UISystemMgr().CurStateType == Pathea.UISystemV2.UI.StateType.StorageBox, ui == null ? "no window" : string.Join("; ", new[] { ui.storageBox, ui.playerStorage }.Select(u => $"{u.name}: {u.items.Count} slots shown, pages {u.usePageMode}, {u.perPageCount} per page")));
        yield return Shot("storage-big");
        UISystemMgr().PopTo(Pathea.UISystemV2.UI.StateType.Gaming);
        yield return new WaitForSecondsRealtime(2);
        Check("free to act after the big window", Game.Blocked == null, "state " + UISystemMgr().CurStateType);
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

    // FEATURES.md in the project is a copy of this, so the list cannot drift from
    // what the menu shows.
    private void WriteFeatureList()
    {
        var text = new StringBuilder("# Features\n\nEvery switch, slider and button of Sandrock Workbench " + Plugin.Version + ", as the menu shows them. The self-test writes this list. \"Writes to save\" means that the change stays once the game saves, also without the mod. Everything else goes back to normal when you turn it off.\n\nAdded items, added slots, favour, relationship levels and skipped quest steps have buttons of their own in Items, Player, Workshop, People and Quests. Those write to the save too.\n");
        foreach (string section in Ui.Menu.Sections)
        {
            var here = Features.All.Where(f => f.Section == section).ToList();
            if (here.Count == 0) continue;
            text.Append("\n## " + section + "\n\n| Feature | Range | What it does | Writes to save |\n|---|---|---|---|\n");
            foreach (var f in here)
            {
                string range = f.Kind == FeatureKind.Slider ? f.Min + " to " + f.Max + f.Unit : f.Kind == FeatureKind.Toggle ? "On or off" : f.Kind == FeatureKind.Choice ? string.Join(", ", f.Options) : f.Stops != null ? "1 to " + f.Stops[f.Stops.Length - 1].ToString("N0") : "Button";
                text.Append("| " + f.Label + " | " + range + " | " + f.Hint + " | " + (f.WritesSave ? "Yes" : "No") + " |\n");
            }
        }
        File.WriteAllText(Path.Combine(dir, "features.md"), text.ToString());
    }

    private IEnumerator TestUi()
    {
        host.OpenForTest();
        yield return null; yield return null; yield return null;
        var mgr = Module<InputModule>.Self.Mgr;
        Check("menu takes game input", mgr.lastPeekReceiver is InputCapture, "top receiver " + mgr.lastPeekReceiver?.GetType().Name);
        Check("cursor visible", Cursor.visible, "lockState " + Cursor.lockState);
        var cut = new List<string>();
        foreach (var s in Ui.Menu.Sections)
        {
            host.Menu.ShowSection(s);
            yield return null;
            yield return Shot("section-" + s.ToLower());
            var texts = Features.All.SelectMany(f => new[] { f.Label, f.Hint }).Concat(Ui.Menu.Sections).ToList();
            cut.AddRange(host.Menu.GetComponentsInChildren<TextMeshProUGUI>().Where(l => l.isTextTruncated && texts.Contains(l.text)).Select(l => s + ": " + l.text));
        }
        WriteFeatureList();
        Check("no switch text is cut off", cut.Count == 0, string.Join("; ", cut));
        host.Menu.ShowSection("Items");
        host.Menu.SelectItemByName("Copper Bars");
        yield return new WaitForSecondsRealtime(1);
        yield return Shot("items-copper");
        host.Menu.ShowSection("People");
        host.Menu.SelectPerson(People.List("All", "")[0].Id);
        yield return null;
        yield return Shot("people-detail");
        var frame = (RectTransform)host.Menu.transform.Find("Window");
        var outside = frame.GetComponentsInChildren<Button>().Where(b => b.GetComponentInParent<ScrollRect>() == null).Where(b =>
        {
            var corners = new Vector3[4];
            ((RectTransform)b.transform).GetWorldCorners(corners);
            return corners.Any(c => !frame.rect.Contains(frame.InverseTransformPoint(c)));
        }).Select(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text).ToList();
        Check("the person panel fits the window", outside.Count == 0, string.Join(", ", outside));
        F("god").SetOn(true); F("speed").SetValue(2f);
        host.Menu.ShowSection("Settings");
        yield return null;
        host.Menu.GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text == "Turn off").onClick.Invoke();
        Check("turn everything off", !Features.All.Any(f => f.Active));
        host.Menu.Search("pen");
        yield return null; yield return null;
        var found = host.Menu.GetComponentsInChildren<TextMeshProUGUI>().Select(l => l.text).ToList();
        Check("search finds words, not parts of them", found.Any(x => x.StartsWith("Pen ")) && !found.Any(x => x.StartsWith("Experience multiplier")));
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

        // As during sandfishing, which uses the mouse with a hidden cursor.
        var mouse = UISystemMgr().UIMouseMgr;
        mouse.SetMouseOnlyHideView(true);
        host.OpenForTest();
        yield return null;
        bool seen = Cursor.visible;
        host.Menu.Close();
        yield return null;
        Check("cursor shows in the menu where the game hides it", seen && !Cursor.visible && mouse.onlyHideMouseView);
        mouse.SetMouseOnlyHideView(false);
    }

    // Pictures for the release page, at twice the size. Only runs by name.
    private IEnumerator ReleaseShots()
    {
        yield return OpenGround();
        host.OpenForTest();
        IEnumerator Take(string name)
        {
            yield return new WaitForSecondsRealtime(1);
            var corners = new Vector3[4];
            ((RectTransform)host.Menu.transform.Find("Window")).GetWorldCorners(corners);
            Log($"window {corners[0].x:0} {Screen.height - corners[2].y:0} {corners[2].x:0} {Screen.height - corners[0].y:0}");
            yield return Shot("release-" + name, 2);
            yield return new WaitForSecondsRealtime(1);
        }
        foreach (string s in new[] { "Player", "Movement", "Machines", "World", "Quests", "Travel" })
        {
            host.Menu.ShowSection(s);
            yield return Take(s.ToLower().Replace(" ", "-"));
        }
        host.Menu.ShowSection("Player");
        yield return null; yield return null;
        host.Menu.GetComponentsInChildren<Transform>().First(x => x.name == "gols").GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 0.35f;
        yield return Take("amounts");
        foreach (var (section, down) in new[] { ("World", 0f), ("Settings", 0.45f) })
        {
            host.Menu.ShowSection(section);
            yield return null; yield return null;
            host.Menu.GetComponentsInChildren<ScrollRect>().First().verticalNormalizedPosition = down;
            yield return Take(section.ToLower() + "-more");
        }
        host.Menu.ShowSection("Items");
        host.Menu.SelectItemByName("Copper Bars");
        yield return Take("items");
        host.Menu.ShowSection("People");
        host.Menu.SelectPerson(People.List("All", "").First(p => p.Name == "Pen").Id);
        yield return Take("people");
        var theme = Plugin.MenuTheme.Value;
        Plugin.MenuTheme.Value = ThemeName.Workshop;
        Theme.Use(ThemeName.Workshop);
        host.Restyle();
        yield return Take("settings-warm");
        Plugin.MenuTheme.Value = theme;
        Theme.Use(theme);
        host.Restyle();
        host.Menu.Close();
    }

    private IEnumerator Shot(string name, int size = 1)
    {
        yield return new WaitForEndOfFrame();
        string path = Path.Combine(dir, name + ".png");
        ScreenCapture.CaptureScreenshot(path, size);
        yield return null; yield return null;
        Log("screenshot " + name + ".png");
    }
}
