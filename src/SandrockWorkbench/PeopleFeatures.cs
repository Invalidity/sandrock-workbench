using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pathea;
using Pathea.FrameworkNs;
using Pathea.AnimalCardFight;
using Pathea.InfoTip;
using Pathea.InteractiveNs;
using Pathea.ScenarioNs;
using Pathea.SocialNs.EngagementNs;
using Pathea.StoreNs;

namespace SandrockWorkbench;

// Switches about people. They sit in World, next to the other switches; the
// People section is a list.
internal static class PeopleFeatures
{

    private static readonly Type Own = typeof(PeopleFeatures);

    private static int toldDay = -1;

    public static IEnumerable<Feature> Birthdays()
    {
        var f = Features.Toggle("People", "Reminders and jealousy", "birthdays", "Birthday reminder", "A tip in the morning for birthdays today and tomorrow");
        f.OnToggle = _ => toldDay = -1;
        f.Tick = () =>
        {
            int day = Game.Time.CurrentTime.DayOfWorld;
            if (day == toldDay || Game.Blocked != null) return;
            toldDay = day;
            foreach (string tip in BirthdayTips()) Module<InfoTipMgr>.Self.SendSimpleTip(tip);
        };
        yield return f;
    }

    // Three locks: the door itself, the entrance to an indoor area and the shop
    // counter. Doors shut by the story use other conditions and stay shut.
    public static IEnumerable<Feature> Doors()
    {
        var favour = new Patch(AccessTools.Method(typeof(AutoDoor), nameof(AutoDoor.CheckSocialLevel)), postfix: nameof(Yes), owner: Own);
        var rule = new Patch(AccessTools.Method(typeof(AutoDoorCondition), nameof(AutoDoorCondition.CheckCondition)), postfix: nameof(OpenDoor), owner: Own);
        var entrance = new Patch(AccessTools.Method(typeof(Portal), nameof(Portal.ChangeScene)), prefix: nameof(OpenAllDay), postfix: nameof(RestoreHours), owner: Own);
        var counter = new Patch(AccessTools.Method(typeof(Store), nameof(Store.IsOpen)), postfix: nameof(Yes), owner: Own);

        var f = Features.Toggle("World", "Town", "doors", "Open doors", "Shops at any hour, homes at any favour. Doors shut by the story stay shut");
        f.OnToggle = on => { favour.Set(on); rule.Set(on); entrance.Set(on); counter.Set(on); };
        yield return f;
    }

    // The game asks "does this partner see it" in two places, dates and shared
    // actions such as a hug. Answering no leaves the date itself running.
    public static IEnumerable<Feature> Jealousy()
    {
        var date = new Patch(AccessTools.Method(typeof(Engagement), nameof(Engagement.CanJealous), new[] { typeof(int) }), postfix: nameof(No), owner: Own);
        var action = new Patch(AccessTools.Method(typeof(InteractiveOption), nameof(InteractiveOption.CanJealous), new[] { typeof(Interactive), typeof(int) }), postfix: nameof(No), owner: Own);

        var f = Features.Toggle("People", "Reminders and jealousy", "jealousy", "No jealousy", "Dates with others are fine. Existing jealousy stays");
        f.OnToggle = on => { date.Set(on); action.Set(on); };
        yield return f;
    }

    public static IEnumerable<Feature> Critters()
    {
        var play = new Patch(AccessTools.Method(typeof(AnimalCardSystem), nameof(AnimalCardSystem.CompareAnimalCard)), postfix: nameof(LosingCard), owner: Own);
        var f = Features.Toggle("World", "Minigames", "critters", "Always win at Critters", "The other player always lays the card yours beats");
        f.OnToggle = play.Set;
        yield return f;
    }

    // Each card beats the one before it, and mice beat elephants.
    private static void LosingCard(IAnimalCard playerCard, ref IAnimalCard npcCard, ref int __result)
    {
        if (__result < 0) return;
        npcCard = playerCard.GetCardType() switch
        {
            CardType.mice => new ElephantsCard(),
            CardType.cats => new MiceCard(),
            CardType.wolves => new CatsCard(),
            _ => new WolvesCard()
        };
        __result = 1;
    }

    private static void No(ref bool __result) => __result = false;

    private static void Yes(ref bool __result) => __result = true;

    private static void OpenDoor(AutoDoorCondition __instance, ref bool __result, ref AutoDoorFailAction action)
    {
        if (__instance.type != ConditionType.Favor && __instance.type != ConditionType.DayTime && __instance.type != ConditionType.WeekTime) return;
        __result = true;
        action = null;
    }

    // The hours belong to the area and are shown on the map, so they are only
    // changed while the entrance reads them.
    private static void OpenAllDay(Portal __instance, out (SceneConfig Area, BeginEndTime Hours) __state)
    {
        var exit = Module<Pathea.SceneInfoNs.SceneInfoMgr>.Self.GetInfoByName<Pathea.SceneInfoNs.SceneExtranceInst>(__instance.curExtranceName);
        var area = exit == null ? null : Module<ScenarioModule>.Self.GetSceneConfig(exit.exitArea.scene);
        __state = (area, area?.openTime ?? default);
        if (area != null) area.openTime = new BeginEndTime(GameTimeSpan.Zero, GameTimeSpan.FromDays(1));
    }

    private static void RestoreHours((SceneConfig Area, BeginEndTime Hours) __state)
    {
        if (__state.Area != null) __state.Area.openTime = __state.Hours;
    }

    internal static List<string> BirthdayTips() =>
        People.List("Birthdays", "").Where(p => p.DaysToBirthday < 2)
            .Select(p => p.Name + "'s birthday is " + (p.DaysToBirthday == 0 ? "today." : "tomorrow.")).ToList();
}
