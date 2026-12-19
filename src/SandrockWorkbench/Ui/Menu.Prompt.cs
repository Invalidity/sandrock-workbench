using System;
using System.Collections.Generic;
using Pathea.FrameworkNs;
using Pathea.SummaryNs;
using TMPro;
using UnityEngine;

namespace SandrockWorkbench.Ui;

internal sealed partial class Menu
{
    // Characters that were already offered a backup since the game started.
    internal static readonly HashSet<Guid> BackupOffered = new HashSet<Guid>();
    private GameObject prompt;

    internal static bool OfferedHere => BackupOffered.Contains(Module<SummaryModule>.Self.GetCurPlayerGuid());

    // Every action marked "Writes to save" goes through here.
    private void BeforeWrite(string what, Action write)
    {
        if (!Game.InGame || OfferedHere) { write(); return; }

        // The status bar stays in view: it says why a backup was refused.
        var shade = Kit.Plain(window, new Color(0, 0, 0, 0.6f), "Prompt");
        Kit.Fill(shade.rectTransform, 0, Bottom, 0, 0);
        prompt = shade.gameObject;
        var box = Kit.Box(shade.transform, Theme.Surface, "Box");
        box.rectTransform.anchorMin = box.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        box.rectTransform.sizeDelta = new Vector2(540, 176);
        var col = Kit.Column(box.transform, 8, 20, "Text");
        Kit.Fill((RectTransform)col.transform);
        Kit.Size(Kit.Label(col.transform, "Back up your saves first?", 18, Theme.TextC, FontStyles.Bold), h: 26);
        Kit.Size(Kit.Label(col.transform, "\"" + what + "\" cannot be undone once the game saves. You are asked once per character each time you start the game.", 13, Theme.Dim), h: 44);

        var row = Kit.Row(col.transform, 8, 0, 0, 0, "Choices");
        Kit.Size(row, h: 36);
        Kit.Button(row.transform, "Back up and continue", () => Try("Back up and continue", () =>
        {
            if (!SaveBackup.All(out string message)) { Say(message); return; }
            Continue();
            Say("Backed up. " + status.text);
        }), Kit.Look.Primary, 36);
        Kit.Button(row.transform, "Continue without backup", Continue, Kit.Look.Normal, 36);
        Kit.Button(row.transform, "Cancel", () => { ClosePrompt(); Say("Nothing was changed."); }, Kit.Look.Ghost, 36);

        void Continue()
        {
            BackupOffered.Add(Module<SummaryModule>.Self.GetCurPlayerGuid());
            ClosePrompt();
            write();
        }
    }

    private void ClosePrompt()
    {
        if (prompt == null) return;
        prompt.SetActive(false);
        Destroy(prompt);
        prompt = null;
    }
}
