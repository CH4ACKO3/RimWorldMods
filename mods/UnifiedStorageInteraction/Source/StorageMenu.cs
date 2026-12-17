using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace UnifiedStorageInteraction;

[StaticConstructorOnStartup]
[HarmonyPatch(typeof(FloatMenuMakerMap), "GetProviderOptions")]
internal static partial class StorageMenu
{
    static StorageMenu() => new Harmony("ch4acko3.unifiedstorageinteraction").PatchAll(typeof(StorageMenu).Assembly);

    static readonly AccessTools.FieldRef<FloatMenu, List<FloatMenuOption>> Rows =
        AccessTools.FieldRefAccess<FloatMenu, List<FloatMenuOption>>("options");

    [ThreadStatic] static Thing validating;
    [ThreadStatic] static Batch active;
    internal static Dictionary<(Pawn, WorkGiver_Scanner), HashSet<Thing>> scans => active?.candidates;

    // FloatMenu plays its own open sound before the derived constructor runs.
    [HarmonyPatch(typeof(SoundStarter), nameof(SoundStarter.PlayOneShotOnCamera))]
    static class SubmenuSound
    {
        [ThreadStatic] internal static bool opening;
        static bool Prefix(SoundDef __0) => !opening || __0 != SoundDefOf.FloatMenu_Open;
    }

    static ItemMenu Show(Func<ItemMenu> create)
    {
        ItemMenu menu;
        SubmenuSound.opening = true;
        try { menu = create(); }
        finally { SubmenuSound.opening = false; }
        Find.WindowStack.Add(menu);
        return menu;
    }

    [HarmonyPatch(typeof(MouseoverSounds), nameof(MouseoverSounds.DoRegion), typeof(Rect))]
    static class GroupHover
    {
        [ThreadStatic] internal static bool drawing;
        static bool Prefix() => !drawing;
    }

    // Hover is reported during GUI repaint. Draw once in the next map pass.
    static Thing hovered;
    static List<Thing> hoveredStacks;

    [HarmonyPatch(typeof(SelectionDrawer), nameof(SelectionDrawer.DrawSelectionOverlays))]
    static class HoverPreview
    {
        static void Postfix()
        {
            var single = hovered;
            var stacks = hoveredStacks;
            hovered = null;
            hoveredStacks = null;
            if ((single == null && stacks == null) || Find.ScreenshotModeHandler.Active) return;
            if (single != null) Draw(single);
            else foreach (var t in stacks) Draw(t);
        }

        static void Draw(Thing t)
        {
            if (t.Spawned && t.Map == Find.CurrentMap && !t.Position.Fogged(t.Map))
                SelectionDrawer.DrawSelectionBracketFor(t);
        }
    }

    sealed class Group : FloatMenuOption
    {
        internal readonly SlotGroup shelf;
        internal readonly List<FloatMenuOption> items;
        readonly List<Pawn> pawns;
        readonly string verb;
        float since = -1f;

        internal Group(SlotGroup shelf, List<Pawn> pawns, string verb, List<FloatMenuOption> items)
            : base(verb + "  (" + items.Count + ")  ▶", null, playSelectionSound: false)
        {
            this.shelf = shelf;
            this.items = items;
            this.pawns = pawns;
            this.verb = verb;
            action = () => Open(null, 0);
        }

        internal void Open(FloatMenu parent, float y)
        {
            Show(() => new ItemMenu(items, verb, shelf, pawns, parent, y));
        }

        public override bool DoGUI(Rect rect, bool colonistOrdering, FloatMenu menu)
        {
            if (Event.current.type == EventType.Repaint)
            {
                if (!Mouse.IsOver(rect)) since = -1f;
                else if (since < 0) since = Time.realtimeSinceStartup;
                else if (Time.realtimeSinceStartup - since >= 0.14f &&
                    Find.WindowStack.WindowOfType<ItemMenu>()?.source != items)
                    Open(menu, menu.windowRect.y + rect.y);
            }
            GroupHover.drawing = Event.current.type == EventType.Repaint;
            try { return base.DoGUI(rect, colonistOrdering, menu); }
            finally { GroupHover.drawing = false; }
        }
    }

    class ItemMenu : FloatMenu
    {
        readonly SlotGroup shelf;
        readonly List<Pawn> pawns;
        readonly FloatMenu parent;
        readonly float anchor;
        ItemMenu child;

        internal void Expand(List<FloatMenuOption> rows, float y)
        {
            if (child?.source == rows && child.IsOpen) return;
            child = Show(() => new StackMenu(rows, shelf, pawns, this, y));
        }
        internal readonly List<FloatMenuOption> source;

        internal ItemMenu(List<FloatMenuOption> items, string verb, SlotGroup shelf, List<Pawn> pawns,
            FloatMenu parent = null, float anchor = 0) : base(items, parent == null ? verb : null)
        {
            this.shelf = shelf;
            this.pawns = pawns;
            this.parent = parent;
            this.anchor = anchor;
            source = items;
            soundAppear = soundClose = null;
            givesColonistOrders = true;
        }

        protected override void SetInitialSizeAndPosition()
        {
            base.SetInitialSizeAndPosition();
            if (parent == null) return;
            var r = parent.windowRect;
            bool right = r.xMax + windowRect.width <= UI.screenWidth;
            if (parent is ItemMenu middle && middle.parent != null)
            {
                // Keep the stack list on the outside of the cascade.
                right = r.xMin >= middle.parent.windowRect.xMax;
                float shift = right ? Mathf.Min(0, UI.screenWidth - r.xMax - windowRect.width)
                                    : Mathf.Max(0, windowRect.width - r.xMin);
                shift = Mathf.Clamp(shift, -middle.parent.windowRect.xMin, UI.screenWidth - middle.parent.windowRect.xMax);
                middle.parent.windowRect.x += shift;
                middle.windowRect.x += shift;
                r = middle.windowRect;
            }
            windowRect.x = Mathf.Clamp(right ? r.xMax : r.xMin - windowRect.width, 0, Mathf.Max(0, UI.screenWidth - windowRect.width));
            windowRect.y = Mathf.Clamp(anchor, 0, Mathf.Max(0, UI.screenHeight - windowRect.height));
            parent.vanishIfMouseDistant = vanishIfMouseDistant = false;
        }

        public override void DoWindowContents(Rect rect)
        {
            if (!IsOpen) return;
            if (parent != null)
            {
                var point = UI.MousePositionOnUIInverted;
                if (!parent.IsOpen || (!parent.windowRect.ExpandedBy(32).Contains(point) &&
                    !windowRect.ExpandedBy(32).Contains(point) &&
                    !(child?.IsOpen == true && child.windowRect.ExpandedBy(32).Contains(point))))
                {
                    Close(false);
                    return;
                }
            }
            base.DoWindowContents(rect);
        }

        public override void PostClose()
        {
            hovered = null;
            hoveredStacks = null;
            if (child?.IsOpen == true) child.Close(false);
            if (parent is ItemMenu middle)
            {
                middle.child = null;
                middle.vanishIfMouseDistant = middle.parent == null;
            }
            else if (parent != null) parent.vanishIfMouseDistant = true;
            base.PostClose();
        }

        public override void PreOptionChosen(FloatMenuOption opt)
        {
            if (parent is ItemMenu middle)
            {
                middle.child = null;
                middle.parent?.Close(false);
            }
            parent?.Close(false);
            if (opt is PickupRow) return;
            var item = Target(opt);
            opt.Disabled = true;
            if (!Valid(item, shelf, pawns)) return;
            opt.action = Fresh(item, pawns).FirstOrDefault(o => o.Label == opt.Label)?.action;
        }
    }

    // WindowStack replaces windows of the same concrete type.
    sealed class StackMenu : ItemMenu
    {
        internal StackMenu(List<FloatMenuOption> rows, SlotGroup shelf, List<Pawn> pawns, ItemMenu parent, float y)
            : base(rows, null, shelf, pawns, parent, y) { }
    }

    static bool Valid(Thing item, SlotGroup shelf, List<Pawn> pawns) =>
        item != null && item.Spawned && item.Map == Find.CurrentMap &&
        item.Position.GetSlotGroup(item.Map) == shelf && pawns.SequenceEqual(Find.Selector.SelectedPawns);

    static List<FloatMenuOption> Fresh(Thing item, List<Pawn> pawns, bool pickupOnly = false)
    {
        try
        {
            validating = item;
            if (pickupOnly) pickupCheck = new();
            return FloatMenuMakerMap.GetOptions(new List<Pawn>(pawns), item.Position.ToVector3Shifted(), out _)
                .Where(o => Target(o) == item && !o.Disabled && (!pickupOnly || pickupCheck.Contains(o))).ToList();
        }
        finally { validating = null; pickupCheck = null; }
    }

    static Thing Target(FloatMenuOption opt) => opt.revalidateClickTarget ?? opt.iconThing;

    [ThreadStatic] static HashSet<FloatMenuOption> pickupCheck;
    internal enum Order { Other, Pickup, Quantity, Wear, Utility, Equip, Consume, Merge, Work }

    [HarmonyPatch]
    static class ItemOrders
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            var args = new[] { typeof(Thing), typeof(FloatMenuContext) };
            // Include overrides from loaded mods, even when they skip the base implementation.
            return typeof(FloatMenuOptionProvider).AllSubclasses().Append(typeof(FloatMenuOptionProvider))
                .Select(t => t.GetMethod("GetOptionsFor", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public, null, args, null))
                .Where(m => m != null && !m.IsAbstract && !m.ContainsGenericParameters &&
                    m.ReturnType == typeof(IEnumerable<FloatMenuOption>));
        }

        static void Postfix(FloatMenuOptionProvider __instance, Thing __0, ref IEnumerable<FloatMenuOption> __result)
        {
            if (active == null && pickupCheck == null) return;
            var kind = __instance switch
            {
                FloatMenuOptionProvider_Wear when __0 is Apparel a && a.def.apparel.LastLayer.IsUtilityLayer => Order.Utility,
                FloatMenuOptionProvider_Wear => Order.Wear,
                FloatMenuOptionProvider_Ingest => Order.Consume,
                FloatMenuOptionProvider_Equip => Order.Equip,
                FloatMenuOptionProvider_PickUpItem => Order.Pickup,
                _ when __instance.GetType().FullName == "CombatExtended.FloatMenuOptionProvider_PickUp" => Order.Pickup,
                _ => Order.Other
            };
            if (kind != Order.Other || active?.items.Contains(__0) == true)
                __result = Mark(__result, kind, __instance.GetType());
        }

        static IEnumerable<FloatMenuOption> Mark(IEnumerable<FloatMenuOption> options, Order kind, Type provider)
        {
            // Both pickup providers yield one/all first (including disabled), then the quantity slider.
            foreach (var option in options)
            {
                if (active != null)
                {
                    if (kind == Order.Other) active.providers[option] = provider;
                    else active.kinds[option] = kind;
                }
                if (kind is Order.Pickup or Order.Quantity)
                {
                    pickupCheck?.Add(option);
                    kind = Order.Quantity;
                }
                yield return option;
            }
        }
    }

    [HarmonyPatch(typeof(FloatMenuOptionProvider_WorkGivers), "GetWorkGiverOption")]
    static class WorkOrders
    {
        static void Postfix(WorkGiverDef __1, FloatMenuOption __result)
        {
            if (active == null || __result == null) return;
            active.kinds[__result] = __1.Worker is WorkGiver_Merge ? Order.Merge : Order.Work;
        }
    }

    // Localized titles may put the action on either side of the item.
    static string ActionTitle(FloatMenuOption option)
    {
        var text = option.Label.StripTags().Trim();
        if (option.Disabled && (text.StartsWith("无法") || text.StartsWith("無法"))) text = text.Substring(2);
        var t = Target(option);
        foreach (var name in new[] { t.Label, t.LabelShort, t.LabelNoCount, t.def.label })
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var item = name.StripTags();
            if (item.Length == 0) continue;
            int index = text.IndexOf(item, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            var title = text.Remove(index, item.Length).Trim(' ', '：', ':', '(', '（', ')', '）', '「', '」', '“', '”');
            if (title.Length is > 0 and <= 40 && title.Any(char.IsLetter) && !title.Any(char.IsDigit))
                return title;
        }
        return null;
    }

    internal sealed class Batch
    {
        internal SlotGroup shelf;
        internal HashSet<Thing> items;
        internal List<Thing> original;
        internal Batch previous;
        internal readonly Dictionary<FloatMenuOption, Type> providers = new();
        internal readonly Dictionary<FloatMenuOption, Order> kinds = new();
        internal readonly Dictionary<(Pawn, WorkGiver_Scanner), HashSet<Thing>> candidates = new();
    }

    static void Prefix(FloatMenuContext context, List<FloatMenuOption> options, out Batch __state)
    {
        __state = null;
        var shelf = context.ClickedCell.GetSlotGroup(context.map);
        if (shelf?.parent is not Building_Storage || shelf.CellsList.Count < 2) return;
        var clicked = context.ClickedThings;
        if (validating != null)
        {
            clicked.Clear();
            clicked.Add(validating);
            return;
        }

        // FloatMenuMap periodically rebuilds options, including once per target cell.
        // Reuse just the headings while this menu lives. Non-item orders still update normally.
        if (Find.WindowStack.WindowOfType<FloatMenuMap>() is FloatMenuMap menu)
        {
            var headings = Rows(menu).OfType<Group>().Where(g => g.shelf == shelf).ToList();
            if (headings.Count != 0)
            {
                clicked.RemoveAll(t => t.def.category == ThingCategory.Item && t.Position.GetSlotGroup(context.map) == shelf);
                options.AddRange(headings);
                return;
            }
        }

        var targets = TargetingParameters.ForThing();
        var items = shelf.HeldThings.Where(t => t.def.category == ThingCategory.Item &&
            !t.Position.Fogged(context.map) && targets.CanTarget(t)).ToHashSet();
        if (items.Count == 0) return;
        __state = new Batch { shelf = shelf, items = items, original = new List<Thing>(clicked), previous = active };
        active = __state;
        clicked.AddRange(items.Except(__state.original));
    }

    static void Postfix(FloatMenuContext context, List<FloatMenuOption> options, Batch __state)
    {
        if (__state == null) return;
        var orders = options.Where(o => __state.items.Contains(Target(o))).ToList();
        options.RemoveAll(o => __state.items.Contains(Target(o)));
        foreach (var option in orders)
        {
            var item = Target(option);
            option.mouseoverGuiAction += _ => hovered = item;
        }
        var names = orders.Select(o => (order: o, kind: __state.kinds.GetValueOrDefault(o))).ToList();
        var inferred = new Dictionary<FloatMenuOption, (Type provider, MethodInfo callback, string title)>();
        // Keep independent providers and callbacks separate. Use the label for display
        // and for distinguishing several commands emitted by the same callback.
        foreach (var source in names.Where(x => x.kind == Order.Other)
            .GroupBy(x => (provider: __state.providers.GetValueOrDefault(x.order), callback: x.order.action?.Method), x => x.order))
        {
            var labeled = source.Select(o => (option: o, title: ActionTitle(o))).ToList();
            var titles = labeled.Select(x => x.title).Where(t => t != null).Distinct().Take(2).ToList();
            foreach (var row in labeled)
            {
                var heading = row.title ?? (source.Key.callback != null && titles.Count == 1 ? titles[0] : null);
                if (heading != null) inferred[row.option] = (source.Key.provider, source.Key.callback, heading);
            }
        }
        foreach (var group in names.GroupBy(x => (x.kind, inferred: inferred.GetValueOrDefault(x.order)), x => x.order))
        {
            string title = group.Key.inferred.title ?? ("USI_" + group.Key.kind).Translate().ToString();
            var rows = context.allSelectedPawns.Count == 1 && (group.Key.kind is Order.Pickup or Order.Quantity) && ModsConfig.IsActive("CETeam.CombatExtended")
                ? Collapse(group, group.Key.kind, __state.shelf, context.allSelectedPawns) : group.ToList();
            options.Add(new Group(__state.shelf, context.allSelectedPawns, title, rows));
        }
    }

    static void Finalizer(FloatMenuContext context, Batch __state)
    {
        if (__state == null) return;
        active = __state.previous;
        context.ClickedThings.Clear();
        context.ClickedThings.AddRange(__state.original);
    }
}

// A global work list depends on the pawn and scanner, not the individual stack.
// Share it only within one menu build, keeping the normal per-target job checks.
[HarmonyPatch(typeof(FloatMenuOptionProvider_WorkGivers), "ScannerShouldSkip")]
internal static class StorageScans
{
    static bool Prefix(Pawn pawn, WorkGiver_Scanner scanner, Thing t, ref bool __result)
    {
        var scans = StorageMenu.scans;
        if (scans == null || t.def.category != ThingCategory.Item || scanner.PotentialWorkThingRequest.Accepts(t))
            return true;
        if (!scans.TryGetValue((pawn, scanner), out var candidates))
            scans[(pawn, scanner)] = candidates = scanner.PotentialWorkThingsGlobal(pawn)?.ToHashSet();
        __result = candidates == null || !candidates.Contains(t) || scanner.ShouldSkip(pawn, forced: true);
        return false;
    }
}
