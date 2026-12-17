using System.Collections.Generic;
using System.Linq;
using System.Xml;
using RimWorld;
using SimpleShelter;
using Verse;

// Read the old component once so saves made during an evacuation retain their normal assignments.
namespace seekiworks_AllowedAreaAutomaticAdapter;

public sealed class Watcher : GameComponent
{
    readonly Dictionary<(int map, int pawn), int> normal = new();
    readonly Dictionary<int,int> guests = new();
    readonly HashSet<int> alerts = new();
    public Watcher(Game game) { }

    public override void ExposeData()
    {
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        var root = Scribe.loader.curXmlParent;
        foreach (var (key, value) in Entries(root["evacuatingDictionary"]))
            if (bool.TryParse(value, out var on) && on && int.TryParse(key.InnerText, out int id)) alerts.Add(id);
        foreach (var (key, value) in Entries(root["backupThingIDNumberAndMapIDToAreaIDDictionary"]))
            if (int.TryParse(key["AAAAmapID"]?.InnerText, out int m) &&
                int.TryParse(key["AAAAthingIDNumber"]?.InnerText, out int p) && int.TryParse(value, out int a))
                normal[(m,p)] = a;
        foreach (var (key, value) in Entries(root["backupAreaDictionary"]))
            if (int.TryParse(key.InnerText, out int id) && int.TryParse(value, out int a)) guests[id] = a;
    }

    static IEnumerable<(XmlNode,string)> Entries(XmlNode dict)
    {
        var k = dict?["keys"]?.FirstChild;
        var v = dict?["values"]?.FirstChild;
        while (k != null && v != null)
        {
            yield return (k,v.InnerText);
            k = k.NextSibling;
            v = v.NextSibling;
        }
    }

    public override void FinalizeInit()
    {
        foreach (var map in Find.Maps.Where(m => alerts.Contains(m.uniqueID)))
        {
            var state = map.GetComponent<Shelter>();
            if (state.Zone?.TrueCount > 0) state.Enable();
            Area Previous(int id) => map.areaManager.AllAreas.FirstOrDefault(a => a.ID == id);
            foreach (var p in map.mapPawns.AllPawnsSpawned)
            {
                if ((!p.RaceProps.Animal || (!p.Roamer && p.playerSettings?.SupportsAllowedAreas == true)) && normal.TryGetValue((map.uniqueID,p.thingIDNumber), out var area) &&
                    p.playerSettings?.AreaRestrictionInPawnCurrentMap?.Label.EndsWith("#safe", System.StringComparison.OrdinalIgnoreCase) == true)
                    p.playerSettings.AreaRestrictionInPawnCurrentMap = Previous(area);
                if (guests.TryGetValue(p.thingIDNumber, out var guestArea) && Hooks.Guest != null &&
                    p.AllComps.FirstOrDefault(c => Hooks.Guest.IsInstanceOfType(c)) is { } comp)
                    Hooks.Guest.GetProperty("GuestArea")?.SetValue(comp, Previous(guestArea));
            }
        }
        normal.Clear();
        guests.Clear();
        alerts.Clear();
    }
}
