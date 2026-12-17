using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace HuntingTrophies;

internal enum Group { Human, Alien, Animal, Large, Insect, Mech, Entity, Boss }

public class Settings : ModSettings
{
    internal int basic = 50;
    internal static readonly int[] Defaults = {100, 100, 100, 20, 100, 60, 40, 10};
    internal int[] percent = (int[])Defaults.Clone();
    internal int Unit(Group group) => Math.Max(1, (basic * percent[(int)group] + 99) / 100);

    public override void ExposeData()
    {
        Scribe_Values.Look(ref basic, "basic", 50);
        for (int i = 0; i < percent.Length; i++)
            Scribe_Values.Look(ref percent[i], ((Group)i).ToString(), Defaults[i]);
    }
}

public class TrophiesMod : Mod
{
    internal static Settings Config;
    private static readonly string[] Names = { "人类异种", "其他人形种族", "普通动物", "大型强兽", "虫族", "机械族", "异象实体", "首领" };
    public TrophiesMod(ModContentPack pack) : base(pack)
    {
        Config = GetSettings<Settings>();
        new Harmony("ch4acko3.huntingtrophies").PatchAll();
    }

    public override string SettingsCategory() => "狩猎纪念碑";
    public override void DoSettingsWindowContents(Rect rect)
    {
        var list = new Listing_Standard();
        list.Begin(rect);
        list.Label($"基准击杀数    {Config.basic}          石雕 ×1（5%）    银雕 ×5（10%）    金雕 ×20（15%）");
        Config.basic = 5 * Mathf.RoundToInt(list.Slider(Config.basic / 5f, 1, 50));
        for (int i = 0; i < Names.Length; i++)
        {
            int n = Config.Unit((Group)i);
            list.Label($"{Names[i]}    ×{Config.percent[i] / 100f:0.##}      {n}  /  {5*n}  /  {20*n}");
            Config.percent[i] = 5 * Mathf.RoundToInt(list.Slider(Config.percent[i] / 5f, 1, 60));
        }
        list.Label("调整后从下一次对应击杀起结算，已发放的雕塑不会重复获得。");
        if (list.ButtonText("恢复默认值"))
        {
            Config.basic = 50;
            Config.percent = (int[])Settings.Defaults.Clone();
        }
        list.End();
    }
}

internal static class Species
{
    internal static string Key(Pawn p)
    {
        if (p.IsMutant) return "mutant/" + p.mutant.Def.defName;
        if (p.def != ThingDefOf.Human) return p.def.defName;
        if (p.genes == null) return "xeno/Baseliner";
        return p.genes.UniqueXenotype ? "custom/" + p.genes.XenotypeLabel : "xeno/" + p.genes.Xenotype.defName;
    }

    internal static string Name(Pawn p) => p.IsMutant ? p.mutant.Def.label :
        p.def == ThingDefOf.Human && p.genes != null ? p.genes.XenotypeLabel : p.def.label;

    internal static Group Class(Pawn p)
    {
        if (p.kindDef?.isBoss == true) return Group.Boss;
        if (p.IsMutant || (p.Faction != null && p.IsEntity)) return Group.Entity;
        if (p.RaceProps.IsMechanoid) return Group.Mech;
        if (p.RaceProps.Insect) return Group.Insect;
        if (p.RaceProps.Humanlike) return p.def == ThingDefOf.Human ? Group.Human : Group.Alien;
        return p.RaceProps.baseBodySize >= 3f && p.kindDef?.combatPower >= 150f ? Group.Large : Group.Animal;
    }
}

public class Ledger : GameComponent
{
    private Dictionary<string,int> kills = new();
    private Dictionary<string,int> issued = new();
    private readonly Dictionary<string,int[]> displays = new();
    internal static readonly int[] Steps = {1,5,20};
    internal static readonly string[] Defs = {"HT_Stone","HT_Silver","HT_Gold"};
    public Ledger(Game game) { }
    public override void ExposeData()
    {
        Scribe_Collections.Look(ref kills, "trophyKills", LookMode.Value, LookMode.Value);
        Scribe_Collections.Look(ref issued, "trophyIssued", LookMode.Value, LookMode.Value);
        kills ??= new();
        issued ??= new();
    }

    internal void Register(string key, int tier, int delta)
    {
        if (!displays.TryGetValue(key, out var slots)) displays[key] = slots = new int[3];
        slots[tier] += delta;
        if (slots[0]+slots[1]+slots[2]==0) displays.Remove(key);
    }

    internal int Bonus(Pawn p) => displays.Count == 0 ? 0 : Bonus(Species.Key(p));
    internal int Bonus(string key)
    {
        if (!displays.TryGetValue(key, out var slots)) return 0;
        for (int i=2; i>=0; i--) if (slots[i]>0) return 5*(i+1);
        return 0;
    }

    internal string Progress(string key, Group group)
    {
        kills.TryGetValue(key, out int count);
        issued.TryGetValue(key, out int tier);
        string next = tier>=3 ? "全部达成" : $"下一级 {Steps[tier]*TrophiesMod.Config.Unit(group)}";
        return $"累计击杀 {count}  ·  {next}\n全局生效 {Bonus(key)}%（同类取最高档）";
    }

    internal void Record(Pawn pawn, Map map, IntVec3 cell, string key, Group group)
    {
        kills.TryGetValue(key, out int count);
        kills[key] = ++count;
        issued.TryGetValue(key, out int tier);
        while (tier<3 && count>=Steps[tier]*TrophiesMod.Config.Unit(group))
        {
            var trophy = (Trophy)ThingMaker.MakeThing(ThingDef.Named(Defs[tier]));
            trophy.Setup(pawn,key,group);
            trophy.SetFaction(Faction.OfPlayer);
            var item = trophy.MakeMinified();
            if (!GenPlace.TryPlaceThing(item,cell,map,ThingPlaceMode.Near))
            {
                item.Destroy();
                return;
            }
            issued[key] = ++tier;
            Messages.Message($"{trophy.LabelNoCount}  ·  累计击杀 {count}，安装后全局加成 {tier*5}%",item,MessageTypeDefOf.PositiveEvent);
        }
    }
}

[HarmonyPatch(typeof(Pawn), nameof(Pawn.Kill))]
internal static class Death
{
    internal static void Prefix(Pawn __instance, DamageInfo? dinfo, out (Map map, IntVec3 cell, string key, Group group) __state)
    {
        __state = default;
        if (Current.ProgramState != ProgramState.Playing || !__instance.Spawned || __instance.Dead ||
            __instance.Faction == Faction.OfPlayer || dinfo?.Instigator?.Faction != Faction.OfPlayer) return;
        __state = (__instance.Map, __instance.Position, Species.Key(__instance), Species.Class(__instance));
    }

    internal static void Postfix(Pawn __instance, (Map map, IntVec3 cell, string key, Group group) __state)
    {
        if (__state.map != null && __instance.Dead)
            Current.Game.GetComponent<Ledger>().Record(__instance,__state.map,__state.cell,__state.key,__state.group);
    }
}

[HarmonyPatch(typeof(Pawn), nameof(Pawn.PreApplyDamage))]
internal static class BonusPatch
{
    internal static void Prefix(Pawn __instance, ref DamageInfo dinfo)
    {
        var source = dinfo.Instigator;
        if (source == null || dinfo.Amount <= 0 || Current.ProgramState != ProgramState.Playing) return;
        bool outgoing = source.Faction == Faction.OfPlayer;
        if (outgoing == (__instance.Faction == Faction.OfPlayer)) return;
        Pawn subject = outgoing ? __instance : source as Pawn;
        if (subject == null) return;
        int percent = Current.Game.GetComponent<Ledger>().Bonus(subject);
        if (percent != 0 && dinfo.Def.ExternalViolenceFor(__instance))
            dinfo.SetAmount(dinfo.Amount * (1f + (outgoing ? percent : -percent) / 100f));
    }
}
