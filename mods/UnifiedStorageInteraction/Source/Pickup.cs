using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using UnityEngine;
using RimWorld;
using Verse;
using Verse.AI;

namespace UnifiedStorageInteraction;

internal static partial class StorageMenu
{
    sealed class PickupRow : FloatMenuOption
    {
        float since = -1f;
        bool expanded;
        ItemMenu owner;

        public override bool DoGUI(Rect rect, bool colonistOrdering, FloatMenu menu)
        {
            owner = (ItemMenu)menu;
            expanded = false;
            return base.DoGUI(rect, colonistOrdering, menu) && !expanded;
        }

        internal PickupRow(List<FloatMenuOption> rows, Order kind, SlotGroup shelf, List<Pawn> pawns)
            : base("", null)
        {
            var items = rows.Select(Target).Distinct().ToList();
            foreach (var row in rows)
            {
                var stack = Target(row);
                row.extraPartWidth = 72f;
                row.extraPartRightJustified = true;
                row.extraPartOnGUI = rect =>
                {
                    var anchor = Text.Anchor;
                    Text.Anchor = TextAnchor.MiddleRight;
                    rect.x -= 6f;
                    Widgets.Label(rect, $"×{stack.stackCount}");
                    Text.Anchor = anchor;
                    return false;
                };
            }
            var first = items[0];
            iconThing = first;
            extraPartWidth = 58f;
            extraPartRightJustified = true;
            extraPartOnGUI = rect =>
            {
                bool clicked = Widgets.ButtonText(rect, "USI_Stacks".Translate() + " ▶");
                if (Event.current.type == EventType.Repaint)
                {
                    if (!Mouse.IsOver(rect)) since = -1f;
                    else if (since < 0) since = Time.realtimeSinceStartup;
                }
                if (clicked || (Event.current.type == EventType.Repaint && since >= 0 &&
                    Time.realtimeSinceStartup - since >= 0.14f))
                {
                    owner.Expand(rows, UI.MousePositionOnUIInverted.y - rect.height / 2);
                }
                expanded = clicked;
                return clicked;
            };
            Label = "USI_Total".Translate(first.LabelNoCount, items.Sum(t => t.stackCount), items.Count);
            var eligible = rows.Where(o => !o.Disabled).Select(Target).Distinct().ToList();
            if (eligible.Count == 0) { tooltip = rows[0].Label; return; }
            mouseoverGuiAction = _ => hoveredStacks = eligible;
            tooltip = kind == Order.Pickup ? "USI_All".Translate().ToString() : "USI_Some".Translate().ToString();
            action = () =>
            {
                int max = Pick(eligible, shelf, pawns, 0);
                if (max == 0) { Messages.Message("USI_Empty".Translate(), MessageTypeDefOf.RejectInput, false); return; }
                if (kind == Order.Pickup) Pick(eligible, shelf, pawns, max);
                else Find.WindowStack.Add(new Dialog_Slider(n => "USI_Pickup".Translate() + $" {first.LabelNoCount} ×{n}", 1, max,
                    n => Pick(eligible, shelf, pawns, n)));
            };
        }
    }

    static List<FloatMenuOption> Collapse(IEnumerable<FloatMenuOption> rows, Order kind, SlotGroup shelf, List<Pawn> pawns)
    {
        var result = new List<FloatMenuOption>();
        var piles = new Dictionary<(ThingDef, ThingDef, string), List<List<FloatMenuOption>>>();
        foreach (var row in rows)
        {
            var t = Target(row);
            if (t.def.stackLimit <= 1 || row.extraPartOnGUI != null) { result.Add(row); continue; }
            var key = (t.def, t.Stuff, t.LabelNoCount);
            if (!piles.TryGetValue(key, out var sets)) piles[key] = sets = new();
            var set = sets.FirstOrDefault(s => Target(s[0]).CanStackWith(t) && t.CanStackWith(Target(s[0])));
            if (set == null) sets.Add(set = new());
            set.Add(row);
        }
        foreach (var set in piles.Values.SelectMany(v => v))
            if (set.Select(Target).Distinct().Count() > 1) result.Add(new PickupRow(set, kind, shelf, pawns));
            else result.AddRange(set);
        return result;
    }

    // Zero requests a capacity preview. Recheck each stack when the slider is confirmed.
    internal static int Pick(List<Thing> items, SlotGroup shelf, List<Pawn> pawns, int requested)
    {
        var pawn = pawns.Single();
        var inv = pawn.TryGetComp<CompInventory>();
        if (inv == null || !pawn.CanTakeOrder || pawn.Downed) return 0;
        float weight = inv.GetAvailableWeight(), bulk = inv.GetAvailableBulk(false);
        int total = 0;
        foreach (var t in items)
        {
            if (!Valid(t, shelf, pawns) || !pawn.CanReach(t, PathEndMode.Touch, Danger.Deadly) ||
                !inv.CanFitInInventory(t, out int n)) continue;
            float w = t.GetStatValue(StatDefOf.Mass), b = t.GetStatValue(CE_StatDefOf.Bulk);
            if (w > 0) n = Math.Min(n, (int)(weight / w));
            if (b > 0) n = Math.Min(n, (int)(bulk / b));
            if (requested > 0) n = Math.Min(n, requested - total);
            if (n <= 0) break;
            if (!pawn.CanReserve(t, 10, n)) continue;
            if (requested > 0)
            {
                if (!Fresh(t, pawns, pickupOnly: true).Any()) continue;
                var job = JobMaker.MakeJob(JobDefOf.TakeInventory, t);
                job.count = n;
                if (!pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc, requestQueueing: total > 0)) break;
                t.SetForbidden(false, false);
            }
            total += n;
            weight -= w * n;
            bulk -= b * n;
            if (total == requested) break;
        }
        if (requested > 0 && total > 0) HarmonyLib.AccessTools.Method("CombatExtended.Utility_HoldTracker:Notify_HoldTrackerItem").Invoke(null, new object[] { pawn, items[0], total });
        return total;
    }
}
