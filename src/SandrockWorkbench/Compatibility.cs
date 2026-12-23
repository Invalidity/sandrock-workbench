using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SandrockWorkbench;

// What other installed mods share with Workbench: game methods and keys.
internal static class Compatibility
{
    public const string TestedGame = "1.4.2.1";

    // For the first save loaded after the game starts. Null on the tested version.
    public static string Warning(string version) =>
        Tested(version) ? null : "Sandrock Workbench was tested on game version " + TestedGame + ", not on this one. Back up your saves before you use it.";

    private static bool Tested(string version) => version.TrimStart('V', 'v').StartsWith(TestedGame, StringComparison.Ordinal);

    public static bool TestedVersion => Tested(Pathea.Version.GetDetailString());

    // Menu groups whose game methods another mod changes too. Both changes
    // then apply, so effects can add up or cancel out.
    public static List<string> Shared() =>
        Patch.All.Where(p => p.Group != null)
            .SelectMany(p => Others(p.Target).Select(o => (p.Group, Mod: ModName(o))))
            .Distinct().GroupBy(x => x.Group).Select(g => g.Key + ": " + string.Join(", ", g.Select(x => x.Mod))).ToList();

    private static IEnumerable<HarmonyLib.Patch> Others(System.Reflection.MethodBase target)
    {
        var info = Harmony.GetPatchInfo(target);
        return info == null ? Enumerable.Empty<HarmonyLib.Patch>()
            : info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).Where(x => x.owner != Plugin.Guid);
    }

    // A patch's owner is usually the mod's own ID. Some mods leave it to Harmony,
    // which makes one up, so then the file the patch comes from tells.
    private static string ModName(HarmonyLib.Patch patch)
    {
        if (Chainloader.PluginInfos.TryGetValue(patch.owner, out var info)) return info.Metadata.Name;
        var from = patch.PatchMethod.DeclaringType?.Assembly;
        var mod = Chainloader.PluginInfos.Values.FirstOrDefault(i => !(i.Instance is null) && i.Instance.GetType().Assembly == from && i.Metadata.GUID != Plugin.Guid);
        return mod == null ? patch.owner : mod.Metadata.Name;
    }

    // The other mod's setting that uses this key, or null. Only sees keys a mod
    // keeps in its BepInEx settings.
    public static string KeyUser(KeyCode key)
    {
        foreach (var info in Chainloader.PluginInfos.Values)
        {
            // The game destroys the object plugins sit on. Unity then calls them
            // null, but their settings are still there.
            if (info.Metadata.GUID == Plugin.Guid || info.Instance is null) continue;
            foreach (var setting in info.Instance.Config)
            {
                object value = setting.Value.BoxedValue;
                if (value is KeyCode k && k == key || value is KeyboardShortcut s && s.MainKey == key && !s.Modifiers.Any())
                    return info.Metadata.Name + "'s " + setting.Key.Key;
            }
        }
        return null;
    }
}
