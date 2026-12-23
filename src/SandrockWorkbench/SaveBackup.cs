using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using Pathea.ArchiveNs;
using Pathea.FrameworkNs;
using Pathea.PlatformNs;
using Pathea.SummaryNs;
using Pathea;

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

    // One press of a backup button: a dated folder, or a single file.
    public sealed class Set
    {
        public string Path;
        public DateTime When;
        public string[] Files;
    }

    public static List<Set> Sets()
    {
        var sets = new List<Set>();
        if (!Directory.Exists(Folder)) return sets;
        foreach (string dir in Directory.GetDirectories(Folder)) Add(dir, Directory.GetFiles(dir, "*.save"));
        foreach (string file in Directory.GetFiles(Folder, "*.save")) Add(file, new[] { file });
        return sets.OrderByDescending(s => s.When).ToList();

        // Folders of an unfinished backup, or that someone put here, have no date.
        void Add(string path, string[] files)
        {
            string name = Path.GetFileName(path);
            if (files.Length > 0 && name.Length >= 17 && !name.EndsWith(".partial")
                && DateTime.TryParseExact(name.Substring(0, 17).Replace('_', ' '), "yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                sets.Add(new Set { Path = path, When = when, Files = files });
        }
    }

    // What the game's own load window reads from a save. Null when it cannot be read.
    public static Summary Read(string file)
    {
        Summary summary = null;
        using (var stream = File.OpenRead(file))
            Singleton<Serializer>.Instance.FetchData(stream, Summary.ArchiveKey, r =>
            {
                r.ReadInt32();
                summary = SummaryModule.LoadSummary(r.CreateSubReader().ReadBytes());
            });
        return summary;
    }

    // Copies a backup into an empty manual slot of its character, so no save is
    // replaced. The game runs meanwhile, so the cloud sync sees it as a new save.
    public static string Restore(string file)
    {
        if (Platform.Instance.IsIOBusy(false)) return "The game is saving. Try again in a moment.";
        var summary = Read(file);
        if (summary == null) return "This backup cannot be read.";
        var player = Module<SummaryModule>.Self.GetPlayerSummarys().Find(p => p.Id == summary.playerIdentity);
        int slot = player == null ? 0 : Array.FindIndex(player.manualSlots, s => string.IsNullOrEmpty(s.fileName));
        if (slot < 0) return summary.playerName + " has no empty save slot. Delete a save in the game's load window first.";
        string name = Path.GetFileName(file);
        if (Path.GetDirectoryName(file) == Folder) name = name.Substring(18);
        // The part before the first underscore says which slot the save is in.
        name = slot + name.Substring(name.IndexOf('_'));
        string listed = Module<ArchiveMgr>.Self.GetFileNames().Select(Find).FirstOrDefault(f => f != null);
        if (listed == null) return "Save the game once first, so there is a folder to restore to.";
        File.Copy(file, Path.Combine(Path.GetDirectoryName(listed), name));
        Module<ArchiveMgr>.Self.RequestFileNames();
        return "Copied to save slot " + (slot + 1) + " of " + summary.playerName + ". Load it from the game's load window. Nothing was replaced.";
    }

    private static string Find(string fileName) =>
        Directory.GetFiles(ProjectPath.Archive, "*.save", SearchOption.AllDirectories).FirstOrDefault(f => Path.GetFileName(f) == fileName);
}
