using System.Collections.Generic;
using System.Linq;
using Pathea;
using Pathea.FrameworkNs;
using Pathea.ItemNs;

namespace SandrockWorkbench;

internal sealed class ItemEntry
{
    public int Id;
    public string Name, Category, Icon;
    public int Stack;
    public bool Quest;
    public GradeType[] Grades;
}

internal static class ItemCatalog
{
    public static readonly string[] Categories = { "All", "Materials", "Food", "Equipment", "Furniture", "Quest", "Other" };

    private static List<ItemEntry> entries;
    private static bool watchingLanguage;

    // Built on first use and again when the game language changes, because
    // names come from the game's own text tables.
    public static List<ItemEntry> All
    {
        get
        {
            if (!watchingLanguage)
            {
                Singleton<TextMgr>.Instance.AfterTextLanguageChange += () => entries = null;
                watchingLanguage = true;
            }
            return entries ??= Build();
        }
    }

    private static List<ItemEntry> Build()
    {
        var list = new List<ItemEntry>();
        var module = Game.Items;
        if (module == null) return list;
        module.ForeachPrototype(p =>
        {
            if (p == null) return;
            string name = module.GetItemName(p.id);
            if (string.IsNullOrEmpty(name) || name == "undefined" || name.StartsWith("#") || name.IndexOf("not use", System.StringComparison.OrdinalIgnoreCase) >= 0) return;
            list.Add(new ItemEntry
            {
                Id = p.id,
                Name = name,
                Category = CategoryOf(p),
                Icon = p.iconPath,
                Stack = p.stackNumber,
                Quest = p.IsMissionItem,
                Grades = Enumerable.Range(0, 4).Select(g => (GradeType)g).Where(p.HasGrade).DefaultIfEmpty(GradeType.Grade_0).ToArray()
            });
        });
        list.Sort((a, b) => string.Compare(a.Name, b.Name, System.StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    private static string CategoryOf(ItemPrototype p)
    {
        if (p.IsMissionItem) return "Quest";
        if (p.HasTag(Tag.Equipment) || p.HasTag(Tag.Weapon)) return "Equipment";
        if (p.HasTag(Tag.Food) || p.HasTag(Tag.Ingredient) || p.HasTag(Tag.Seasoning)) return "Food";
        if (p.HasTag(Tag.Furniture)) return "Furniture";
        if (p.HasTag(Tag.Material) || p.HasTag(Tag.Refine)) return "Materials";
        return "Other";
    }

    public static IEnumerable<ItemEntry> Filter(string category, string query)
    {
        IEnumerable<ItemEntry> q = All;
        if (category != "All") q = q.Where(e => e.Category == category);
        if (!string.IsNullOrEmpty(query)) q = q.Where(e => Text.Matches(e.Name, query) || e.Id.ToString() == query);
        return q;
    }

    public static string GradeName(GradeType g) => g switch
    {
        GradeType.Grade_1 => "Uncommon",
        GradeType.Grade_2 => "Superior",
        GradeType.Grade_3 => "Rare",
        _ => "Common"
    };
}

internal static class Text
{
    public static bool Matches(string text, string query) =>
        text != null && text.IndexOf(query, System.StringComparison.CurrentCultureIgnoreCase) >= 0;

    // For descriptions, where "pen" should not find "happen".
    public static bool HasWord(string text, string query) => Matches(" " + text, " " + query);
}
