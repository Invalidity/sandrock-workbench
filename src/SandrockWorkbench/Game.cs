using System;
using System.Collections.Generic;
using Pathea;
using Pathea.ActorNs;
using Pathea.FrameworkNs;
using Pathea.ItemContainers;
using Pathea.ItemNs;
using Pathea.ScenarioNs;
using Pathea.TimeNs;
using Pathea.UISystemV2.UI;
using UnityEngine;

namespace SandrockWorkbench;

// Thin access layer over the game. Module lookups throw while the game is
// still booting, so every getter answers null instead of throwing.
internal static class Game
{
    public static Player Player => Try(() => Module<Player>.Self);
    public static Actor Actor => Player?.actor;
    public static Bag Bag => Player?.bag;
    public static ItemPrototypeModule Items => Try(() => Module<ItemPrototypeModule>.Self);
    public static ScenarioModule Scenario => Try(() => Module<ScenarioModule>.Self);

    public static TimeModule Time => Try(() => Module<TimeModule>.Self);

    public static bool InGame => Player != null && Bag != null && Actor != null;

    public static bool Loading
    {
        get
        {
            var s = Scenario;
            return s == null || s.Loading || s.PostingLoading;
        }
    }

    // Null when the player is free to act, otherwise what to tell them. The
    // state leaves Gaming for dialogue, cutscenes and the game's own windows.
    public static string Blocked =>
        !InGame ? "Load a save first."
        : Loading ? "Wait for the game to finish loading."
        : UISystemMgr.Instance.CurStateType != StateType.Gaming ? "Finish the conversation, scene or window on screen first."
        : null;

    public static bool IsRuin(AdditiveScene s) => s.ToString().Contains("Dungeon");

    // The game has only code names for its areas, such as YanHome.
    public static string AreaName(AdditiveScene s)
    {
        if (s == AdditiveScene.Main) return "Outside";
        string words = System.Text.RegularExpressions.Regex.Replace(s.ToString().Replace("_", " "), "(?<=[a-z])(?=[A-Z0-9])", " ");
        return words.EndsWith(" Home") && !words.StartsWith("Player") ? words.Substring(0, words.Length - 5) + "'s home" : words;
    }

    public static AdditiveScene Scene => Scenario?.CurScene ?? AdditiveScene.Faraway;

    public static Vector3 PlayerPos
    {
        get => Player?.GamePos ?? Vector3.zero;
        set { if (Player != null) Player.GamePos = value; }
    }

    public static string ItemName(int id) => Items?.GetItemName(id) ?? id.ToString();

    public static void GiveItem(int protoId, int count, GradeType grade)
    {
        var items = Module<ItemInstance.Module>.Self.CreateArray(protoId, count, grade, true);
        Bag.Add(items, true);
    }

    public static int BagCount(int protoId)
    {
        int n = 0;
        Bag.Foreach(s =>
        {
            if (s != null && s.HasItem && s.PrototypeId == protoId) n += s.Count;
        });
        return n;
    }

    private static T Try<T>(Func<T> get) where T : class
    {
        try { return get(); }
        catch (Exception) { return null; }
    }
}
