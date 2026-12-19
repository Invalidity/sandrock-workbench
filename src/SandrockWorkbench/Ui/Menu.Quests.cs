using System.Diagnostics;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SandrockWorkbench.Ui;

internal sealed partial class Menu
{
    private int skipArmed = -1;

    private void BuildQuests()
    {
        var body = Page("Quests", "Skip fetches a step's items or fills its count. Conversations and their choices stay yours.");
        var actions = Kit.Row(body, 8, 0, 0, 0, "Actions");
        Kit.Size(actions, h: 36);
        Kit.Button(actions.transform, "Back up all saves", () => Try("Back up all saves", () => { SaveBackup.All(out string message); Say(message); }), Kit.Look.Normal, 36);
        Kit.Button(actions.transform, "Back up save", () => Try("Back up save", () => Say(SaveBackup.Newest())), Kit.Look.Normal, 36);
        Kit.Button(actions.transform, "Open backups folder", () => Try("Open backups folder", () =>
        {
            Directory.CreateDirectory(SaveBackup.Folder);
            Process.Start(SaveBackup.Folder);
            Say("Opened the backups folder.");
        }), Kit.Look.Normal, 36);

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
            Say(plan.Risk + " Back up your save first if unsure, then click again.");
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
