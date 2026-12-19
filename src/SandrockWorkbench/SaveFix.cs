using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Pathea;
using Pathea.ArchiveNs;
using Pathea.FrameworkNs;
using Pathea.PlatformNs;

namespace SandrockWorkbench;

// Doremi's Bug Fixes 1.1.0 patches Platform.RequestSaveFile with a method that
// names SteamPlatformIO. The Epic build has no such class, so every save throws
// before it is written. Its other save patches stop the game from deleting the
// slot's old file and leave that to the broken one, so removing it is not
// enough: this replacement deletes the old file once the new one is saved.
internal static class SaveFix
{
    public const string BrokenOwner = "doremi.bugfixes";

    private static readonly MethodBase Target = AccessTools.Method(typeof(Platform), nameof(Platform.RequestSaveFile));
    internal static FieldInfo PendingOldFile;

    public static void Apply()
    {
        if (AccessTools.TypeByName("Pathea.DistributeChannelNs.SteamPlatformIO") != null) return;
        var broken = Harmony.GetPatchInfo(Target)?.Prefixes.FirstOrDefault(p => p.owner == BrokenOwner)?.PatchMethod;
        if (broken == null) return;

        PendingOldFile = broken.DeclaringType.DeclaringType?.GetField("pendingOldFile", BindingFlags.Static | BindingFlags.NonPublic);
        if (PendingOldFile == null)
        {
            Plugin.Log.LogWarning("Doremi's Bug Fixes changed its save patch; leaving it alone. Check that saving works.");
            return;
        }
        Plugin.Harmony.Unpatch(Target, broken);
        Plugin.Harmony.Patch(Target, new HarmonyMethod(typeof(SaveFix), nameof(DeleteOldAfterSave)));
        Plugin.Log.LogInfo("Replaced the save patch from Doremi's Bug Fixes, which stops all saving on this build.");
    }

    internal static void DeleteOldAfterSave(string strOwner, string strFilename, ref Platform.RequestResult callback)
    {
        var old = (string)PendingOldFile.GetValue(null);
        if (string.IsNullOrEmpty(old) || strOwner != ProjectPath.Archive) return;
        PendingOldFile.SetValue(null, null);
        if (string.Equals(old, strFilename, StringComparison.OrdinalIgnoreCase)) return;

        var original = callback;
        callback = (result, handle) =>
        {
            if (result == Platform.IOResult.Successful) Module<ArchiveMgr>.Self.Delete(old);
            original(result, handle);
        };
    }
}
