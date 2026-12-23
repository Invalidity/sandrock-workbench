using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SandrockWorkbench.Ui;

internal sealed partial class Menu
{
    private int skipArmed = -1;

    // Null shows the settings, "" the list of backups, anything else that backup.
    private string restoring;

    private void BuildRestore()
    {
        var set = SaveBackup.Sets().Find(s => s.Path == restoring);
        var body = Page("Restore a backup", "Puts a copy in an empty save slot. Your other saves stay as they are.");
        var back = Kit.Row(body, 8, 0, 0, 0, "Actions");
        Kit.Size(back, h: 36);
        Kit.Button(back.transform, set == null ? "Back to settings" : "Back to the list", () => { restoring = set == null ? null : ""; Rebuild(); }, Kit.Look.Normal, 36);
        var sets = SaveBackup.Sets();
        if (sets.Count == 0) { GroupTitle(body, "There are no backups yet."); return; }

        GroupTitle(body, set == null ? "Backups, newest first" : "Saves in the backup of " + When(set.When));
        var box = Kit.Column(body, 0, 0, "Backups");
        var back2 = box.gameObject.AddComponent<Image>();
        back2.sprite = Kit.Rounded; back2.type = Image.Type.Sliced; back2.color = Theme.Surface;
        if (set == null)
            foreach (var s in sets.Take(50))
                SettingRow(box.transform, When(s.When), s.Files.Length == 1 ? "1 save" : s.Files.Length + " saves", r =>
                    Kit.Button(r, "Show saves", () => { restoring = s.Path; Rebuild(); }, Kit.Look.Normal, 32));
        else
            foreach (var (file, info) in set.Files.Select(f => (f, SaveBackup.Read(f))).Where(x => x.Item2 != null).OrderByDescending(x => x.Item2.systemTime))
                SettingRow(box.transform, info.playerName + ", level " + info.playerLevel, "Year " + info.gameTime.Year + ", month " + info.gameTime.Month + ", day " + info.gameTime.Day + " · saved " + When(info.systemTime), r =>
                    Kit.Button(r, "Copy to an empty slot", () => Try("Restore a backup", () => Say(SaveBackup.Restore(file))), Kit.Look.Normal, 32));

        string When(System.DateTime t) => t.ToString("d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void BuildQuests()
    {
        var body = Page("Quests", "Skip fetches a step's items or fills its count, and writes to your save. Conversations stay yours.");
        var quests = Quests.Running();
        if (quests.Count == 0) { GroupTitle(body, "You have no running quests."); return; }
        foreach (var g in quests.GroupBy(q => q.Group))
        {
            GroupTitle(body, g.Key);
            foreach (var q in g) QuestRow(body, q);
        }
    }

    private void QuestRow(Transform parent, Quest q)
    {
        var plan = Quests.Plan(q.Mission);
        var bg = Kit.Box(parent, Theme.Surface, "Quest", small: true);
        Kit.Size(bg, h: 62);
        var row = bg.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(12, 8, 8, 8); row.spacing = 8;
        row.childAlignment = TextAnchor.MiddleLeft; row.childControlWidth = row.childControlHeight = true;
        row.childForceExpandWidth = row.childForceExpandHeight = false;

        var text = Kit.Column(bg.transform, 0, 0, "Text");
        Kit.Size(text, flexW: 1);
        Line(q.Name, 14, Theme.TextC, 22);
        Line(q.StepText, 12, Theme.Dim, 20);
        void Line(string s, float size, Color color, float h)
        {
            var t = Kit.Label(text.transform, s, size, color);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            Kit.Size(t, h: h);
        }

        Kit.Button(bg.transform, "Go", () => Try(q.Name, () => Say(Quests.GoTo(q))), Kit.Look.Normal, 32);
        Kit.Button(bg.transform, q.Tracked ? "Untrack" : "Track", () => Try(q.Name, () => { string s = Quests.ToggleTrack(q); Rebuild(); Say(s); }), Kit.Look.Normal, 32);
        bool armed = skipArmed == q.Id;
        Kit.Button(bg.transform, armed ? "Confirm skip" : "Skip step", () => Try(q.Name, () => SkipClicked(q)), armed ? Kit.Look.Danger : plan.Can ? Kit.Look.Normal : Kit.Look.Chip, 32);
    }

    private void SkipClicked(Quest q)
    {
        var plan = Quests.Plan(q.Mission);
        if (plan.Can && plan.Risk != null && skipArmed != q.Id)
        {
            skipArmed = q.Id;
            Rebuild();
            Say(plan.Risk + " If unsure, back up your save first under Settings, then click again.");
            return;
        }
        skipArmed = -1;
        Host.Self.StartCoroutine(Quests.Skip(q, message =>
        {
            if (Open && section == "Quests" && query.Length == 0) Rebuild();
            Say(message);
        }));
    }
}
