using System;
using System.Linq;
using BepInEx.Configuration;
using InControl;
using Pathea;
using Pathea.FrameworkNs;
using Pathea.InfoTip;
using Pathea.InputSolution;
using UnityEngine;

namespace SandrockWorkbench;

// Keys that work during play, with the menu closed.
internal static class Hotkeys
{
    public static void Update()
    {
        var bar = Host.Self.QuickBar;
        if (bar.Choosing) { bar.Keys(); return; }
        if (Pressed(Plugin.PinsKey)) { if (Game.Blocked == null) bar.Choose(); }
        else if (Pressed(Plugin.BackKey)) Run(Travel.Back);
        else if (Pressed(Plugin.MarkerKey)) Run(Travel.ToMapMarker);
    }

    private static bool Pressed(ConfigEntry<KeyCode> key) =>
        key.Value != KeyCode.None && Input.GetKeyDown(key.Value) && !Host.IsTyping(key.Value);

    private static void Run(Func<string> action)
    {
        // Keys pressed in a conversation or a game window belong to that.
        if (Game.Blocked == null) Module<InfoTipMgr>.Self.SendSimpleTip(action());
    }

    public static string Show(KeyCode key) => key switch
    {
        KeyCode.None => "Not set",
        KeyCode.Period => "Period ( . )",
        KeyCode.Comma => "Comma ( , )",
        _ => key.ToString()
    };

    // What already uses this key, in the game's current bindings or here.
    public static string UsedBy(KeyCode key, ConfigEntry<KeyCode> except)
    {
        foreach (var (entry, name) in new[] { (Plugin.MenuKey, "Open menu"), (Plugin.BackKey, "Back"), (Plugin.MarkerKey, "Go to map marker"), (Plugin.PinsKey, "Pinned switches") })
            if (entry != except && entry.Value == key) return "Workbench's " + name;

        string wanted = key.ToString().Replace("Alpha", "Key").Replace("Keypad", "Pad");
        foreach (var set in Module<InputModule>.Self.Mgr.actionSets.OfType<GamingActionSet>())
            foreach (GamingInputKeyMouse action in Enum.GetValues(typeof(GamingInputKeyMouse)))
            {
                var bound = set.GetAction(action);
                if (bound == null) continue;
                foreach (var b in bound.UnfilteredBindings.OfType<KeyBindingSource>())
                    if (b.Control.IncludeCount > 0 && string.Equals(b.Control.GetInclude(0).ToString(), wanted, StringComparison.OrdinalIgnoreCase))
                        return "the game's " + System.Text.RegularExpressions.Regex.Replace(action.ToString(), "(?<=[a-z])(?=[A-Z0-9])", " ");
            }
        return Compatibility.KeyUser(key);
    }
}
