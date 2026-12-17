using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LocalResearchSearch;

[StaticConstructorOnStartup]
internal static class SearchFix
{
    static readonly Type Optimizer = AccessTools.TypeByName("ResearchTabOptimizer.ResearchSearchOptimizer");
    static readonly FieldInfo Index = AccessTools.Field(Optimizer, "researchIndex");
    static readonly MethodInfo Matches = AccessTools.Method(Optimizer, "IndexMatches");
    static readonly MethodInfo Sync = AccessTools.Method(Optimizer, "SynchronizeObservedCachesLocked");
    static readonly object Gate = AccessTools.Field(Optimizer, "IndexLock").GetValue(null);
    static readonly Func<string,string> Pinyin;
    static readonly Func<List<ResearchProjectDef>> Managed;
    static readonly Func<ResearchProjectDef,bool> Undiscovered;
    static readonly HashSet<ResearchProjectDef> Hidden = new();
    static readonly HashSet<Def> Masked = new();
    static object prepared;
    static bool settingsChanged;

    static SearchFix()
    {
        var h = new Harmony("ch4acko3.researchsearch");
        HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(SearchFix),name);
        h.Patch(AccessTools.Method(typeof(Game),"FinalizeInit"),postfix:Hook(nameof(AfterInit)));
        if (ModsConfig.IsActive("cedaro.pinyinquicksearch"))
        {
            var tool = AccessTools.TypeByName("PinyinQuickSearch.PinyinTool");
            Pinyin = AccessTools.Method(tool,"GetSearchTerm",new[]{typeof(string)}).CreateDelegate<Func<string,string>>();
            h.Patch(AccessTools.Method("PinyinQuickSearch.PinyinModSettings:ExposeData"),postfix:Hook(nameof(SettingsSaved)));
            h.Patch(AccessTools.Method(Optimizer,"IsSimpleSearchText"),prefix:Hook(nameof(CheckSeparators)));
        }
        if (ModsConfig.IsActive("aoba.framework"))
        {
            var utility = AccessTools.TypeByName("Fortified.ResearchDiscoveryUtility");
            Managed = AccessTools.PropertyGetter(utility,"ManagedProjects").CreateDelegate<Func<List<ResearchProjectDef>>>();
            Undiscovered = AccessTools.Method(utility,"IsUndiscovered").CreateDelegate<Func<ResearchProjectDef,bool>>();
        }
        h.Patch(AccessTools.Method(Optimizer,"BuildSearchIndex"),prefix:Hook(nameof(CollectMasked)),transpiler:Hook(nameof(SearchLabels)));
        h.Patch(AccessTools.Method(Optimizer,"RefreshForResearchWindow"),prefix:Hook(nameof(NeedsRefresh)));
        h.Patch(AccessTools.Method(Optimizer,"PrewarmResearchWindowGrouping"),prefix:Hook(nameof(NeedsGrouping)),postfix:Hook(nameof(Remember)));
    }

    static void AfterInit()
    {
        prepared = null;
        LongEventHandler.ExecuteWhenFinished(() =>
        {
            if (Current.Game == null || MainButtonDefOf.Research.TabWindow is not MainTabWindow_Research window) return;
            try
            {
                AccessTools.Field(typeof(MainTabWindow_Research),"cachedUnlockedDefsGroupedByPrerequisites").SetValue(window,null);
                AccessTools.Method(Optimizer,"ResearchWindowPreOpenPostfix").Invoke(null,new object[]{window});
            }
            catch (Exception e)
            {
                prepared = null;
                Log.Warning("[LocalResearchSearch] Deferred warmup to first open: " + e);
            }
        });
    }
    static void SettingsSaved()
    {
        if (Scribe.mode == LoadSaveMode.Saving) settingsChanged = true;
    }

    static bool Flag(object index, string name) => (bool)AccessTools.Field(index.GetType(), name).GetValue(index);
    static bool NeedsRefresh()
    {
        lock (Gate)
        {
            var index = Index.GetValue(null);
            if (index == null || !(bool)Matches.Invoke(null,new object[]{index,DefDatabase<ResearchProjectDef>.AllDefsListForReading,LanguageDatabase.activeLanguage})) return true;
            if (Managed != null && !Hidden.SetEquals(Managed().Where(Undiscovered))) return true;
            Sync.Invoke(null,new[]{index});
            return !Flag(index,"EffectiveUnlocksCaptured") || !Flag(index,"DerivedCachesValid");
        }
    }

    static bool NeedsGrouping()
    {
        var index = Index.GetValue(null);
        if (index == null || index != prepared || settingsChanged || Flag(index,"WindowGroupingCaptureFailed")) return true;
        var type = index.GetType();
        return !Equals(AccessTools.Field(type,"DataVersion").GetValue(index),
                       AccessTools.Field(type,"WindowGroupingCapturedDataVersion").GetValue(index));
    }

    static void Remember()
    {
        prepared = Index.GetValue(null);
        settingsChanged = false;
    }

    static void CollectMasked(object __0)
    {
        if (Managed == null) return;
        Hidden.Clear();
        Masked.Clear();
        if (Current.Game == null) return;
        var unlocks = (Dictionary<ResearchProjectDef,List<Def>>)AccessTools.Field(__0.GetType(),"EffectiveUnlocksByProject").GetValue(__0);
        foreach (var project in Managed())
            if (Undiscovered(project))
            {
                Hidden.Add(project);
                if (unlocks.TryGetValue(project,out var list)) Masked.UnionWith(list);
            }
    }

    static string Label(Def def)
    {
        if (Masked.Contains(def)) return null;
        return Pinyin == null || string.IsNullOrEmpty(def.label) ? def.label : Pinyin(def.label);
    }

    static IEnumerable<CodeInstruction> SearchLabels(IEnumerable<CodeInstruction> instructions)
    {
        var label = AccessTools.Field(typeof(Def),"label");
        foreach (var c in instructions)
        {
            if (c.LoadsField(label))
            {
                c.opcode = OpCodes.Call;
                c.operand = AccessTools.Method(typeof(SearchFix),nameof(Label));
            }
            yield return c;
        }
    }

    // Pinyin uses | between spellings. Keep those labels in the fast substring index.
    static void CheckSeparators(ref string __0)
    {
        if (__0.Contains('|')) __0 = __0.Replace('|',' ');
    }
}
