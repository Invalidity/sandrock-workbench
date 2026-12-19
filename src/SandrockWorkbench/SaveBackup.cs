using System;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using Pathea.ArchiveNs;
using Pathea.FrameworkNs;
using Pathea.PlatformNs;
using Pathea.SummaryNs;

namespace SandrockWorkbench;

internal static class SaveBackup
{
    // Outside the game's save folder, where the Epic cloud sync would overwrite
    // or restore it.
    public static string Folder => Path.Combine(Paths.BepInExRootPath, "SandrockWorkbench-backups");

    public static string Newest()
    {
        var slot = Module<SummaryModule>.Self.GetCurPlayerSummary()?.GetNewestSlot();
        if (string.IsNullOrEmpty(slot?.fileName)) return "This character has no save yet. Save the game first.";
        string source = Find(slot.fileName);
        if (source == null) return "The save file " + slot.fileName + " is not on disk. Save the game first.";
        Directory.CreateDirectory(Folder);
        File.Copy(source, Path.Combine(Folder, DateTime.Now.ToString("yyyy-MM-dd HHmmss ") + slot.fileName));
        return "Copied your newest save, from " + File.GetLastWriteTime(source).ToString("d MMM HH:mm", CultureInfo.InvariantCulture) + ", to BepInEx\\SandrockWorkbench-backups.";
    }

    // Every save of every character on this account. False when nothing was
    // copied; the message then says why.
    public static bool All(out string message)
    {
        // The game replaces a slot by writing the new file and then deleting the
        // old one, so a copy taken in between would hold both.
        if (Platform.Instance.IsIOBusy(false)) { message = "The game is saving. Try again in a moment."; return false; }
        string listed = Module<ArchiveMgr>.Self.GetFileNames().Select(Find).FirstOrDefault(f => f != null);
        if (listed == null) { message = "There are no saves to back up yet. Save the game first."; return false; }
        var saves = Directory.GetFiles(Path.GetDirectoryName(listed), "*.save");

        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture), name = stamp;
        for (int n = 2; Directory.Exists(Path.Combine(Folder, name)); n++) name = stamp + "-" + n;
        string done = Path.Combine(Folder, name), partial = done + ".partial";
        Directory.CreateDirectory(partial);
        try
        {
            // Not sorted by account: the extra folders would push some paths
            // past the 260 characters Windows allows.
            foreach (string save in saves) File.Copy(save, Path.Combine(partial, Path.GetFileName(save)));
            Directory.Move(partial, done);
        }
        catch
        {
            Directory.Delete(partial, true);
            throw;
        }
        message = "Copied all " + saves.Length + " saves (" + saves.Sum(f => new FileInfo(f).Length) / 1048576 + " MB) to SandrockWorkbench-backups\\" + name + ".";
        return true;
    }

    private static string Find(string fileName) =>
        Directory.GetFiles(ProjectPath.Archive, "*.save", SearchOption.AllDirectories).FirstOrDefault(f => Path.GetFileName(f) == fileName);
}
