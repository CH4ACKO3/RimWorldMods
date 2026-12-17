using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace SimpleShelter;

[StaticConstructorOnStartup]
static class Hooks
{
    public static readonly JobDef Return = DefDatabase<JobDef>.GetNamed("SimpleShelter_Return");
    public static readonly Type Guest = AccessTools.TypeByName("Hospitality.CompGuest");
    static Hooks()
    {
        var h = new Harmony("ch4acko3.simpleshelter");
        h.Patch(AccessTools.PropertyGetter(typeof(Pawn_PlayerSettings), nameof(Pawn_PlayerSettings.EffectiveAreaRestrictionInPawnCurrentMap)),
                postfix: new HarmonyMethod(typeof(Hooks), nameof(OverrideArea)));
        if (Guest?.GetProperty("GuestArea")?.GetMethod is { } getter)
            h.Patch(getter, postfix: new HarmonyMethod(typeof(Hooks), nameof(OverrideGuest)));
    }

    static void OverrideArea(Pawn ___pawn, ref Area __result)
    {
        if (Shelter.For(___pawn) is { } area) __result = area;
    }

    static void OverrideGuest(ThingComp __instance, ref Area __result)
    {
        if (__instance.parent is Pawn p && p.Faction != Faction.OfPlayer && Shelter.For(p) is { } area) __result = area;
    }
}

public sealed class Shelter : MapComponent
{
    static readonly ConditionalWeakTable<Map, Shelter> active = new();
    public Area Zone { get; private set; }
    public bool On { get; private set; }
    int zoneId = -1;
    bool resume;

    public Shelter(Map map) : base(map) { }
    public override void ExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            zoneId = Zone?.ID ?? -1;
            resume = On;
        }
        Scribe_Values.Look(ref zoneId, "zone", -1);
        Scribe_Values.Look(ref resume, "on");
    }

    public override void FinalizeInit()
    {
        var areas = map.areaManager.AllAreas.OfType<Area_Allowed>();
        Zone = areas.FirstOrDefault(a => a.ID == zoneId);
        if (Zone == null && zoneId == -1)
            Zone = areas.FirstOrDefault(a => a.Label == "安全区" || a.Label?.EndsWith("#safe", StringComparison.OrdinalIgnoreCase) == true);
        if (resume && Zone?.TrueCount > 0) Enable();
    }

    internal void Enable()
    {
        On = true;
        active.AddOrUpdate(map, this);
    }

    public void Select(Area area)
    {
        if (On) Stop();
        Zone = area;
    }

    public void Toggle()
    {
        if (On) { Stop(); return; }
        if (Zone == null || Zone.TrueCount == 0 || !map.areaManager.AllAreas.Contains(Zone)) return;
        Enable();
        Recall();
    }

    void Stop()
    {
        On = false;
        active.Remove(map);
        foreach (var p in map.mapPawns.AllPawnsSpawned.ToArray())
            if (p.CurJobDef == Hooks.Return) p.jobs.EndCurrentJob(JobCondition.InterruptForced);
    }

    public override void MapRemoved() => active.Remove(map);

    static bool Included(Pawn p)
    {
        if (p.Dead || p.IsPrisoner || p.Drafted || p.InMentalState) return false;
        if (p.Faction == Faction.OfPlayer)
            return p.IsColonist || p.IsColonyMech || (p.RaceProps.Animal && !p.Roamer && p.playerSettings?.SupportsAllowedAreas == true);
        if (!p.RaceProps.Humanlike || p.HostileTo(Faction.OfPlayer)) return false;
        var lord = p.GetLord();
        return lord?.CurLordToil?.GetType().FullName == "Hospitality.LordToil_VisitPoint" ||
               (lord?.LordJob is LordJob_VisitColony && lord.CurLordToil is LordToil_DefendPoint);
    }

    internal static Area For(Pawn p) =>
        p?.Map is { } m && active.TryGetValue(m, out var state) && Included(p) ? state.Zone : null;

    public override void MapComponentTick()
    {
        if (Zone == null || (Zone.TrueCount > 0 && Find.TickManager.TicksGame % 120 != 0)) return;
        if (!map.areaManager.AllAreas.Contains(Zone) || Zone.TrueCount == 0)
        {
            if (On) Stop();
            Zone = null;
            return;
        }
        if (On) Recall();
    }

    void Recall()
    {
        List<IntVec3> cells = null;
        foreach (var p in map.mapPawns.AllPawnsSpawned.ToArray())
        {
            if (!Included(p) || p.Downed || p.jobs == null || p.roping?.IsRoped == true ||
                p.CurJob?.exitMapOnArrival == true || p.CurJobDef == Hooks.Return ||
                p.carryTracker?.CarriedThing is Pawn || !p.health.capacities.CapableOf(PawnCapacityDefOf.Moving)) continue;
            if (Zone[p.Position])
            {
                if (p.CurJob?.AnyTargetOutsideArea(Zone) == true && p.CurJob.def.playerInterruptible && !p.CurJob.playerForced && p.CurJobDef != JobDefOf.LayDown)
                    p.jobs.EndCurrentJob(JobCondition.InterruptForced);
                continue;
            }
            if (p.CurJobDef?.playerInterruptible == false || p.stances?.FullBodyBusy == true) continue;
            cells ??= Zone.ActiveCells.Where(c => c.Standable(map) && !c.ContainsStaticFire(map)).ToList();
            if (cells.Count == 0) continue;
            int start = p.thingIDNumber % cells.Count;
            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[(start + i) % cells.Count];
                if (!p.CanReach(cell, PathEndMode.OnCell, Danger.Deadly)) continue;
                var job = JobMaker.MakeJob(Hooks.Return, cell);
                p.jobs.StartJob(job, JobCondition.InterruptForced);
                if (cells.Count > 1) cells.RemoveAt((start + i) % cells.Count);
                break;
            }
        }
    }
}

public sealed class Button : MainButtonWorker
{
    public override void DoButton(Rect rect)
    {
        var state = Find.CurrentMap?.GetComponent<Shelter>();
        if (state == null || Disabled) { base.DoButton(rect); return; }
        var e = Event.current;
        if (Mouse.IsOver(rect) && e.type == EventType.MouseDown && e.button == 1)
        {
            e.Use();
            Choose(state);
            return;
        }
        if (Widgets.ButtonTextSubtle(rect, "", 0f)) InterfaceTryActivate();
        if (state.On) Widgets.DrawBoxSolid(rect.ContractedBy(2), new Color(.69f,.23f,.12f,.95f));
        var anchor = Text.Anchor;
        var font = Text.Font;
        Text.Anchor = TextAnchor.MiddleCenter;
        Text.Font = GameFont.Small;
        Widgets.Label(rect, state.On ? "解除" : "避难");
        Text.Anchor = anchor;
        Text.Font = font;
        TooltipHandler.TipRegion(rect, $"安全区：{state.Zone?.Label ?? "未指定"}\n左键{(state.On ? "解除" : "开启")}避难，右键选择区域。");
    }

    public override void Activate()
    {
        var state = Find.CurrentMap.GetComponent<Shelter>();
        if (!state.On && !(state.Zone?.TrueCount > 0)) { Choose(state); return; }
        state.Toggle();
        Messages.Message(state.On ? "开始避难：" + state.Zone.Label : "已解除避难", MessageTypeDefOf.NeutralEvent, false);
    }

    static void Choose(Shelter state)
    {
        var options = new List<FloatMenuOption>();
        foreach (var area in Find.CurrentMap.areaManager.AllAreas.OfType<Area_Allowed>())
        {
            var label = (state.Zone == area ? "[当前] " : "") + area.Label + $"  ({area.TrueCount} 格)";
            options.Add(new FloatMenuOption(label, area.TrueCount == 0 ? null : () => {
                bool wasOn = state.On;
                state.Select(area);
                if (wasOn) state.Toggle();
                Messages.Message("安全区：" + area.Label, MessageTypeDefOf.NeutralEvent, false);
            }));
        }
        if (options.Count > 0) Find.WindowStack.Add(new FloatMenu(options));
        else Messages.Message("请先在「区域」中绘制活动区。", MessageTypeDefOf.RejectInput, false);
    }
}
