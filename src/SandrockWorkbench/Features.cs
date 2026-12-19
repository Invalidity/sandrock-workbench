using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

namespace SandrockWorkbench;

internal enum FeatureKind { Toggle, Slider, Action }

// One row in a menu section: a switch, a slider or a one-off action.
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

    public Patch(MethodBase target, string prefix = null, string postfix = null, Type owner = null)
    {
        this.target = target ?? throw new MissingMethodException("Patch target not found on this game build.");
        if (prefix != null) this.prefix = new HarmonyMethod(AccessTools.Method(owner, prefix));
        if (postfix != null) this.postfix = new HarmonyMethod(AccessTools.Method(owner, postfix));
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
        Add(PlayerFeatures.Progress);
        Add(PlayerFeatures.PermanentStats);
        Add(WorkshopFeatures.Production);
        Add(WorkshopFeatures.Materials);
        Add(WorkshopFeatures.Unlocks);
        Add(WorldFeatures.Clock);
        Add(WorldFeatures.Gathering);
        Add(WorldFeatures.Drops);
        Add(WorldFeatures.Fishing);
        if (Broken.Count > 0) Plugin.Log.LogWarning("Features unavailable on this game build: " + string.Join(", ", Broken));
    }

    // A feature group that cannot find its game hooks is left out of the menu
    // and reported, instead of stopping the whole plugin from loading.
    private static void Add(Func<IEnumerable<Feature>> build)
    {
        try { All.AddRange(build()); }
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
        foreach (var f in All)
        {
            if (f.Kind == FeatureKind.Toggle) f.SetOn(false);
            else if (f.Kind == FeatureKind.Slider) f.SetValue(f.Default);
        }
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
}
