using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SandrockWorkbench;

internal enum PauseMode { WholeGame, ClockOnly, Nothing }

[BepInPlugin(Guid, "Sandrock Workbench", Version)]
[BepInProcess("Sandrock.exe")]
[BepInDependency(SaveFix.BrokenOwner, BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BaseUnityPlugin
{
    public const string Guid = "invalidity.sandrock.workbench";
    public const string Version = "0.4.0";

    internal static ManualLogSource Log;
    internal static ConfigFile Cfg;
    internal static Harmony Harmony;

    internal static ConfigEntry<KeyCode> MenuKey, BackKey, MarkerKey;
    internal static ConfigEntry<float> MenuScale;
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
        Pause = Config.Bind("Interface", "Pause", PauseMode.WholeGame, "What stops while the menu is open.");
        ShowQuickBar = Config.Bind("Interface", "QuickBar", true, "With the menu closed, list what is switched on.");
        MenuScale = Config.Bind("Interface", "Scale", 1f, new ConfigDescription("Window scale.", new AcceptableValueRange<float>(0.8f, 1.6f)));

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
