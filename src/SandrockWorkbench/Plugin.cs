using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SandrockWorkbench.Ui;
using UnityEngine;

namespace SandrockWorkbench;

internal enum PauseMode { WholeGame, ClockOnly, Nothing }

[BepInPlugin(Guid, "Sandrock Workbench", Version)]
[BepInProcess("Sandrock.exe")]
[BepInDependency(SaveFix.BrokenOwner, BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BaseUnityPlugin
{
    public const string Guid = "invalidity.sandrock.workbench";
    public const string Version = "1.0.0";

    internal static ManualLogSource Log;
    internal static ConfigFile Cfg;
    internal static Harmony Harmony;

    internal static ConfigEntry<KeyCode> MenuKey, BackKey, MarkerKey, PinsKey;
    internal static ConfigEntry<string> Pins;
    internal static ConfigEntry<float> MenuScale, MenuOpacity;
    internal static ConfigEntry<ThemeName> MenuTheme;
    internal static ConfigEntry<bool> ShowQuickBar;
    internal static ConfigEntry<PauseMode> Pause;
    internal static ConfigEntry<string> AutoTestPlayer;

    private void Awake()
    {
        Log = Logger;
        Cfg = Config;
        Harmony = new Harmony(Guid);

        MenuKey = Config.Bind("Keys", "OpenMenu", KeyCode.Insert, "Opens and closes the Sandrock Workbench window.");
        BackKey = Config.Bind("Keys", "Back", KeyCode.Period, "During play: undoes the last jump or summon. None turns it off.");
        MarkerKey = Config.Bind("Keys", "GoToMapMarker", KeyCode.None, "During play: goes to your map marker. None turns it off.");
        PinsKey = Config.Bind("Keys", "PinnedSwitches", KeyCode.Comma, "During play: opens the pinned switches, which the number keys then change. None turns it off.");
        Pins = Config.Bind("Interface", "Pins", "", "Switches and sliders pinned to the quick bar, up to nine, separated by commas.");
        Pause = Config.Bind("Interface", "Pause", PauseMode.WholeGame, "What stops while the menu is open.");
        ShowQuickBar = Config.Bind("Interface", "QuickBar", true, "With the menu closed, list what is switched on.");
        MenuScale = Config.Bind("Interface", "Scale", 1f, new ConfigDescription("Window scale.", new AcceptableValueRange<float>(0.8f, 1.6f)));

        MenuOpacity = Config.Bind("Interface", "Opacity", 1f, new ConfigDescription("How solid the window background is.", new AcceptableValueRange<float>(0.5f, 1f)));
        MenuTheme = Config.Bind("Interface", "Theme", ThemeName.Neutral, "Colours of the window and the quick bar.");
        Theme.Use(MenuTheme.Value);

        AutoTestPlayer = Config.Bind("Dev", "AutoTestPlayer", "", "Development only. A player name here makes the plugin load that player's newest save from the title screen, run its self-test, write BepInEx\\SandrockWorkbench-test\\report.txt and quit without saving. Leave empty.");

        SaveFix.Apply();
        Features.Register();
        SandrockWorkbench.Pause.Register();

        var host = new GameObject("SandrockWorkbench");
        host.hideFlags = HideFlags.HideAndDontSave;
        DontDestroyOnLoad(host);
        host.AddComponent<Host>();

        Log.LogInfo($"Sandrock Workbench {Version} loaded. {MenuKey.Value} opens the menu.");
    }
}
