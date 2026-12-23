using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SandrockWorkbench.Ui;

internal sealed partial class Menu
{
    private string peopleFilter = "All", peopleQuery = "";
    private List<Person> peopleRows = new List<Person>();
    private int selectedPerson = -1;
    private bool maxConfirm;
    private VirtualList peopleList;

    private sealed class PersonRow : MonoBehaviour
    {
        public TextMeshProUGUI Name, Where, Tier; public Hover Hover; public int Index;
    }

    public void SelectPerson(int id)
    {
        selectedPerson = id;
        maxConfirm = false;
        peopleList?.Rebind();
        RefreshPersonDetail();
    }

    private void BuildPeople()
    {
        var col = Kit.Column(content, 10, 20, "People");
        Kit.Fill((RectTransform)col.transform);
        Kit.Size(Kit.Label(col.transform, "People", 20, Theme.TextC, FontStyles.Bold), h: 30);
        FeatureBox(col.transform, Features.All.Where(f => f.Section == "People"));
        var filterRow = Kit.Row(col.transform, 8, 0, 0, 0, "Filter");
        Kit.Size(filterRow, h: 36);
        var filter = Kit.Input(filterRow.transform, "Filter by name", v => { peopleQuery = v.Trim(); RefreshPeople(); });
        filter.SetTextWithoutNotify(peopleQuery);
        var chips = Kit.Row(col.transform, 6, 0, 0, 0, "Filters");
        Kit.Size(chips, h: 30);
        foreach (var f in People.Filters)
        {
            string name = f;
            Kit.Button(chips.transform, f, () => { peopleFilter = name; Rebuild(); }, peopleFilter == f ? Kit.Look.ChipOn : Kit.Look.Chip, 28, 12);
        }
        var holder = Kit.Rect("ListHolder", col.transform);
        Kit.Size(holder, flexH: 1, flexW: 1);
        peopleList = VirtualList.Create(holder, 44, MakePersonRow, BindPersonRow);
        Kit.Fill((RectTransform)peopleList.transform);
        RefreshPeople();
        BuildPersonDetail();
    }

    private void RefreshPeople()
    {
        peopleRows = People.List(peopleFilter, peopleQuery);
        peopleList?.SetCount(peopleRows.Count);
        Say(peopleRows.Count + " people");
    }

    private RectTransform MakePersonRow(Transform parent)
    {
        var bg = Kit.Box(parent, Color.clear, "PersonRow", small: true);
        var row = bg.gameObject.AddComponent<PersonRow>();
        row.Hover = bg.gameObject.AddComponent<Hover>();
        var btn = bg.gameObject.AddComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(() => SelectPerson(peopleRows[row.Index].Id));
        var h = bg.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.padding = new RectOffset(12, 12, 6, 6); h.spacing = 12;
        h.childAlignment = TextAnchor.MiddleLeft; h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = false;
        TextMeshProUGUI Cell(float size, Color color, float w, TextAlignmentOptions align)
        {
            var t = Kit.Label(bg.transform, "", size, color);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.alignment = align;
            if (w > 0) Kit.Size(t, w); else Kit.Size(t, flexW: 1);
            return t;
        }
        row.Name = Cell(14, Theme.TextC, 0, TextAlignmentOptions.MidlineLeft);
        row.Where = Cell(12, Theme.Dim, 130, TextAlignmentOptions.MidlineLeft);
        row.Tier = Cell(12, Theme.Dim, 170, TextAlignmentOptions.MidlineRight);
        return bg.rectTransform;
    }

    private void BindPersonRow(RectTransform rt, int index)
    {
        var row = rt.GetComponent<PersonRow>();
        var p = peopleRows[index];
        row.Index = index;
        row.Name.text = p.Name;
        row.Where.text = p.Where;
        row.Tier.text = peopleFilter == "Birthdays" ? p.Birthday + "  ·  " + InDays(p.DaysToBirthday) : p.Tier + "  ·  " + p.Favor;
        bool sel = selectedPerson == p.Id;
        row.Hover.Set(sel ? Theme.Selected : Color.clear, sel ? Theme.Selected : Theme.Hover);
    }

    private static string InDays(int days) => days == 0 ? "today" : days == 1 ? "tomorrow" : "in " + days + " days";

    private void RefreshPersonDetail()
    {
        if (section != "People" || query.Length > 0) return;
        Kit.Clear(detail);
        BuildPersonDetail();
    }

    private void BuildPersonDetail()
    {
        var col = Kit.Column(detail, 10, 20, "PersonDetail");
        Kit.Fill((RectTransform)col.transform);
        var p = People.List("All", "").FirstOrDefault(x => x.Id == selectedPerson);
        if (p == null)
        {
            Kit.Size(Kit.Label(col.transform, "Pick a person to summon, visit or talk to them.", 13, Theme.Dim), h: 40);
            return;
        }
        Kit.Size(Kit.Label(col.transform, p.Name, 18, Theme.TextC, FontStyles.Bold), h: 26);
        Kit.Size(Kit.Label(col.transform, p.Tier + " · favour " + p.Favor, 12, Theme.Dim), h: 18);
        Kit.Size(Kit.Label(col.transform, p.Where + (p.Npc.HasBirthday() ? " · birthday " + p.Birthday : ""), 12, Theme.Dim), h: 18);

        Transform Pair(string name)
        {
            var pair = Kit.Row(col.transform, 6, 0, 0, 0, name);
            Kit.Size(pair, h: 36);
            return pair.transform;
        }
        void Act(Transform row, string label, Action run, Kit.Look look = Kit.Look.Normal) =>
            Kit.Size(Kit.Button(row, label, () => Try(p.Name, run), look, 36), flexW: 1);

        var visit = Pair("Visit");
        Act(visit, "Summon here", () => Done(People.Summon(p)), Kit.Look.Primary);
        Act(visit, "Go to them", () => Done(People.GoTo(p)));
        var meet = Pair("Meet");
        Act(meet, "Talk", () => OpenWith(People.TooFar(p), () => People.Talk(p)));
        Act(meet, "Give a gift", () => OpenWith(People.TooFar(p) ?? People.CannotGift(p), () => People.Gift(p)));
        Kit.Size(Kit.Label(col.transform, "Their schedule may walk them back. Don't summon people who are in a quest scene.", 12, Theme.Dim), h: 36);

        BuildGifts(col.transform, p);

        GroupTitle(col.transform, "Relationship  " + Theme.Tag(Theme.Warn) + "Writes to save</color>");
        var row = Kit.Row(col.transform, 6, 0, 0, 0, "Favour");
        Kit.Size(row, h: 34);
        // The panel has no room for the slider.
        AmountControl(row.transform, new[] { 10, 25, 50, 100, 250, 500, 1000 }, favour, n => favour = n, slides: false);
        Kit.Size(Kit.Button(row.transform, "Add favour", () => Try(p.Name, () => BeforeWrite("Add favour with " + p.Name, () => Done(People.AddFavor(p, favour)))), Kit.Look.Normal, 34), flexW: 1);
        Kit.Size(Kit.Button(row.transform, maxConfirm ? "Confirm max" : "Max", () => Try(p.Name, () =>
        {
            if (maxConfirm || !OfferedHere)
            {
                maxConfirm = false;
                BeforeWrite("Max favour with " + p.Name, () => Done(People.MaxFavor(p)));
                return;
            }
            maxConfirm = true;
            RefreshPersonDetail();
            Say("Raises " + p.Name + " to the top of the current relationship. Click again to confirm.");
        }), maxConfirm ? Kit.Look.Danger : Kit.Look.Normal, 34), flexW: 1);
        var levels = Kit.Row(col.transform, 6, 0, 0, 0, "Levels");
        Kit.Size(levels, h: 34);
        LevelButton(levels.transform, p, "Lower level", -1);
        LevelButton(levels.transform, p, "Raise level", 1);
    }

    private static void BuildGifts(Transform parent, Person p)
    {
        GroupTitle(parent, "Best gifts today");
        var list = Kit.Scroll(parent, out var body, 0, 0);
        Kit.Size(list, h: 120, flexH: 1);
        if (GiftGuide.StoryRule(p)) Kit.Size(Kit.Label(body, "A story rule decides " + p.Name + "'s gifts right now, so these can be wrong.", 12, Theme.Warn), h: 34);
        var gifts = GiftGuide.For(p);
        if (gifts.Count == 0) Kit.Size(Kit.Label(body, p.Name + " takes no gifts.", 12, Theme.Dim), h: 20);
        void Rows(string title, IEnumerable<GiftWorth> rows)
        {
            var some = rows.Take(5).ToList();
            if (some.Count == 0) return;
            Kit.Size(Kit.Label(body, title, 12, Theme.Dim), h: 20);
            foreach (var g in some)
                Kit.Size(Kit.Label(body, g.Item.Name + "  " + Theme.Tag(Theme.Dim) + "<size=11>" + GiftGuide.KindName(g.Kind) + "</size></color>  +" + g.Favour, 13), h: 20);
        }
        Rows("From what you own", gifts.Where(g => g.Owned > 0));
        Rows("Of everything", gifts);
    }

    private int favour = 100;

    private void LevelButton(Transform row, Person p, string label, int step) =>
        Kit.Size(Kit.Button(row, label, () => Try(p.Name, () => BeforeWrite(label + " with " + p.Name, () => Done(People.StepLevel(p, step)))), Kit.Look.Normal, 34), flexW: 1);

    private void Done(string message)
    {
        if (section == "People" && query.Length == 0) { peopleList?.Rebind(); RefreshPersonDetail(); }
        Say(message);
    }

    // Closes the menu and hands over to one of the game's windows, unless there
    // is a reason it would not work.
    private void OpenWith(string problem, Action open)
    {
        problem = Game.Blocked ?? problem;
        if (problem != null) { Say(problem); return; }
        Host.Self.CloseThen(open);
    }

    private void Try(string what, Action run)
    {
        try { run(); }
        catch (Exception e)
        {
            Plugin.Log.LogError(e);
            Say(what + ": that failed. " + e.Message);
        }
    }
}
