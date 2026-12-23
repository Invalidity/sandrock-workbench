using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using Pathea;
using Pathea.DistributeChannelNs;
using Pathea.FrameworkNs;
using Pathea.ItemNs;
using Pathea.SummaryNs;
using Pathea.UISystemV2.UIUtil;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SandrockWorkbench.Ui;

internal sealed partial class Menu : MonoBehaviour
{
    // Stays true for the rest of the frame that ends a capture: that key press
    // must not also close the menu.
    public static bool CapturingKey => capturing != null || Time.frameCount == capturedFrame;
    private static ConfigEntry<KeyCode> capturing;
    private static int capturedFrame = -1;

    internal static readonly string[] Sections = { "Player", "Movement", "Items", "People", "Travel", "Quests", "Machines", "World", "Settings" };
    private const float W = 1120, H = 660, Top = 56, Bottom = 36, RailW = 184, DetailW = 340;

    public bool Open { get; private set; }

    private readonly InputCapture capture = new InputCapture();
    private RectTransform window, content, detail, rail;
    private Image detailLine;
    private TextMeshProUGUI status;
    private TMP_InputField search;
    private string section = "Player", query = "";
    private TextMeshProUGUI pausedNote;
    private bool openedFree;

    // Items section state
    private string itemCategory = "All", itemFilter = "";
    private List<ItemEntry> itemRows = new List<ItemEntry>();
    private ItemEntry selectedItem;
    private int qty = 10;
    private GradeType grade = GradeType.Grade_0;
    private int questConfirmId = -1;
    private VirtualList itemList;
    private bool ownedOnly;
    private Dictionary<int, int> owned = new Dictionary<int, int>();

    private List<Place> placesCache;
    private float placesAt;

    public static Menu Create(Transform host)
    {
        var root = new GameObject("SandrockWorkbenchCanvas", typeof(RectTransform));
        root.transform.SetParent(host, false);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        root.AddComponent<GraphicRaycaster>();
        var m = root.AddComponent<Menu>();
        m.Build();
        root.SetActive(false);
        return m;
    }

    public void Show()
    {
        gameObject.SetActive(true);
        Open = true;
        capture.Hold();
        openedFree = Game.Blocked == null;
        ShowPause();
        window.localScale = Vector3.one * Plugin.MenuScale.Value;
        Say(Game.InGame ? "The game ignores your keys and mouse until you close the menu." : "Load a save first. Settings works now.");
        Rebuild();
    }

    public void Close()
    {
        Open = false;
        capturing = null;
        ClosePrompt();
        capture.Release();
        gameObject.SetActive(false);
    }

    private void ShowOpacity()
    {
        var c = Theme.Panel;
        c.a = Plugin.MenuOpacity.Value;
        window.GetComponent<Image>().color = c;
    }

    private void ShowPause() => pausedNote.text =
        !Game.InGame || Plugin.Pause.Value == PauseMode.Nothing ? "Game input paused"
        : Plugin.Pause.Value == PauseMode.WholeGame ? "Game paused"
        : "Clock and input paused. Enemies still move";

    private void OnDestroy() => capture.Release();

    public void Say(string text) { if (status) status.text = text; }

    public void ShowSection(string s) { restoring = null; section = s; query = ""; search.SetTextWithoutNotify(""); Rebuild(); }

    public void Search(string q) { search.text = q; }

    public void SelectItemByName(string name)
    {
        var e = ItemCatalog.All.FirstOrDefault(i => i.Name == name);
        if (e != null) SelectItem(e);
    }

    private void Update()
    {
        // A conversation or cutscene that starts under the menu takes over.
        if (openedFree && Game.InGame && !Game.Loading && Game.Blocked != null) { Close(); return; }

        if (capturing == null || !Input.anyKeyDown) return;
        foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
        {
            if (k < KeyCode.Backspace || k >= KeyCode.Mouse0 || !Input.GetKeyDown(k)) continue;
            string message = BindKey(capturing, k);
            capturing = null;
            capturedFrame = Time.frameCount;
            Rebuild();
            Say(message);
            return;
        }
    }

    // Escape cancels. Delete clears a key, except the one that opens the menu.
    public static string BindKey(ConfigEntry<KeyCode> entry, KeyCode key)
    {
        if (key == KeyCode.Escape) return "Key change cancelled.";
        if (key == KeyCode.Delete && entry != Plugin.MenuKey) { entry.Value = KeyCode.None; return "Key cleared."; }
        string user = Hotkeys.UsedBy(key, entry);
        if (user != null) return Hotkeys.Show(key) + " is already " + user + ". Pick another key.";
        entry.Value = key;
        return "Now set to " + Hotkeys.Show(key) + ".";
    }


    private void Build()
    {
        var dim = Kit.Plain(transform, new Color(0, 0, 0, 0.35f), "Dim");
        Kit.Fill(dim.rectTransform);

        var win = Kit.Box(transform, Theme.Panel, "Window");
        var ol = win.gameObject.AddComponent<Outline>();
        ol.effectColor = Theme.Line; ol.effectDistance = new Vector2(1, -1);
        window = win.rectTransform;
        ShowOpacity();
        window.sizeDelta = new Vector2(W, H);

        var top = Kit.Row(window, 16, 16, 16, 10, "TopBar");
        Place(top.transform as RectTransform, 0, H - Top, W, Top);
        var title = Kit.Label(top.transform, "Sandrock Workbench", 15, Theme.TextC, FontStyles.Bold);
        title.textWrappingMode = TextWrappingModes.NoWrap;
        Kit.Size(title, 168, 36);
        search = Kit.Input(top.transform, "Search items, people, places, quests, storage and switches", v => { query = v.Trim(); Rebuild(); });
        Kit.Button(top.transform, "Close", Close, Kit.Look.Ghost, 36);

        Line(0, H - Top - 1, W, 1);
        Line(0, Bottom, W, 1);
        Line(RailW, Bottom, 1, H - Top - Bottom);

        var railCol = Kit.Column(window, 2, 8, "Rail");
        rail = (RectTransform)railCol.transform;
        Place(rail, 0, Bottom, RailW, H - Top - Bottom);

        var bottom = Kit.Row(window, 16, 16, 16, 0, "StatusBar");
        Place(bottom.transform as RectTransform, 0, 0, W, Bottom);
        status = Kit.Label(bottom.transform, "", 12);
        status.textWrappingMode = TextWrappingModes.NoWrap;
        Kit.Size(status, flexW: 1, h: Bottom);
        pausedNote = Kit.Label(bottom.transform, "", 12, Theme.Dim);
        pausedNote.textWrappingMode = TextWrappingModes.NoWrap;
        pausedNote.alignment = TextAlignmentOptions.MidlineRight;
        Kit.Size(pausedNote, 250, Bottom);

        content = Kit.Rect("Content", window);
        detail = Kit.Rect("Detail", window);
        detailLine = Kit.Plain(window, Theme.Line, "DetailLine");
        Place(detail, W - DetailW, Bottom, DetailW, H - Top - Bottom);
        Place(detailLine.rectTransform, W - DetailW, Bottom, 1, H - Top - Bottom);
    }

    private void Line(float x, float y, float w, float h) => Place(Kit.Plain(window, Theme.Line, "Line").rectTransform, x, y, w, h);

    private static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    private void Rebuild()
    {
        BuildRail();
        Kit.Clear(content);
        Kit.Clear(detail);
        itemList = null;
        peopleList = null;
        maxConfirm = false;
        if (section != "Quests" || query.Length > 0) skipArmed = -1;
        bool searching = query.Length > 0;
        bool withDetail = !searching && Game.InGame && (section == "Items" || section == "People");
        Place(content, RailW + 1, Bottom + 1, W - RailW - 1 - (withDetail ? DetailW : 0), H - Top - Bottom - 2);
        detail.gameObject.SetActive(withDetail);
        detailLine.gameObject.SetActive(withDetail);

        if (searching) { BuildSearch(); return; }
        if (!withDetail) Say(Game.InGame || section == "Settings" ? SectionHint(section) : "Load a save to use " + section + ".");
        if (section != "Settings" && !Game.InGame) { Message("Load a save first. " + section + " works once you are in the game."); return; }
        switch (section)
        {
            case "Player": BuildFeatures("Player"); break;
            case "Movement": BuildFeatures("Movement"); break;
            case "Items": BuildItems(); break;
            case "People": BuildPeople(); break;
            case "Travel": BuildTravel(); break;
            case "Quests": BuildQuests(); break;
            case "Machines": BuildFeatures("Machines"); break;
            case "World": BuildFeatures("World"); break;
            case "Settings": BuildSettings(); break;
        }
    }

    private static string SectionHint(string s) => s switch
    {
        "Player" or "Movement" or "Machines" or "World" => "Switches apply at once. Turn one off to return to normal.",
        "Quests" => "Go visits the quest's markers one after the other.",
        "Travel" => Travel.BackStack.Count == 0 ? "Pick a place to go there." : "Back returns you to " + Travel.BackStack[Travel.BackStack.Count - 1].Label + ".",
        _ => "Changes are saved at once."
    };

    private void BuildRail()
    {
        Kit.Clear(rail);
        foreach (var s in Sections)
        {
            string id = s;
            var b = Kit.Button(rail, s, () => { section = id; query = ""; search.SetTextWithoutNotify(""); Rebuild(); },
                query.Length == 0 && section == s ? Kit.Look.NavOn : Kit.Look.Nav, 36, 14);
            Kit.Size(b, h: 36);
        }
        Kit.Size(Kit.Rect("Spacer", rail), flexH: 1);
        var v = Kit.Label(rail, "v" + Plugin.Version, 12, Theme.Dim);
        Kit.Size(v, h: 24);
    }

    private void Message(string text)
    {
        var t = Kit.Label(content, text, 14, Theme.Dim);
        Kit.Fill(t.rectTransform, 24, 24, 24, 24);
        t.alignment = TextAlignmentOptions.TopLeft;
    }

    private RectTransform Page(string heading, string note)
    {
        var sr = Kit.Scroll(content, out var body, 8, 20);
        Kit.Fill((RectTransform)sr.transform);
        var h = Kit.Label(body, heading, 20, Theme.TextC, FontStyles.Bold);
        Kit.Size(h, h: 30);
        if (note != null)
        {
            var n = Kit.Label(body, note, 13, Theme.Dim);
            Kit.Size(n, h: 22);
        }
        return body;
    }

    private static TextMeshProUGUI GroupTitle(Transform parent, string text)
    {
        var t = Kit.Label(parent, text, 12, Theme.Dim, FontStyles.Bold);
        Kit.Size(t, h: 26);
        t.alignment = TextAlignmentOptions.BottomLeft;
        return t;
    }


    private void BuildFeatures(string sec)
    {
        var body = Page(sec, "Switches undo cleanly when turned off. Actions marked \"Writes to save\" stay once the game saves.");
        foreach (var g in Features.All.Where(f => f.Section == sec).GroupBy(f => f.Group))
        {
            GroupTitle(body, g.Key);
            FeatureBox(body, g);
        }
        if (sec == "Player") { GroupTitle(body, "Backpack and storage slots"); FeatureBox(body, Storages.SlotActions()); }
    }

    private void FeatureBox(Transform parent, IEnumerable<Feature> features)
    {
        var box = Kit.Column(parent, 0, 0, "Group");
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.sprite = Kit.Rounded; boxImg.type = Image.Type.Sliced; boxImg.color = Theme.Surface;
        foreach (var f in features) FeatureRow(box.transform, f);
    }

    private void FeatureRow(Transform parent, Feature f)
    {
        var row = Kit.Row(parent, 16, 16, 12, 6, f.Id);
        Kit.Size(row, h: 58);
        var text = Kit.Column(row.transform, 0, 0, "Text");
        Kit.Size(text, flexW: 1);
        var label = Kit.Label(text.transform, f.Label + (f.WritesSave ? "  <size=11>" + Theme.Tag(Theme.Warn) + "Writes to save</color></size>" : ""), 14);
        label.textWrappingMode = TextWrappingModes.NoWrap;
        Kit.Size(label, h: 22);
        var hint = Kit.Label(text.transform, f.Hint, 12, Theme.Dim);
        hint.textWrappingMode = TextWrappingModes.NoWrap;
        Kit.Size(hint, h: 18);

        if (f.Kind == FeatureKind.Toggle || f.Kind == FeatureKind.Slider) PinButton(row.transform, f);
        switch (f.Kind)
        {
            case FeatureKind.Toggle:
                Kit.Switch(row.transform, f.On, on => { f.SetOn(on); Say(f.Label + (on ? " on" : " off, back to normal")); });
                break;
            case FeatureKind.Slider:
                var shown = Kit.Label(row.transform, f.Shown, 14);
                shown.alignment = TextAlignmentOptions.MidlineRight;
                Kit.Slider(row.transform, f.Min, f.Max, f.Value, v => { f.SetValue(v); shown.text = f.Shown; Say(f.Label + ": " + f.Shown + (f.Active ? "" : " (normal)")); });
                shown.transform.SetAsLastSibling();
                Kit.Size(shown, 52, 26);
                break;
            case FeatureKind.Action:
                Action calm = null;
                if (f.Stops != null) AmountControl(row.transform, f.Stops, f.Amount, n => { f.Amount = n; calm(); });
                calm = ActionButton(row.transform, f, () => hint.text = f.Hint);
                break;
            case FeatureKind.Choice:
                int now = f.Current();
                for (int i = 0; i < f.Options.Length; i++)
                {
                    int n = i;
                    Kit.Button(row.transform, f.Options[i], () => Try(f.Label, () => BeforeWrite(f.Label, () => { string said = f.Pick(n); Rebuild(); Say(said); })),
                        i == now ? Kit.Look.ChipOn : Kit.Look.Chip, 32);
                }
                break;
        }
    }

    private void PinButton(Transform parent, Feature f)
    {
        Button b = null;
        b = Kit.Button(parent, "Pinned", () =>
        {
            Say(Features.TogglePin(f));
            Look();
        }, Kit.Look.Chip, 26, 12);
        Look();

        void Look()
        {
            bool on = Features.Pinned.Contains(f);
            var label = b.GetComponentInChildren<TextMeshProUGUI>();
            label.text = on ? "Pinned" : "Pin";
            Kit.Style(b.GetComponent<Hover>(), label, on ? Kit.Look.ChipOn : Kit.Look.Chip);
        }
    }

    // Actions that cannot be undone need a second click on the same button.
    // Gives back what takes away a waiting "Confirm", for when the amount changes.
    private Action ActionButton(Transform parent, Feature f, Action done)
    {
        Button b = null;
        bool armed = false;
        void Arm(bool on)
        {
            armed = on;
            var label = b.GetComponentInChildren<TextMeshProUGUI>();
            label.text = on ? "Confirm" : f.Verb;
            Kit.Style(b.GetComponent<Hover>(), label, on ? Kit.Look.Danger : Kit.Look.Normal);
        }
        b = Kit.Button(parent, f.Verb, () =>
        {
            // The first write of a character asks about a backup instead.
            if (f.Confirm && !armed && Game.InGame && OfferedHere)
            {
                Arm(true);
                Say(f.Label + ": " + f.Hint + ". Click again to confirm.");
                return;
            }
            if (armed) Arm(false);
            if (f.WritesSave) BeforeWrite(f.Label, () => { Say(RunAction(f)); done(); });
            else Say(RunAction(f));
        }, Kit.Look.Normal, 32);
        if (f.Confirm) Kit.Size(b, 90);
        return () => { if (armed) Arm(false); };
    }

    // A slider for the usual amounts and a box to type an exact one.
    private static void AmountControl(Transform row, int[] stops, int start, Action<int> changed, bool slides = true)
    {
        int Nearest(int n) => Array.IndexOf(stops, stops.OrderBy(s => Math.Abs(s - n)).First());
        TMP_InputField box = null;
        int typed = start;
        var slider = Kit.Slider(row, 0, stops.Length - 1, Nearest(start), v =>
        {
            typed = stops[(int)v];
            box.SetTextWithoutNotify(typed.ToString("N0"));
            changed(typed);
        });
        slider.wholeNumbers = true;
        Kit.Size(slider, 130, 26);
        slider.gameObject.SetActive(slides);
        box = Kit.Input(row, "", text =>
        {
            string digits = new string(text.Where(char.IsDigit).ToArray());
            int most = stops[stops.Length - 1];
            typed = Math.Max(1, digits.Length > 9 ? most : Math.Min(most, digits.Length == 0 ? 1 : int.Parse(digits)));
            slider.SetValueWithoutNotify(Nearest(typed));
            changed(typed);
        }, 32);
        Kit.Size(box, 92, flexW: 0);
        box.SetTextWithoutNotify(start.ToString("N0"));
        // Shows what was made of it, such as the most that is allowed.
        box.onEndEdit.AddListener(_ => box.SetTextWithoutNotify(typed.ToString("N0")));
    }

    private static string RunAction(Feature f)
    {
        if (!Game.InGame) return "Load a save first.";
        try { return f.Run(); }
        catch (Exception e)
        {
            Plugin.Log.LogError(e);
            return f.Label + " failed: " + e.Message;
        }
    }


    private void BuildItems()
    {
        var col = Kit.Column(content, 10, 20, "Items");
        Kit.Fill((RectTransform)col.transform);
        var heading = Kit.Label(col.transform, "Items", 20, Theme.TextC, FontStyles.Bold);
        Kit.Size(heading, h: 30);
        var filterRow = Kit.Row(col.transform, 8, 0, 0, 0, "Filter");
        Kit.Size(filterRow, h: 36);
        var filter = Kit.Input(filterRow.transform, "Filter by name or ID", v => { itemFilter = v.Trim(); RefreshItems(); });
        filter.SetTextWithoutNotify(itemFilter);
        var chips = Kit.Row(col.transform, 6, 0, 0, 0, "Categories");
        Kit.Size(chips, h: 30);
        foreach (var c in ItemCatalog.Categories)
        {
            string cat = c;
            Kit.Button(chips.transform, c, () => { itemCategory = cat; Rebuild(); }, itemCategory == c ? Kit.Look.ChipOn : Kit.Look.Chip, 28, 12);
        }
        Kit.Button(chips.transform, "Owned", () => { ownedOnly = !ownedOnly; Rebuild(); }, ownedOnly ? Kit.Look.ChipOn : Kit.Look.Chip, 28, 12);
        var holder = Kit.Rect("ListHolder", col.transform);
        Kit.Size(holder, flexH: 1, flexW: 1);
        itemList = VirtualList.Create(holder, 44, MakeItemRow, BindItemRow);
        Kit.Fill((RectTransform)itemList.transform);
        RefreshItems();
        BuildItemDetail();
    }

    private void RefreshItems()
    {
        owned = Storages.Owned();
        itemRows = ItemCatalog.Filter(itemCategory, itemFilter).Where(e => !ownedOnly || owned.ContainsKey(e.Id)).ToList();
        itemList?.SetCount(itemRows.Count);
        Say(itemRows.Count.ToString("N0") + " items" + (ownedOnly ? " in your bag and storage" : "") + (itemFilter.Length > 0 ? " match \"" + itemFilter + "\"" : ""));
    }

    private sealed class ItemRow : MonoBehaviour
    {
        public Image Icon; public TextMeshProUGUI Name, Cat; public Hover Hover; public int Index; public object IconHandle;
    }

    private RectTransform MakeItemRow(Transform parent)
    {
        var bg = Kit.Box(parent, Color.clear, "ItemRow", small: true);
        var row = bg.gameObject.AddComponent<ItemRow>();
        row.Hover = bg.gameObject.AddComponent<Hover>();
        var btn = bg.gameObject.AddComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(() => SelectItem(itemRows[row.Index]));
        var h = bg.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.padding = new RectOffset(10, 12, 6, 6); h.spacing = 12;
        h.childAlignment = TextAnchor.MiddleLeft; h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = false;
        var iconBg = Kit.Box(bg.transform, Theme.Surface, "IconBg", small: true);
        Kit.Size(iconBg, 30, 30);
        row.Icon = Kit.Rect("Icon", iconBg.transform).gameObject.AddComponent<Image>();
        row.Icon.preserveAspect = true;
        Kit.Fill(row.Icon.rectTransform, 2, 2, 2, 2);
        row.Name = Kit.Label(bg.transform, "", 14);
        row.Name.textWrappingMode = TextWrappingModes.NoWrap;
        Kit.Size(row.Name, flexW: 1);
        row.Cat = Kit.Label(bg.transform, "", 12, Theme.Dim);
        row.Cat.textWrappingMode = TextWrappingModes.NoWrap;
        row.Cat.alignment = TextAlignmentOptions.MidlineRight;
        Kit.Size(row.Cat, 210);
        return bg.rectTransform;
    }

    private void BindItemRow(RectTransform rt, int index)
    {
        var row = rt.GetComponent<ItemRow>();
        var e = itemRows[index];
        row.Index = index;
        row.Name.text = e.Name;
        row.Cat.text = (owned.TryGetValue(e.Id, out int have) ? "<color=#56b8ad>" + have.ToString("N0") + " owned</color>  ·  " : "") + e.Category + "  ·  " + e.Id;
        bool sel = selectedItem != null && selectedItem.Id == e.Id;
        row.Hover.Set(sel ? Theme.Selected : Color.clear, sel ? Theme.Selected : Theme.Hover);
        LoadIcon(row.Icon, e.Icon, ref row.IconHandle);
    }

    private static void LoadIcon(Image img, string path, ref object handle)
    {
        var loader = Singleton<UISpriteLoader>.Instance;
        if (handle != null) loader.CancelLoad(handle);
        handle = null;
        img.sprite = null;
        img.enabled = false;
        if (!string.IsNullOrEmpty(path)) handle = loader.LoadSpriteToImage(path, img, null);
    }

    private void SelectItem(ItemEntry e)
    {
        selectedItem = e;
        questConfirmId = -1;
        if (!e.Grades.Contains(grade)) grade = e.Grades[0];
        itemList?.Rebind();
        Kit.Clear(detail);
        BuildItemDetail();
    }

    private void BuildItemDetail()
    {
        var col = Kit.Column(detail, 12, 20, "ItemDetail");
        Kit.Fill((RectTransform)col.transform);
        if (selectedItem == null)
        {
            var t = Kit.Label(col.transform, "Pick an item to see it here and add it to your bag.", 13, Theme.Dim);
            Kit.Size(t, h: 40);
            return;
        }
        var e = selectedItem;
        var head = Kit.Row(col.transform, 12, 0, 0, 0, "Head");
        Kit.Size(head, h: 64);
        var iconBg = Kit.Box(head.transform, Theme.Surface, "IconBg");
        Kit.Size(iconBg, 64, 64);
        var icon = Kit.Rect("Icon", iconBg.transform).gameObject.AddComponent<Image>();
        icon.preserveAspect = true;
        Kit.Fill(icon.rectTransform, 6, 6, 6, 6);
        object handle = null;
        LoadIcon(icon, e.Icon, ref handle);
        var names = Kit.Column(head.transform, 2, 0, "Names");
        Kit.Size(names, flexW: 1);
        var n = Kit.Label(names.transform, e.Name, 18, Theme.TextC, FontStyles.Bold);
        Kit.Size(n, h: 26);
        var sub = Kit.Label(names.transform, e.Category + " · ID " + e.Id + " · stacks to " + e.Stack, 12, Theme.Dim);
        Kit.Size(sub, h: 18);

        if (e.Quest)
        {
            var warn = Kit.Label(col.transform, "Quest item. Adding one can let a quest step pass early. You'll be asked to confirm.", 12, Theme.Warn);
            Kit.Size(warn, h: 36);
        }

        GroupTitle(col.transform, "Where you have it");
        var sr = Kit.Scroll(col.transform, out var places, 2);
        Kit.Size(sr, flexH: 1);
        HoldingRow(places, "Bag", Game.BagCount(e.Id), null);
        foreach (var (storage, count) in Storages.Holding(e.Id))
            HoldingRow(places, storage.Name + "  " + Theme.Tag(Theme.Dim) + "<size=11>" + storage.Where + "</size></color>", count, storage);
        GroupTitle(places, "Where to get more");
        var sources = ItemSources.For(e.Id);
        if (sources.Count == 0) sources.Add("The game does not say where this comes from.");
        foreach (string line in sources) Kit.Label(places, line, 13).overflowMode = TextOverflowModes.Overflow;

        GroupTitle(col.transform, "Quantity  " + Theme.Tag(Theme.Warn) + "Writes to save</color>");
        var qRow = Kit.Row(col.transform, 4, 0, 0, 0, "Qty");
        Kit.Size(qRow, h: 32);
        // Things that do not stack would arrive as hundreds of separate drops.
        var amounts = new[] { 1, 5, 10, 25, 50, 99, 250, 500, 999 }.Where(n => n == 1 || n <= e.Stack * 20).ToArray();
        qty = Math.Min(qty, amounts[amounts.Length - 1]);
        TextMeshProUGUI addText = null;
        AmountControl(qRow.transform, amounts, qty, n =>
        {
            qty = n;
            questConfirmId = -1;
            Kit.Style(addText.GetComponentInParent<Hover>(), addText, Kit.Look.Primary);
            addText.text = "Add " + qty + " to bag";
        });

        if (e.Grades.Length > 1)
        {
            GroupTitle(col.transform, "Quality");
            var gRow = Kit.Row(col.transform, 4, 0, 0, 0, "Grade");
            Kit.Size(gRow, h: 32);
            foreach (var g in e.Grades)
            {
                var gv = g;
                var b = Kit.Button(gRow.transform, ItemCatalog.GradeName(g), () => { grade = gv; Kit.Clear(detail); BuildItemDetail(); }, grade == g ? Kit.Look.ChipOn : Kit.Look.Chip, 32, 12);
                Kit.Size(b, flexW: 1);
            }
        }

        bool confirming = questConfirmId == e.Id;
        var add = Kit.Button(col.transform, confirming ? "Confirm: add quest item" : "Add " + qty + " to bag", AddSelected, confirming ? Kit.Look.Danger : Kit.Look.Primary, 40, 14);
        Kit.Size(add, h: 40);
        addText = add.GetComponentInChildren<TextMeshProUGUI>();
    }

    private void HoldingRow(Transform parent, string name, int count, StorageEntry storage)
    {
        var row = Kit.Row(parent, 8, 0, 0, 0, "Holding");
        Kit.Size(row, h: 30);
        var label = Kit.Label(row.transform, name, 13);
        label.textWrappingMode = TextWrappingModes.NoWrap;
        Kit.Size(label, h: 28, flexW: 1);
        Kit.Label(row.transform, count.ToString("N0"), 13);
        if (storage != null) Kit.Button(row.transform, "Open", () => OpenStorage(storage), Kit.Look.Normal, 28, 12);
    }

    private void OpenStorage(StorageEntry s) => OpenWith(Storages.CannotOpen(s), () => Storages.Open(s));

    private void AddSelected()
    {
        var e = selectedItem;
        if (e == null) return;
        if (!Game.InGame) { Say("Load a save first."); return; }
        if (e.Quest && questConfirmId != e.Id)
        {
            questConfirmId = e.Id;
            Say(e.Name + " is a quest item. Click again to add it.");
            Kit.Clear(detail); BuildItemDetail();
            return;
        }
        try
        {
            Game.GiveItem(e.Id, qty, grade);
            Say("Added " + qty + " " + e.Name + (e.Grades.Length > 1 ? " (" + ItemCatalog.GradeName(grade) + ")" : "") + " to your bag. What does not fit lands at your feet.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError(ex);
            Say("Could not add " + e.Name + ": " + ex.Message);
        }
        questConfirmId = -1;
        owned = Storages.Owned();
        itemList?.Rebind();
        Kit.Clear(detail); BuildItemDetail();
    }


    private List<Place> Places()
    {
        if (placesCache == null || Time.unscaledTime - placesAt > 5f)
        {
            try { placesCache = Travel.Places(); }
            catch (Exception e) { Plugin.Log.LogError(e); placesCache = new List<Place>(); }
            placesAt = Time.unscaledTime;
        }
        return placesCache;
    }

    private void BuildTravel()
    {
        var body = Page("Travel", "Every jump is remembered. Back returns you, one jump at a time.");
        var actions = Kit.Row(body, 8, 0, 0, 0, "Actions");
        Kit.Size(actions, h: 36);
        Kit.Button(actions.transform, "Mark this spot", () => { Travel.BackStack.Add(Travel.Here); Say("Marked this spot. Back returns here."); Rebuild(); }, Kit.Look.Normal, 36);
        Kit.Button(actions.transform, "Back (" + Travel.BackStack.Count + ")", () => { Say(Travel.Back()); Rebuild(); }, Kit.Look.Primary, 36);
        Kit.Button(actions.transform, "Go to map marker", () =>
        {
            Say(Travel.ToMapMarker());
            Rebuild();
        }, Kit.Look.Normal, 36);

        var places = Places();
        if (places.Count == 0) { GroupTitle(body, "No places found in this area."); return; }
        foreach (var g in places.GroupBy(p => p.Group))
        {
            GroupTitle(body, g.Key);
            foreach (var p in g) PlaceRow(body, p);
        }
    }

    private void PlaceRow(Transform parent, Place p)
    {
        var bg = Kit.Box(parent, Theme.Surface, "Place", small: true);
        Kit.Size(bg, h: 44);
        var row = bg.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(12, 6, 6, 6); row.spacing = 8;
        row.childAlignment = TextAnchor.MiddleLeft; row.childControlWidth = row.childControlHeight = true; row.childForceExpandWidth = false;
        var name = Kit.Label(bg.transform, p.Name + (p.Spot.Scene != Game.Scene ? "  " + Theme.Tag(Theme.Dim) + "<size=12>" + Game.AreaName(p.Spot.Scene) + "</size></color>" : ""), 14);
        name.textWrappingMode = TextWrappingModes.NoWrap;
        Kit.Size(name, flexW: 1);
        Kit.Button(bg.transform, "Go", () => { Say(Travel.Go(p.Spot)); Rebuild(); }, Kit.Look.Normal, 32);
    }


    private void BuildSettings()
    {
        if (restoring != null) { BuildRestore(); return; }
        var body = Page("Settings", null);
        GroupTitle(body, "Interface");
        var box = Kit.Column(body, 0, 0, "Group");
        var img = box.gameObject.AddComponent<Image>();
        img.sprite = Kit.Rounded; img.type = Image.Type.Sliced; img.color = Theme.Surface;

        SettingRow(box.transform, "Menu scale", "Size of this window. Changes when you let go", r =>
        {
            var shown = Kit.Label(r, Plugin.MenuScale.Value.ToString("0.0") + "×", 14);
            var slider = Kit.Slider(r, 0.8f, 1.6f, Plugin.MenuScale.Value, v =>
            {
                v = Mathf.Round(v * 10) / 10f;
                Plugin.MenuScale.Value = v;
                shown.text = v.ToString("0.0") + "×";
            });
            // Resizing during the drag would move the slider away from the mouse.
            slider.gameObject.AddComponent<Released>().Run = () => window.localScale = Vector3.one * Plugin.MenuScale.Value;
            shown.transform.SetAsLastSibling();
            Kit.Size(shown, 52, 26);
        });
        SettingRow(box.transform, "Background opacity", "Lower it to see the game behind the window", r =>
        {
            string Text() => Mathf.RoundToInt(Plugin.MenuOpacity.Value * 100) + "%";
            var shown = Kit.Label(r, Text(), 14);
            Kit.Slider(r, 0.5f, 1f, Plugin.MenuOpacity.Value, v =>
            {
                Plugin.MenuOpacity.Value = Mathf.Round(v * 20) / 20f;
                shown.text = Text();
                ShowOpacity();
            });
            shown.transform.SetAsLastSibling();
            Kit.Size(shown, 52, 26);
        });
        SettingRow(box.transform, "Theme", "Colours of this window and the quick bar", r =>
        {
            void Choice(ThemeName name, string text) => Kit.Button(r, text, () =>
            {
                Plugin.MenuTheme.Value = name;
                Theme.Use(name);
                Host.Self.Restyle();
            }, Plugin.MenuTheme.Value == name ? Kit.Look.ChipOn : Kit.Look.Chip, 32);
            Choice(ThemeName.Neutral, "Neutral dark");
            Choice(ThemeName.Workshop, "Warm workshop");
        });
        SettingRow(box.transform, "Remember my switches for this character", "They come back when this character loads, also after a restart. Other characters start with everything off", r =>
        {
            if (!Game.InGame) { Kit.Size(Kit.Label(r, "Load a save first", 13, Theme.Dim), 130, 26); return; }
            Kit.Switch(r, Features.Remembered, on =>
            {
                Features.Remember(Module<SummaryModule>.Self.GetCurPlayerGuid(), on);
                Say(on ? "Switches and sliders will come back when this character loads." : "This character will start with everything off.");
            });
        });
        SettingRow(box.transform, "Pause while this menu is open", "Whole game also stops enemies, conversations and sound", r =>
        {
            void Choice(PauseMode mode, string text, string said) => Kit.Button(r, text, () =>
            {
                Plugin.Pause.Value = mode;
                ShowPause();
                Rebuild();
                Say(said);
            }, Plugin.Pause.Value == mode ? Kit.Look.ChipOn : Kit.Look.Chip, 32);
            Choice(PauseMode.WholeGame, "Whole game", "Everything stops while the menu is open.");
            Choice(PauseMode.ClockOnly, "Clock only", "Only the clock stops. Enemies still move.");
            Choice(PauseMode.Nothing, "Nothing", "The game keeps running while the menu is open.");
        });
        SettingRow(box.transform, "Quick bar", "With the menu closed, lists what is switched on", r =>
            Kit.Switch(r, Plugin.ShowQuickBar.Value, on => { Plugin.ShowQuickBar.Value = on; Say(on ? "Quick bar on." : "Quick bar off."); }));
        SettingRow(box.transform, "Turn everything off", "Every switch and slider back to normal. What is in your save stays", r => Kit.Button(r, "Turn off", () =>
        {
            int count = Features.All.Count(f => f.Active);
            Features.Reset();
            Say(count == 0 ? "Everything was off already." : count == 1 ? "1 switch turned off." : count + " switches and sliders turned off.");
        }, Kit.Look.Normal, 32));

        GroupTitle(body, "Save backups");
        var saves = Kit.Column(body, 0, 0, "Saves");
        var savesImg = saves.gameObject.AddComponent<Image>();
        savesImg.sprite = Kit.Rounded; savesImg.type = Image.Type.Sliced; savesImg.color = Theme.Surface;
        SettingRow(saves.transform, "Back up all saves", "Every save of every character, as last saved", r =>
            Kit.Button(r, "Back up", () => Try("Back up all saves", () => { SaveBackup.All(out string message); Say(message); }), Kit.Look.Normal, 32));
        SettingRow(saves.transform, "Back up your newest save", "Only this character's last save", r =>
            Kit.Button(r, "Back up", () => Try("Back up your newest save", () => Say(SaveBackup.Newest())), Kit.Look.Normal, 32));
        SettingRow(saves.transform, "Restore a backup", "Copies a save to an empty slot and replaces nothing", r =>
            Kit.Button(r, "Show backups", () => { restoring = ""; Rebuild(); }, Kit.Look.Normal, 32));
        SettingRow(saves.transform, "Backups folder", "Old backups are never removed. Delete them there when they take too much space", r =>
            Kit.Button(r, "Open folder", () => Try("Open folder", () =>
            {
                System.IO.Directory.CreateDirectory(SaveBackup.Folder);
                Process.Start(SaveBackup.Folder);
                Say("Opened the backups folder.");
            }), Kit.Look.Normal, 32));

        GroupTitle(body, "Keys");
        var keys = Kit.Column(body, 0, 0, "Keys");
        var keysImg = keys.gameObject.AddComponent<Image>();
        keysImg.sprite = Kit.Rounded; keysImg.type = Image.Type.Sliced; keysImg.color = Theme.Surface;
        KeyRow(keys.transform, "Open menu", "Click, then press a key. Esc cancels", Plugin.MenuKey);
        KeyRow(keys.transform, "Back", "During play: undo the last jump or summon. Delete clears the key", Plugin.BackKey);
        KeyRow(keys.transform, "Go to map marker", "During play. Delete clears the key", Plugin.MarkerKey);
        KeyRow(keys.transform, "Pinned switches", "During play: shows what you pinned, then 1 to 9 change it. Delete clears the key", Plugin.PinsKey);

        GroupTitle(body, "Bug reports");
        var report = Kit.Column(body, 0, 0, "Report");
        var reportImg = report.gameObject.AddComponent<Image>();
        reportImg.sprite = Kit.Rounded; reportImg.type = Image.Type.Sliced; reportImg.color = Theme.Surface;
        SettingRow(report.transform, Versions, "Include this line and LogOutput.log when you report a problem", r =>
            Kit.Button(r, "Open log folder", () => Try("Open log folder", () => { Process.Start(Paths.BepInExRootPath); Say("Opened the folder with LogOutput.log."); }), Kit.Look.Normal, 32));

        GroupTitle(body, "Game build check");
        string check = Features.Broken.Count == 0
            ? "Every feature found its game hooks on this build."
            : "Left out on this game build: " + string.Join(", ", Features.Broken) + ". See BepInEx\\LogOutput.log.";
        var c = Kit.Label(body, check, 13, Features.Broken.Count == 0 ? Theme.Dim : Theme.Warn);
        Kit.Size(c, h: 22);
        if (!Compatibility.TestedVersion)
            Kit.Size(Kit.Label(body, "Workbench was tested on game version " + Compatibility.TestedGame + ". This is " + Pathea.Version.GetDetailString() + ", so back up your saves before you use it.", 13, Theme.Warn), h: 22);

        GroupTitle(body, "Other mods");
        var notes = Compatibility.Shared().Select(s => "Changed by another mod too: " + s + ". Both work at once. Turn one off if something acts oddly.").ToList();
        foreach (var key in new[] { Plugin.MenuKey, Plugin.BackKey, Plugin.MarkerKey, Plugin.PinsKey })
            if (key.Value != KeyCode.None && Compatibility.KeyUser(key.Value) is string user) notes.Add(Hotkeys.Show(key.Value) + " is also " + user + ". Change one of them.");
        if (notes.Count == 0) notes.Add("No shared keys or game methods found with the other mods you have installed.");
        foreach (string note in notes) Kit.Size(Kit.Label(body, note, 13, Theme.Dim), h: 22);
    }

    // The game's GetInfo would name the store too, but it adds the player's account ID.
    public static string Versions =>
        "Game " + Pathea.Version.GetDetailString() + " (" + Singleton<ChannelMgr>.Instance.GetChannelName() + "), Workbench " + Plugin.Version
        + ", BepInEx " + typeof(BaseUnityPlugin).Assembly.GetName().Version;

    private void KeyRow(Transform parent, string label, string hint, ConfigEntry<KeyCode> entry) =>
        SettingRow(parent, label, hint, r => Kit.Button(r, capturing == entry ? "Press a key…" : Hotkeys.Show(entry.Value), () =>
        {
            capturing = entry;
            Rebuild();
            Say("Press the key for " + label + ".");
        }, Kit.Look.Normal, 32));

    private static void SettingRow(Transform parent, string label, string hint, Action<Transform> control)
    {
        var row = Kit.Row(parent, 16, 16, 12, 6, "Setting");
        Kit.Size(row, h: 58);
        var text = Kit.Column(row.transform, 0, 0, "Text");
        Kit.Size(text, flexW: 1);
        Kit.Size(Kit.Label(text.transform, label, 14), h: 22);
        Kit.Size(Kit.Label(text.transform, hint, 12, Theme.Dim), h: 18);
        control(row.transform);
    }


    private void BuildSearch()
    {
        var body = Page("Results for \"" + query + "\"", null);
        int total = 0;

        var feats = Features.All.Where(f => Text.Matches(f.Label, query) || Text.HasWord(f.Hint, query)).OrderBy(f => Text.Matches(f.Label, query) ? 0 : 1).Take(8).ToList();
        foreach (var g in feats.GroupBy(f => f.Section + " › " + f.Group))
        {
            GroupTitle(body, g.Key);
            foreach (var f in g) { FeatureRow(Wrap(body), f); total++; }
        }

        if (Game.InGame)
        {
            var people = People.List("All", query).Take(6).ToList();
            if (people.Count > 0)
            {
                GroupTitle(body, "People");
                foreach (var p in people)
                {
                    var who = p;
                    ResultRow(body, p.Name, p.Where, ("Summon", () => Try(who.Name, () => Say(People.Summon(who)))),
                        ("Open", () => { selectedPerson = who.Id; peopleFilter = "All"; peopleQuery = ""; ShowSection("People"); }));
                    total++;
                }
            }

            var items = ItemCatalog.Filter("All", query).Take(8).ToList();
            if (items.Count > 0)
            {
                GroupTitle(body, "Items");
                foreach (var e in items)
                {
                    var it = e;
                    void Show() { section = "Items"; itemFilter = it.Name; selectedItem = it; query = ""; search.SetTextWithoutNotify(""); Rebuild(); }
                    // Quest items ask twice, which the item's own page does.
                    if (e.Quest) ResultRow(body, e.Name, e.Category + " · " + e.Id, ("Open", Show), default);
                    else ResultRow(body, e.Name, e.Category + " · " + e.Id, ("Add 10", () =>
                    {
                        try { Game.GiveItem(it.Id, 10, it.Grades[0]); Say("Added 10 " + it.Name + " to your bag."); }
                        catch (Exception ex) { Plugin.Log.LogError(ex); Say("Could not add " + it.Name + ": " + ex.Message); }
                    }), ("Open", Show));
                    total++;
                }
            }

            var quests = Quests.Running().Where(q => Text.Matches(q.Name, query)).Take(6).ToList();
            if (quests.Count > 0)
            {
                GroupTitle(body, "Quests");
                foreach (var q in quests)
                {
                    var quest = q;
                    ResultRow(body, q.Name, q.Group, ("Go", () => Try(quest.Name, () => Say(Quests.GoTo(quest)))), ("Open", () => ShowSection("Quests")));
                    total++;
                }
            }

            var storages = Storages.All().Where(s => Text.Matches(s.Name, query)).Take(6).ToList();
            if (storages.Count > 0)
            {
                GroupTitle(body, "Storage");
                foreach (var s in storages)
                {
                    var box = s;
                    ResultRow(body, s.Name, s.Where, ("Open", () => OpenStorage(box)), default);
                    total++;
                }
            }

            var places = Places().Where(p => Text.Matches(p.Name, query)).Take(6).ToList();
            if (places.Count > 0)
            {
                GroupTitle(body, "Places");
                foreach (var p in places)
                {
                    var pl = p;
                    ResultRow(body, p.Name, p.Group, ("Go", () => Say(Travel.Go(pl.Spot))), default);
                    total++;
                }
            }
        }

        if (total == 0) GroupTitle(body, Game.InGame ? "Nothing matches. Try an item, a person, a place or a switch name." : "Nothing matches. Items, people and places appear once a save is loaded.");
        Say(total == 1 ? "1 result" : total + " results");
    }

    private static Transform Wrap(Transform parent)
    {
        var box = Kit.Column(parent, 0, 0, "Wrap");
        var img = box.gameObject.AddComponent<Image>();
        img.sprite = Kit.RoundedSmall; img.type = Image.Type.Sliced; img.color = Theme.Surface;
        return box.transform;
    }

    private static void ResultRow(Transform parent, string label, string where, (string, Action) a, (string, Action) b)
    {
        var bg = Kit.Box(parent, Theme.Surface, "Result", small: true);
        Kit.Size(bg, h: 44);
        var row = bg.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(12, 6, 6, 6); row.spacing = 8;
        row.childAlignment = TextAnchor.MiddleLeft; row.childControlWidth = row.childControlHeight = true; row.childForceExpandWidth = false;
        var t = Kit.Label(bg.transform, label + "  " + Theme.Tag(Theme.Dim) + "<size=12>" + where + "</size></color>", 14);
        t.textWrappingMode = TextWrappingModes.NoWrap;
        Kit.Size(t, flexW: 1);
        if (b.Item1 != null) Kit.Button(bg.transform, b.Item1, () => b.Item2(), Kit.Look.Ghost, 32);
        Kit.Button(bg.transform, a.Item1, () => a.Item2(), Kit.Look.Normal, 32);
    }
}
