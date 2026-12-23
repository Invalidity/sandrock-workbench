using System.Collections.Generic;
using System.Linq;
using Pathea;
using Pathea.FrameworkNs;
using Pathea.MapNs;
using Pathea.ScenarioNs;
using UnityEngine;

namespace SandrockWorkbench;

internal struct Spot
{
    public AdditiveScene Scene;
    public Vector3 Pos;
    public string Label;
    public bool Exact;  // somebody stood here, so no search for open ground
    public int NpcId;   // set when Back should move a summoned person, not the player
}

internal sealed class Place
{
    public string Name, Group;
    public Spot Spot;
}

internal static class Travel
{
    public static readonly List<Spot> BackStack = new List<Spot>();

    private static readonly Dictionary<MapIcon, string> Groups = new Dictionary<MapIcon, string>
    {
        { MapIcon.TransferPoint, "Bus stops" }, { MapIcon.TransferPointTransfer, "Bus stops" },
        { MapIcon.Store, "Shops" }, { MapIcon.FarmStore, "Shops" }, { MapIcon.RidableStore, "Shops" },
        { MapIcon.PlayerHome, "Yours" }, { MapIcon.WorkshopLv1, "Yours" }, { MapIcon.WorkshopLv2, "Yours" }, { MapIcon.WorkshopLv3, "Yours" },
        { MapIcon.WorkshopLv4, "Yours" }, { MapIcon.WorkshopLv5, "Yours" }, { MapIcon.WorkshopLv6, "Yours" }, { MapIcon.WorkshopLv7, "Yours" },
        { MapIcon.WorkshopLv8, "Yours" }, { MapIcon.WorkshopLv9, "Yours" }, { MapIcon.WorkshopLv10, "Yours" },
        { MapIcon.TrialDungeon, "Ruins" }, { MapIcon.VoxelDungeon, "Ruins" }, { MapIcon.BuriedRoom, "Ruins" },
        { MapIcon.Portal, "Doors" }, { MapIcon.ChangeScene, "Doors" }, { MapIcon.DoorOut, "Doors" },
        { MapIcon.FishingPoint, "Fishing spots" }, { MapIcon.TextOnly, "Landmarks" }, { MapIcon.MailBox, "Landmarks" },
    };

    public static readonly string[] GroupOrder = { "Yours", "Bus stops", "Shops", "Landmarks", "Doors", "Ruins", "Fishing spots" };

    public static Spot Here => new Spot { Scene = Game.Scene, Pos = Game.PlayerPos, Label = "where you were", Exact = true };

    public static List<Place> Places()
    {
        var list = new List<Place>();
        var seen = new HashSet<string>();
        List<IMap> maps = Module<MapModule>.Self.GetMaps();
        foreach (var m in maps)
        {
            if (m == null || !Groups.TryGetValue(m.GetMapIcon(), out string group)) continue;
            string name = NameOf(m);
            if (string.IsNullOrEmpty(name)) continue;
            name = System.Text.RegularExpressions.Regex.Replace(name, @"(?<=\S)\(", " (");
            var scene = m.GetAdditiveScene();
            if (!seen.Add(group + "|" + name + "|" + scene)) continue;
            list.Add(new Place { Name = name, Group = group, Spot = new Spot { Scene = scene, Pos = m.GetGamePos(), Label = name } });
        }
        return list.OrderBy(p => System.Array.IndexOf(GroupOrder, p.Group)).ThenBy(p => p.Name).ToList();
    }

    private static string NameOf(IMap m)
    {
        string s = null;
        if (m is IMapBuildingText b) s = b.GetIconStr();
        if (string.IsNullOrEmpty(s) && m is IMapTransfer t) s = t.GetHoverDesc();
        if (string.IsNullOrEmpty(s) && m is IMapPortal p) s = p.GetHoverTitle();
        if (string.IsNullOrEmpty(s) && m is IMapSceneItem si) s = si.GetHoverTitle();
        if (string.IsNullOrEmpty(s) && m is IMapGameObject go) s = go.GetHoverTitle();
        return string.IsNullOrEmpty(s) || s.StartsWith("#") ? null : s.Trim();
    }

    public static bool TryMapMarker(out Spot spot)
    {
        spot = default;
        var marks = Module<MapMarkModule>.Self.markIcons;
        if (marks == null || marks.Count == 0) return false;
        var mark = marks.FirstOrDefault(m => m.scene == Game.Scene) ?? marks[0];
        spot = new Spot { Scene = mark.scene, Pos = mark.gamePos, Label = "your map marker" };
        return true;
    }

    public static string ToMapMarker() =>
        TryMapMarker(out var s) ? Go(s) : "No map marker. Right-click the map to place one.";

    // Returns a message for the status line. Same-scene jumps move the player
    // directly; other scenes go through the game's own scene loader.
    public static string Go(Spot to) => Go(to, out _);

    public static string Go(Spot to, out bool going)
    {
        var here = Here;
        going = TryGo(to, out string message);
        if (going) BackStack.Add(here);
        return message;
    }

    private static bool TryGo(Spot to, out string message)
    {
        message = Game.Blocked;
        if (message != null) return false;

        if (to.Scene == Game.Scene)
        {
            Vector3 land = to.Pos;
            if (!to.Exact && !Ground(to.Pos, out land))
            {
                message = "No ground found at " + to.Label + ". The terrain may not be loaded yet.";
                return false;
            }
            Game.PlayerPos = land;
            message = "Went to " + to.Label + ". Back returns you.";
            return true;
        }

        // Ruins set up and clean up their run at their own doors.
        if (Game.IsRuin(Game.Scene) || Game.IsRuin(to.Scene))
        {
            message = "Ruins can only be entered and left through their own door.";
            return false;
        }
        var rot = Game.Player.GameRot.eulerAngles;
        bool going = Game.Scenario.LoadScenario(to.Scene, new PosRot(to.Pos, rot));
        message = going ? "Going to " + to.Label + "…" : "The game refused to load " + Game.AreaName(to.Scene) + " from here.";
        return going;
    }

    public static string Back()
    {
        if (BackStack.Count == 0) return "Nothing to go back to.";
        int top = BackStack.Count - 1;
        var to = BackStack[top];
        bool done = to.NpcId != 0 ? People.TryReturn(to, out string message) : TryGo(to, out message);
        if (done) BackStack.RemoveAt(top);
        return message;
    }

    // Map icons often sit in the middle of a building, so the exact point can be
    // inside walls. Search rings around it for open, walkable ground near the
    // expected height: nothing overhead and room for the player to stand.
    // A map marker may carry no height, so then the highest walkable hit counts.
    private static bool Ground(Vector3 pos, out Vector3 land)
    {
        land = pos;
        bool knownHeight = Mathf.Abs(pos.y) > 0.01f;
        for (float r = 0; r <= 20f; r += 2f)
        {
            int steps = r == 0 ? 1 : 12;
            for (int i = 0; i < steps; i++)
            {
                float a = i * Mathf.PI * 2 / steps;
                var p = new Vector3(pos.x + Mathf.Cos(a) * r, pos.y, pos.z + Mathf.Sin(a) * r);
                if (Standable(p, knownHeight, out land)) return true;
            }
        }
        return false;
    }

    private static bool Standable(Vector3 p, bool knownHeight, out Vector3 land)
    {
        land = p;
        Vector3 from = knownHeight ? p + Vector3.up * 6f : new Vector3(p.x, 2000f, p.z);
        var hits = Physics.RaycastAll(from, Vector3.down, knownHeight ? 12f : 4000f, ~0, QueryTriggerInteraction.Ignore);
        foreach (var h in hits.OrderBy(h => knownHeight ? Mathf.Abs(h.point.y - p.y) : -h.point.y))
        {
            if (h.normal.y < 0.7f) continue;
            if (knownHeight && Mathf.Abs(h.point.y - p.y) > 4f) continue;
            var feet = h.point + Vector3.up * 0.05f;
            if (Physics.Raycast(feet + Vector3.up * 0.2f, Vector3.up, 4f, ~0, QueryTriggerInteraction.Ignore)) continue;
            if (Physics.CheckCapsule(feet + Vector3.up * 0.45f, feet + Vector3.up * 1.6f, 0.35f, ~0, QueryTriggerInteraction.Ignore)) continue;
            land = feet;
            return true;
        }
        return false;
    }
}
