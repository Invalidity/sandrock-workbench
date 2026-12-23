using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

namespace SandrockWorkbench;

internal enum FeatureKind { Toggle, Slider, Action, Choice }

// One row in a menu section: a switch, a slider, a one-off action or a pick from a few options.
internal sealed class Feature
{
    public string Id, Section, Group, Label, Hint, Verb, Unit;
    public FeatureKind Kind;
    public bool WritesSave, Confirm;

    public bool On;
    public float Value, Min, Max, Step, Default;

    public Action<bool> OnToggle;
    public Action<float> OnSlide;
    public Func<string> Run;
    public string[] Options;
    public Func<int> Current;

    // For an action with an amount: where the slider stops. Any whole number up
    // to the last one can be typed.
    public int[] Stops;
    private static readonly Dictionary<string, int> amounts = new Dictionary<string, int>();
    public int Amount
    {
        get => amounts.TryGetValue(Id, out int n) ? n : (int)Default;
        set => amounts[Id] = Math.Max(1, Math.Min(Stops[Stops.Length - 1], value));
    }
    public Func<int, string> Pick;
    public Action Tick;

    public bool Active => Kind == FeatureKind.Toggle ? On : Kind == FeatureKind.Slider && Value != Default;

    public string Shown => Kind == FeatureKind.Slider ? Value.ToString(Step < 1 ? "0.0" : "0") + Unit : "";

    public void SetOn(bool on)
    {
        if (On == on) return;
        On = on;
        OnToggle?.Invoke(on);
        Features.Store(this);
    }

    public void SetValue(float v)
    {
        v = Math.Max(Min, Math.Min(Max, (float)Math.Round(v / Step) * Step));
        if (Value == v) return;
        Value = v;
        OnSlide?.Invoke(v);
        Features.Store(this);
    }
}

// A Harmony patch that is installed only while a switch needs it, so turning
// the switch off leaves the game method untouched.
internal sealed class Patch
{
    private readonly MethodBase target;
    private readonly HarmonyMethod prefix, postfix;
    private bool applied;

    public static readonly List<Patch> All = new List<Patch>();
    public MethodBase Target => target;
    // The menu group it belongs to, for the compatibility check.
    public string Group;

    public Patch(MethodBase target, string prefix = null, string postfix = null, Type owner = null)
    {
        this.target = target ?? throw new MissingMethodException("Patch target not found on this game build.");
        if (prefix != null) this.prefix = new HarmonyMethod(AccessTools.Method(owner, prefix));
        if (postfix != null) this.postfix = new HarmonyMethod(AccessTools.Method(owner, postfix));
        All.Add(this);
    }

    public void Set(bool on)
    {
        if (on == applied) return;
        if (on) Plugin.Harmony.Patch(target, prefix, postfix);
        else
        {
            if (prefix != null) Plugin.Harmony.Unpatch(target, prefix.method);
            if (postfix != null) Plugin.Harmony.Unpatch(target, postfix.method);
        }
        applied = on;
    }
}

internal static class Features
{
    public static readonly List<Feature> All = new List<Feature>();
    public static readonly List<string> Broken = new List<string>();

    public static void Register()
    {
        Add(PlayerFeatures.Survival);
        Add(PlayerFeatures.Combat);
        Add(PlayerFeatures.Movement);
        Add(PlayerFeatures.Jetpack);
        Add(PlayerFeatures.Progress);
        Add(CameraFeatures.View);
        Add(WorldFeatures.Gathering);
        Add(WorldFeatures.Drops);
        Add(WorldFeatures.Pickup);
        Add(WorldFeatures.Fishing);
        Add(PlayerFeatures.PermanentStats);
        Add(WorkshopFeatures.Production);
        Add(WorkshopFeatures.Materials);
        Add(WorkshopFeatures.Unlocks);
        Add(WorkFeatures.Costs);
        Add(WorldFeatures.Clock);
        Add(TimeFeatures.Pace);
        Add(TimeFeatures.StayUp);
        Add(TimeFeatures.Sky);
        Add(PeopleFeatures.Birthdays);
        Add(PeopleFeatures.Doors);
        Add(WorldFeatures.Shops);
        Add(WorkFeatures.Crops);
        Add(WorkFeatures.Commissions);
        Add(PeopleFeatures.Jealousy);
        Add(PeopleFeatures.Critters);
        Add(WorkFeatures.Tokens);
        if (Broken.Count > 0) Plugin.Log.LogWarning("Features unavailable on this game build: " + string.Join(", ", Broken));
    }

    // A feature group that cannot find its game hooks is left out of the menu
    // and reported, instead of stopping the whole plugin from loading.
    private static void Add(Func<IEnumerable<Feature>> build)
    {
        int features = All.Count, patches = Patch.All.Count;
        try
        {
            All.AddRange(build());
            if (All.Count > features)
                foreach (var p in Patch.All.Skip(patches)) p.Group = All[features].Section + " › " + All[features].Group;
        }
        catch (Exception e)
        {
            Broken.Add(build.Method.DeclaringType?.Name.Replace("Features", "") + " › " + build.Method.Name);
            Plugin.Log.LogError(e);
        }
    }

    // The switches of the loaded character, while it has "Remember my switches" on.
    // That choice is the file itself: no file, nothing is remembered.
    private static ConfigFile memory;
    internal static string MemoryFolder = Paths.ConfigPath;

    public static bool Remembered => memory != null;

    internal static string MemoryFile(Guid character) => Path.Combine(MemoryFolder, Plugin.Guid + "." + character + ".cfg");

    public static void Remember(Guid character, bool on)
    {
        memory = null;
        if (!on) { File.Delete(MemoryFile(character)); return; }
        var file = new ConfigFile(MemoryFile(character), false) { SaveOnConfigSet = false };
        memory = file;
        foreach (var f in All) Store(f);
        file.Save();
        file.SaveOnConfigSet = true;
    }

    // Puts a character's remembered switches back.
    public static void Recall(Guid character)
    {
        memory = null;
        if (!File.Exists(MemoryFile(character))) return;
        var file = new ConfigFile(MemoryFile(character), false) { SaveOnConfigSet = false };
        foreach (var f in All)
        {
            if (f.Kind == FeatureKind.Toggle) f.SetOn(file.Bind("Switches", f.Id, false, f.Label).Value);
            else if (f.Kind == FeatureKind.Slider) f.SetValue(file.Bind("Switches", f.Id, f.Default, f.Label).Value);
        }
        file.SaveOnConfigSet = true;
        memory = file;
    }

    internal static void Store(Feature f)
    {
        if (memory == null) return;
        if (f.Kind == FeatureKind.Toggle) memory.Bind("Switches", f.Id, false, f.Label).Value = f.On;
        else if (f.Kind == FeatureKind.Slider) memory.Bind("Switches", f.Id, f.Default, f.Label).Value = f.Value;
    }

    // For a change of character: the one that was loaded keeps what it had remembered.
    public static void AllOff()
    {
        memory = null;
        Reset();
    }

    public static void Reset()
    {
        foreach (var f in All)
        {
            if (f.Kind == FeatureKind.Toggle) f.SetOn(false);
            else if (f.Kind == FeatureKind.Slider) f.SetValue(f.Default);
        }
    }

    public const int MostPins = 9;

    public static List<Feature> Pinned =>
        Plugin.Pins.Value.Split(',').Select(id => All.Find(f => f.Id == id)).Where(f => f != null).Take(MostPins).ToList();

    public static string TogglePin(Feature f)
    {
        var pins = Pinned;
        bool had = pins.Remove(f);
        if (!had && pins.Count == MostPins) return "Nine switches are pinned already. Unpin one first.";
        if (!had) pins.Add(f);
        Plugin.Pins.Value = string.Join(",", pins.Select(p => p.Id));
        return had ? f.Label + " is no longer pinned."
            : Plugin.PinsKey.Value == UnityEngine.KeyCode.None ? f.Label + " is pinned. Set a key for Pinned switches in Settings to use it."
            : f.Label + " is pinned. During play, press " + Hotkeys.Show(Plugin.PinsKey.Value) + ", then " + pins.Count + ".";
    }

    public static void TickAll()
    {
        foreach (var f in All)
            if (f.Tick != null && f.Active) f.Tick();
    }

    public static Feature Toggle(string section, string group, string id, string label, string hint) =>
        new Feature { Section = section, Group = group, Id = id, Label = label, Hint = hint, Kind = FeatureKind.Toggle };

    public static Feature Slider(string section, string group, string id, string label, string hint, float min, float max, float step, string unit, float def = 1f) =>
        new Feature { Section = section, Group = group, Id = id, Label = label, Hint = hint, Kind = FeatureKind.Slider, Min = min, Max = max, Step = step, Unit = unit, Default = def, Value = def };

    public static Feature Action(string section, string group, string id, string label, string hint, string verb, bool writesSave, Func<string> run, bool confirm = false) =>
        new Feature { Section = section, Group = group, Id = id, Label = label, Hint = hint, Kind = FeatureKind.Action, Verb = verb, WritesSave = writesSave, Run = run, Confirm = confirm };

    public static Feature Amount(string section, string group, string id, string label, string hint, string verb, int[] stops, int def, Func<int, string> run, bool confirm = false)
    {
        var f = Action(section, group, id, label, hint, verb, true, null, confirm);
        f.Stops = stops;
        f.Default = def;
        f.Run = () => run(f.Amount);
        return f;
    }

    // A choice always writes to the save.
    public static Feature Choice(string section, string group, string id, string label, string hint, string[] options, Func<int> current, Func<int, string> pick) =>
        new Feature { Section = section, Group = group, Id = id, Label = label, Hint = hint, Kind = FeatureKind.Choice, WritesSave = true, Options = options, Current = current, Pick = pick };
}
