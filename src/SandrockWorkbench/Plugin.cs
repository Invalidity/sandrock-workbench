using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SandrockWorkbench;

[BepInPlugin(Guid, "Sandrock Workbench", Version)]
[BepInProcess("Sandrock.exe")]
[BepInDependency(SaveFix.BrokenOwner, BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BaseUnityPlugin
{
    public const string Guid = "invalidity.sandrock.workbench";
    public const string Version = "0.3.1";

    internal static ManualLogSource Log;
    internal static ConfigFile Cfg;
    internal static Harmony Harmony;

    internal static ConfigEntry<KeyCode> MenuKey, BackKey, MarkerKey;
    internal static ConfigEntry<float> MenuScale;
    internal static ConfigEntry<bool> KeepSwitches, PauseClock, ShowQuickBar;
    internal static ConfigEntry<string> AutoTestPlayer;

    private void Awake()
    {
        Log = Logger;
        Cfg = Config;
        Harmony = new Harmony(Guid);

        MenuKey = Config.Bind("Keys", "OpenMenu", KeyCode.Insert, "Opens and closes the Sandrock Workbench window.");
        BackKey = Config.Bind("Keys", "Back", KeyCode.Period, "During play: undoes the last jump or summon. None turns it off.");
        MarkerKey = Config.Bind("Keys", "GoToMapMarker", KeyCode.None, "During play: goes to your map marker. None turns it off.");
        PauseClock = Config.Bind("Interface", "PauseClock", true, "Stop the game clock while the menu is open. Enemies still move.");
        ShowQuickBar = Config.Bind("Interface", "QuickBar", true, "With the menu closed, list what is switched on.");
        MenuScale = Config.Bind("Interface", "Scale", 1f, new ConfigDescription("Window scale.", new AcceptableValueRange<float>(0.8f, 1.6f)));
        KeepSwitches = Config.Bind("Interface", "KeepSwitchesOn", false, "Keep switches and sliders as you left them after a restart. Off: everything starts off.");

        AutoTestPlayer = Config.Bind("Dev", "AutoTestPlayer", "", "Development only. A player name here makes the plugin load that player's newest save from the title screen, run its self-test, write BepInEx\\SandrockWorkbench-test\\report.txt and quit without saving. Leave empty.");

        SaveFix.Apply();
        Features.Register();

        var host = new GameObject("SandrockWorkbench");
        host.hideFlags = HideFlags.HideAndDontSave;
        DontDestroyOnLoad(host);
        host.AddComponent<Host>();

        Log.LogInfo($"Sandrock Workbench {Version} loaded. {MenuKey.Value} opens the menu.");
    }
}
