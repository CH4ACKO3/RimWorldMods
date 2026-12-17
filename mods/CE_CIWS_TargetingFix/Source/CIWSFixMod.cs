using System;
using System.Collections.Generic;
using System.Reflection;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace CE_CIWS_TargetingFix;

/// <summary>
/// Persisted user configuration for CE CIWS targeting and collision fixes.
/// </summary>
public sealed class CIWSFixSettings : ModSettings
{
    public bool FixInterceptSolver = true;
    public bool FixFireControlDispersion = true;
    public bool FixProjectileCollision = true;
    public bool FixTargetLockout = true;
    public float RecoilScale = 0.15f;
    public float MinInterceptRadius = 1.25f;

    public override void ExposeData()
    {
        Scribe_Values.Look(ref FixInterceptSolver, nameof(FixInterceptSolver), true);
        Scribe_Values.Look(ref FixFireControlDispersion, nameof(FixFireControlDispersion), true);
        Scribe_Values.Look(ref FixProjectileCollision, nameof(FixProjectileCollision), true);
        Scribe_Values.Look(ref FixTargetLockout, nameof(FixTargetLockout), true);
        Scribe_Values.Look(ref RecoilScale, nameof(RecoilScale), 0.15f);
        Scribe_Values.Look(ref MinInterceptRadius, nameof(MinInterceptRadius), 1.25f);
        Clamp();
    }

    public void Reset()
    {
        FixInterceptSolver = true;
        FixFireControlDispersion = true;
        FixProjectileCollision = true;
        FixTargetLockout = true;
        RecoilScale = 0.15f;
        MinInterceptRadius = 1.25f;
    }

    internal void Clamp()
    {
        RecoilScale = Mathf.Clamp(RecoilScale, 0f, 1f);
        MinInterceptRadius = Mathf.Clamp(MinInterceptRadius, 0.5f, 3.0f);
    }
}

/// <summary>
/// Mod entrypoint exposing settings window for CE CIWS Targeting Fix.
/// </summary>
public sealed class CIWSFixMod : Mod
{
    public static CIWSFixSettings Settings { get; private set; }

    public CIWSFixMod(ModContentPack content) : base(content)
    {
        Settings = GetSettings<CIWSFixSettings>();
    }

    public override string SettingsCategory() => "CECIWSFix_SettingsCategory".Translate();

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var listing = new Listing_Standard();
        listing.Begin(inRect);

        listing.CheckboxLabeled(
            "CECIWSFix_FixInterceptSolver".Translate(),
            ref Settings.FixInterceptSolver,
            "CECIWSFix_FixInterceptSolverDesc".Translate());

        listing.CheckboxLabeled(
            "CECIWSFix_FixFireControlDispersion".Translate(),
            ref Settings.FixFireControlDispersion,
            "CECIWSFix_FixFireControlDispersionDesc".Translate());

        if (Settings.FixFireControlDispersion)
        {
            listing.Label(
                "CECIWSFix_RecoilScale".Translate(Settings.RecoilScale.ToStringPercent()),
                -1f,
                "CECIWSFix_RecoilScaleDesc".Translate());
            Settings.RecoilScale = listing.Slider(Settings.RecoilScale, 0f, 1f);
        }

        listing.CheckboxLabeled(
            "CECIWSFix_FixProjectileCollision".Translate(),
            ref Settings.FixProjectileCollision,
            "CECIWSFix_FixProjectileCollisionDesc".Translate());

        if (Settings.FixProjectileCollision)
        {
            listing.Label(
                "CECIWSFix_MinInterceptRadius".Translate(Settings.MinInterceptRadius.ToString("F2")),
                -1f,
                "CECIWSFix_MinInterceptRadiusDesc".Translate());
            Settings.MinInterceptRadius = listing.Slider(Settings.MinInterceptRadius, 0.5f, 3.0f);
        }

        listing.CheckboxLabeled(
            "CECIWSFix_FixTargetLockout".Translate(),
            ref Settings.FixTargetLockout,
            "CECIWSFix_FixTargetLockoutDesc".Translate());

        listing.Gap(12f);
        if (listing.ButtonText("CECIWSFix_ResetDefaults".Translate()))
        {
            Settings.Reset();
        }

        listing.End();
        Settings.Clamp();
    }
}

/// <summary>
/// Installs Harmony patches onto Combat Extended CIWS verbs and projectiles after defs load.
/// </summary>
[StaticConstructorOnStartup]
internal static class CIWSFixBootstrap
{
    static CIWSFixBootstrap()
    {
        var harmony = new Harmony("CH4AcKO3.CE.CIWSTargetingFix");
        int patchCount = 0;

        patchCount += PatchGenericVerbCIWSTypes(harmony);

        var keepBurstMethod = AccessTools.DeclaredMethod(typeof(VerbCIWS), "KeepBurstOnNoShootLine", new[] { typeof(bool), typeof(ShootLine).MakeByRefType() });
        if (keepBurstMethod != null)
        {
            harmony.Patch(
                keepBurstMethod,
                prefix: new HarmonyMethod(typeof(Patches.Patch_VerbCIWS_Targeting), nameof(Patches.Patch_VerbCIWS_Targeting.Prefix_KeepBurstOnNoShootLine)));
            patchCount++;
        }

        var isFriendlyProjMethod = AccessTools.DeclaredMethod(typeof(VerbCIWSProjectile), "IsFriendlyTo", new[] { typeof(ProjectileCE) });
        if (isFriendlyProjMethod != null)
        {
            harmony.Patch(
                isFriendlyProjMethod,
                prefix: new HarmonyMethod(typeof(Patches.Patch_VerbCIWS_Targeting), nameof(Patches.Patch_VerbCIWS_Targeting.Prefix_IsFriendlyTo_NullGuard)));
            patchCount++;
        }

        var shiftTargetMethod = AccessTools.DeclaredMethod(
            typeof(Verb_LaunchProjectileCE),
            nameof(Verb_LaunchProjectileCE.ShiftTarget),
            new[] { typeof(ShiftVecReport), typeof(Vector3), typeof(float).MakeByRefType(), typeof(bool), typeof(bool) });
        if (shiftTargetMethod != null)
        {
            harmony.Patch(
                shiftTargetMethod,
                prefix: new HarmonyMethod(typeof(Patches.Patch_VerbCIWS_FireControl), nameof(Patches.Patch_VerbCIWS_FireControl.Prefix_ShiftTarget)));
            patchCount++;
        }

        var canCollideMethod = AccessTools.DeclaredMethod(typeof(ProjectileCE_CIWS), "CanCollideWith", new[] { typeof(Thing), typeof(float).MakeByRefType() });
        if (canCollideMethod != null)
        {
            harmony.Patch(
                canCollideMethod,
                prefix: new HarmonyMethod(typeof(Patches.Patch_ProjectileCE_CIWS), nameof(Patches.Patch_ProjectileCE_CIWS.Prefix_CanCollideWith)));
            patchCount++;
        }

        Log.Message($"[CE CIWS Targeting Fix] Installed {patchCount} Harmony patch(es).");
    }

    private static int PatchGenericVerbCIWSTypes(Harmony harmony)
    {
        // Harmony 3 binds the callback to each instantiation of the generic verb.
        if (typeof(Harmony).Assembly.GetName().Version.Major >= 3)
        {
            var verb = typeof(VerbCIWS<>);
            var patch = typeof(Patches.Patch_VerbCIWS_Targeting);
            harmony.Patch(AccessTools.DeclaredMethod(verb, nameof(VerbCIWS.TryFindCEShootLineFromTo),
                new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(ShootLine).MakeByRefType(), typeof(Vector3).MakeByRefType() }),
                prefix: new HarmonyMethod(patch, nameof(Patches.Patch_VerbCIWS_Targeting.Prefix_TryFindCEShootLineFromTo)));
            harmony.Patch(AccessTools.DeclaredMethod(verb, nameof(VerbCIWS.TryFindNewTarget)),
                prefix: new HarmonyMethod(patch, nameof(Patches.Patch_VerbCIWS_Targeting.Prefix_TryFindNewTarget)));
            return 2;
        }

        var genericTargets = new HashSet<Type>
        {
            typeof(VerbCIWS<ProjectileCE>),
            typeof(VerbCIWS<Skyfaller>)
        };

        foreach (Type subclass in GenTypes.AllSubclassesNonAbstract(typeof(VerbCIWS)))
        {
            for (Type cur = subclass; cur != null && cur != typeof(VerbCIWS); cur = cur.BaseType)
            {
                if (cur.IsGenericType && cur.GetGenericTypeDefinition() == typeof(VerbCIWS<>))
                {
                    genericTargets.Add(cur);
                    break;
                }
            }
        }

        MethodInfo genericShootLinePrefix = AccessTools.Method(typeof(Patches.Patch_VerbCIWS_Targeting), nameof(Patches.Patch_VerbCIWS_Targeting.Prefix_TryFindCEShootLineFromTo));
        MethodInfo genericFindTargetPrefix = AccessTools.Method(typeof(Patches.Patch_VerbCIWS_Targeting), nameof(Patches.Patch_VerbCIWS_Targeting.Prefix_TryFindNewTarget));
        int count = 0;

        foreach (Type closedVerbType in genericTargets)
        {
            Type targetArg = closedVerbType.GetGenericArguments()[0];

            var tryFindShootLine = AccessTools.DeclaredMethod(
                closedVerbType,
                nameof(VerbCIWS.TryFindCEShootLineFromTo),
                new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(ShootLine).MakeByRefType(), typeof(Vector3).MakeByRefType() });
            if (tryFindShootLine != null && genericShootLinePrefix != null)
            {
                harmony.Patch(tryFindShootLine, prefix: new HarmonyMethod(genericShootLinePrefix.MakeGenericMethod(targetArg)));
                count++;
            }

            var tryFindNewTarget = AccessTools.DeclaredMethod(
                closedVerbType,
                nameof(VerbCIWS.TryFindNewTarget),
                new[] { typeof(LocalTargetInfo).MakeByRefType() });
            if (tryFindNewTarget != null && genericFindTargetPrefix != null)
            {
                harmony.Patch(tryFindNewTarget, prefix: new HarmonyMethod(genericFindTargetPrefix.MakeGenericMethod(targetArg)));
                count++;
            }
        }

        return count;
    }
}
