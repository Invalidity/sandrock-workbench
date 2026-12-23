using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Pathea;
using Pathea.ActionNs;
using Pathea.ActorNs;
using Pathea.ConversationNs;
using Pathea.FrameworkNs;
using Pathea.InteractionNs;
using Pathea.NpcNs;
using Pathea.PathfinderNs;
using Pathea.ScenarioNs;
using Pathea.SendGiftNs;
using Pathea.SocialNs;
using UnityEngine;

namespace SandrockWorkbench;

internal sealed class Person
{
    public Npc Npc;
    public int Id;
    public string Name;

    public int Favor => (int)Module<SocialModule>.Self.GetSocialFavor(Id);
    public string Tier => SocialDataBase.GetLevelName(Module<SocialModule>.Self.GetSocialLevel(Id), Npc.actor.Gender);
    public bool Romance => Npc.protoData.canLove;
    public bool Here => Npc.scene == Game.Scene;
    public bool Away => Npc.scene == AdditiveScene.Faraway;
    public string Where => Here ? Mathf.RoundToInt(Distance) + " m away" : Away ? "Out of town" : Game.AreaName(Npc.scene);
    public string Birthday => Module<GlobalModule>.Self.GlobalMisc.GetMonthDayStr(Npc.Birthday.Month, Npc.Birthday.Day);
    public int DaysToBirthday
    {
        get
        {
            int year = GameDateStandard.Instance.DayPerYear;
            return (Npc.Birthday.DayOfYear - Game.Time.CurrentTime.DayOfYear + year) % year;
        }
    }
    public float Distance => Vector3.Distance(Npc.actor.GamePos, Game.PlayerPos);
}

internal static class People
{
    public static readonly string[] Filters = { "All", "In this area", "Can romance", "Birthdays" };
    private const float TalkRange = 10f;

    public static List<Person> List(string filter, string query)
    {
        var social = Module<SocialModule>.Self;
        var list = new List<Person>();
        Module<NpcMgr>.Self.ForeachStoryNpc(n =>
        {
            if (n?.actor == null || n.IsDeathOrInactive() || social.GetSocialLevel(n.id) == SocialLevel.None) return;
            if (string.IsNullOrEmpty(n.NpcName)) return;
            list.Add(new Person { Npc = n, Id = n.id, Name = n.NpcName });
        });
        var shown = list.Where(p => filter == "In this area" ? p.Here : filter == "Birthdays" ? p.Npc.HasBirthday() : filter != "Can romance" || p.Romance)
            .Where(p => query.Length == 0 || Text.Matches(p.Name, query));
        return (filter == "Birthdays" ? shown.OrderBy(p => p.DaysToBirthday) : shown.OrderByDescending(p => p.Favor)).ThenBy(p => p.Name).ToList();
    }

    public static string Summon(Person p)
    {
        if (Game.Blocked != null) return Game.Blocked;
        if (Game.IsRuin(Game.Scene)) return "People cannot be summoned into a ruin.";
        var from = new Spot { NpcId = p.Id, Scene = p.Npc.scene, Pos = p.Npc.actor.GamePos, Label = p.Name + "'s last place" };
        var ahead = Game.Player.GameRot * Vector3.forward;
        ahead.y = 0;
        Vector3 wish = Game.PlayerPos + ahead.normalized * 2f;
        Place(p.Npc, Game.Scene, Beside(wish, Game.PlayerPos));
        Travel.BackStack.Add(from);
        return "Summoned " + p.Name + ". Back in Travel returns them.";
    }

    public static string GoTo(Person p)
    {
        if (p.Away) return p.Name + " is out of town.";
        var to = Beside(p.Npc);
        string message = Travel.Go(to, out bool going);
        if (going) Host.Self.StartCoroutine(Meet(p.Npc, to.Scene));
        return message;
    }

    // People far away are moved along their route in jumps and keep going when the
    // player arrives, so close the gap and hold them for a moment.
    private static IEnumerator Meet(Npc npc, AdditiveScene scene)
    {
        yield return null;
        while (Game.Loading) yield return null;
        yield return new WaitForSeconds(0.3f);
        if (Game.Blocked == null && Game.Scene == scene && npc.scene == scene && Vector3.Distance(npc.actor.GamePos, Game.PlayerPos) > 3f)
            Game.PlayerPos = Beside(npc).Pos;
        if (npc.scene != scene || Game.Scene != scene) yield break;
        var pause = new object();
        npc.PauseAI(pause);
        yield return Settle(npc, pause, scene, npc.actor.GamePos, npc.actor.GameRot.eulerAngles);
    }

    public static Spot Beside(Npc npc)
    {
        Vector3 pos = npc.actor.GamePos;
        // Walkable points are only known for the area the player is in.
        if (npc.scene == Game.Scene) pos = Beside(pos, pos);
        return new Spot { Scene = npc.scene, Pos = pos, Label = npc.NpcName, Exact = true };
    }

    // A walkable point near the wish, or the fallback when there is none close by.
    private static Vector3 Beside(Vector3 wish, Vector3 fallback) =>
        Module<PathfinderModule>.Self.TryGetNearestAndPhysic(Game.Scene, wish, new Vector2(0.5f, 3f), out var pos) && Vector3.Distance(pos, fallback) < 5f ? pos : fallback;

    public static bool TryReturn(Spot s, out string message)
    {
        message = Game.Blocked;
        if (message != null) return false;
        var npc = Module<NpcMgr>.Self.GetNpc(s.NpcId);
        if (npc?.actor == null) { message = "They are no longer around."; return true; }
        Place(npc, s.Scene, s.Pos);
        message = "Sent " + npc.NpcName + " back.";
        return true;
    }

    private static void Place(Npc npc, AdditiveScene scene, Vector3 pos)
    {
        if (npc.InDrama()) npc.ExitDrama(immediately: true);
        var look = Game.PlayerPos - pos;
        look.y = 0;
        Vector3 rot = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look).eulerAngles : npc.actor.GameRot.eulerAngles;
        // Their schedule would walk them off before the player can react.
        var pause = new object();
        npc.PauseAI(pause);
        Host.Self.StartCoroutine(Settle(npc, pause, scene, pos, rot));
        npc.actor.SetScene(scene, pos, rot);
    }

    // Leaving a seat or a bed finishes a few frames later and puts the person
    // back where that was, so hold the new place for a second.
    private static IEnumerator Settle(Npc npc, object pause, AdditiveScene scene, Vector3 pos, Vector3 rot)
    {
        // Pausing the AI does not end a walk that has already begun.
        npc.actor.StopAction(ActionType.Move, immediately: true);
        for (float t = 0; t < 1f; t += Time.deltaTime)
        {
            yield return null;
            if (npc.scene != scene || Vector3.Distance(npc.actor.GamePos, pos) > 2f) npc.actor.SetScene(scene, pos, rot);
        }
        yield return new WaitForSeconds(4);
        npc.CancelPauseAI(pause);
    }

    // Null when the game can start a conversation or gift with this person.
    public static string TooFar(Person p) =>
        p.Here && p.Distance <= TalkRange ? null : "Summon " + p.Name + " or go to them first.";

    public static void Talk(Person p) => Module<ConversationManager>.Self.StartChat(p.Npc.actor, ChoiceType.Talk, null);

    public static string CannotGift(Person p) =>
        Module<SendGiftModule>.Self.TodayCanSendGift(p.Npc) ? null : p.Name + " already had a gift today.";

    public static void Gift(Person p) => Module<SendGiftModule>.Self.StartSendGift(p.Npc.actor);

    public static string AddFavor(Person p, int amount)
    {
        var social = Module<SocialModule>.Self;
        int before = p.Favor;
        social.AddSocialFavor(p.Id, amount);
        return p.Favor == before
            ? p.Name + "'s favour did not change. It is at its limit or the story has locked it."
            : p.Name + ": favour " + before + " to " + p.Favor + " (" + p.Tier + ").";
    }

    // The next level up or down in the current kind of relationship. Perks follow
    // the level both ways; what the story already gave out stays.
    public static string StepLevel(Person p, int step)
    {
        var social = Module<SocialModule>.Self;
        if (!social.CanAddFavor(p.Id)) return "The story has locked " + p.Name + "'s favour.";
        var type = social.GetSocialType(p.Id);
        int to = SocialDataBase.GetLevelIndex(social.GetSocialLevel(p.Id)) + step;
        if (to < 0 || to >= SocialDataBase.GetTypeLevelCount(type)) return p.Name + " is already at the " + (step < 0 ? "lowest" : "highest") + " level of this relationship.";
        int before = p.Favor;
        social.SetSocialLevel(p.Id, SocialDataBase.GetTypelevel(type, to), 0f);
        return p.Name + ": favour " + before + " to " + p.Favor + " (" + p.Tier + ").";
    }

    // The top of the current kind of relationship. Moving from friend to
    // partner stays with the game's own events.
    public static string MaxFavor(Person p)
    {
        int top = SocialDataBase.GetTypeRange(Module<SocialModule>.Self.GetSocialType(p.Id)).y;
        return AddFavor(p, top - p.Favor);
    }
}
