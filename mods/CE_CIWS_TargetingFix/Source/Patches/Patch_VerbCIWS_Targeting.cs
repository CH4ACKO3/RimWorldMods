using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace CE_CIWS_TargetingFix.Patches;

internal static class VerbCIWSCommonAccess
{
    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, Vector3> LastExactPos =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, Vector3>("lastExactPos");

    internal static readonly AccessTools.FieldRef<VerbCIWS, bool> DebugFlag =
        AccessTools.FieldRefAccess<VerbCIWS, bool>("debug");

    internal static readonly Func<Verb_LaunchProjectileCE, float> GetShotSpeed =
        AccessTools.MethodDelegate<Func<Verb_LaunchProjectileCE, float>>(
            AccessTools.PropertyGetter(typeof(Verb_LaunchProjectileCE), "ShotSpeed"));

    internal static readonly Func<VerbCIWS, BaseTrajectoryWorker> GetTrajectoryWorker =
        AccessTools.MethodDelegate<Func<VerbCIWS, BaseTrajectoryWorker>>(
            AccessTools.PropertyGetter(typeof(VerbCIWS), "TrajectoryWorker"));
}

internal static class VerbCIWSAccess<T> where T : Thing
{
    internal static readonly Func<VerbCIWS<T>, T, int, IEnumerable<Vector3>> PredictPositions =
        AccessTools.MethodDelegate<Func<VerbCIWS<T>, T, int, IEnumerable<Vector3>>>(
            AccessTools.DeclaredMethod(typeof(VerbCIWS<T>), "PredictPositions", new[] { typeof(T), typeof(int) }),
            virtualCall: true);

    internal static readonly Func<VerbCIWS<T>, T, bool> IsFriendlyTo =
        AccessTools.MethodDelegate<Func<VerbCIWS<T>, T, bool>>(
            AccessTools.DeclaredMethod(typeof(VerbCIWS<T>), "IsFriendlyTo", new[] { typeof(T) }),
            virtualCall: true);
}

/// <summary>
/// Fixes CIWS intercept prediction, burst-continuation stale aiming, target lockout, and null-launcher NREs.
/// </summary>
internal static class Patch_VerbCIWS_Targeting
{
    public static bool Prefix_TryFindCEShootLineFromTo<T>(
        VerbCIWS<T> __instance,
        IntVec3 root,
        LocalTargetInfo targetInfo,
        ref ShootLine resultingLine,
        ref Vector3 targetPos,
        ref bool __result) where T : Thing
    {
        if (!CIWSFixMod.Settings.FixInterceptSolver)
        {
            return true;
        }

        Vector3 cachedPos = VerbCIWSCommonAccess.LastExactPos(__instance);
        targetPos = !cachedPos.Equals(Vector3.negativeInfinity) ? cachedPos : default;

        if (targetInfo.Thing is not T target || __instance.Caster == null || __instance.Shooter == null)
        {
            resultingLine = default;
            __result = false;
            return false;
        }

        ProjectilePropertiesCE pProps = __instance.projectilePropsCE;
        VerbProperties_CIWS props = __instance.Props;
        if (pProps == null || props == null)
        {
            resultingLine = default;
            __result = false;
            return false;
        }

        BaseTrajectoryWorker tworker = VerbCIWSCommonAccess.GetTrajectoryWorker(__instance);
        float maxDistSqr = props.range * props.range;
        Vector3 originV3 = __instance.Caster.TrueCenter();

        if (tworker.GuidedProjectile)
        {
            if ((originV3 - target.DrawPos).MagnitudeHorizontalSquared() > maxDistSqr)
            {
                resultingLine = default;
                __result = false;
                return false;
            }

            float y = VerbCIWSAccess<T>.PredictPositions(__instance, target, 1).FirstOrDefault().y;
            targetPos = target.DrawPos;
            resultingLine = new ShootLine(__instance.Shooter.Position, new IntVec3((int)targetPos.x, (int)y, (int)targetPos.z));
            __result = true;
            return false;
        }

        int ticksToSkip = ((__instance.Caster as Building_TurretGunCE)?.CurrentTarget.IsValid ?? __instance.CurrentTarget.IsValid)
            ? __instance.BurstWarmupTicksLeft
            : __instance.VerbPropsCE.warmupTime.SecondsToTicks();

        var projectile = target as ProjectileCE;
        bool startsNextTick = projectile?.TrajectoryWorker is BallisticsTrajectoryWorker;
        if (pProps.isInstant)
        {
            Vector3 to = startsNextTick && ticksToSkip == 0
                ? projectile.ExactPosition
                : VerbCIWSAccess<T>.PredictPositions(__instance, target, ticksToSkip + 1)
                    .Skip(startsNextTick ? ticksToSkip - 1 : ticksToSkip)
                    .FirstOrFallback(Vector3.negativeInfinity);
            if (to.Equals(Vector3.negativeInfinity))
            {
                resultingLine = default;
                targetPos = default;
                __result = false;
                return false;
            }

            targetPos = to;
            resultingLine = new ShootLine(originV3.ToIntVec3(), to.ToIntVec3());
            __result = true;
            return false;
        }

        float speed = VerbCIWSCommonAccess.GetShotSpeed(__instance);
        int maxTicks = Mathf.Clamp(
            Mathf.Max(
                GenTicks.TicksPerRealSecond,
                Mathf.CeilToInt((props.range / Mathf.Max(speed, 10f)) * GenTicks.TicksPerRealSecond) + 15),
            GenTicks.TicksPerRealSecond,
            180);

        Vector3 source = new Vector3(originV3.x, __instance.ShotHeight, originV3.z);

        // BallisticsTrajectoryWorker.PredictPositions yields (t + 1) first, while Skyfaller_Utility and
        // LerpedTrajectoryWorker yield (t + 0) first. Match i to the predictor's actual time origin.
        int i = startsNextTick ? 1 : 0;

        bool hasPrev = false;
        Vector3 prevPos = default;
        int prevI = 0;
        float prevExcess = 0f;
        bool debug = VerbCIWSCommonAccess.DebugFlag(__instance);
        bool usesAnalyticFlightTime =
            tworker.GetType() == typeof(LerpedTrajectoryWorker) ||
            tworker.GetType() == typeof(BaseTrajectoryWorker);

        foreach (Vector3 pos in VerbCIWSAccess<T>.PredictPositions(__instance, target, ticksToSkip + maxTicks).Skip(ticksToSkip))
        {
            if ((pos - originV3).MagnitudeHorizontalSquared() > maxDistSqr)
            {
                hasPrev = false;
                i++;
                continue;
            }

            if (!tworker.CanReachPos(pProps, speed, source, pos, out int ticksToIntercept))
            {
                hasPrev = false;
                i++;
                continue;
            }

            float flightTicks;
            if (usesAnalyticFlightTime)
            {
                float angle = tworker.ShotAngle(pProps, source, pos, speed);
                float horizSpeed = speed * Mathf.Cos(angle);
                float horizDist = (pos - source).MagnitudeHorizontal();
                flightTicks = horizSpeed > 0.001f ? (horizDist / horizSpeed) * GenTicks.TicksPerRealSecond : ticksToIntercept;
            }
            else
            {
                flightTicks = ticksToIntercept + 0.5f;
            }

            if (flightTicks > i)
            {
                if (debug)
                {
                    Log.Message($"[CIWSFix] Can hit {pos} in {flightTicks:F2} ticks, target arrives in {i}, advancing");
                }
                prevPos = pos;
                prevI = i;
                prevExcess = flightTicks - i;
                hasPrev = true;
                i++;
                continue;
            }

            if (hasPrev && prevI == i - 1 && prevExcess > 0f)
            {
                float denom = prevExcess + (i - flightTicks);
                float alpha = denom > 1e-5f ? Mathf.Clamp01(prevExcess / denom) : 1f;
                Vector3 interceptPos = Vector3.Lerp(prevPos, pos, alpha);

                if (debug)
                {
                    Log.Message($"[CIWSFix] Interpolated intercept at {interceptPos} (alpha={alpha:F2}, tick={prevI + alpha:F2})");
                }

                resultingLine = new ShootLine(__instance.Shooter.Position, interceptPos.ToIntVec3());
                targetPos = interceptPos;
                __result = true;
                return false;
            }

            if (i == 0 || Mathf.Abs(i - flightTicks) <= 0.5f)
            {
                if (debug)
                {
                    Log.Message($"[CIWSFix] Direct intercept at {pos} (flight={flightTicks:F2}, i={i})");
                }

                resultingLine = new ShootLine(__instance.Shooter.Position, pos.ToIntVec3());
                targetPos = pos;
                __result = true;
                return false;
            }

            if (debug)
            {
                Log.Message($"[CIWSFix] Bullet faster than target at entry ({flightTicks:F2} < {i}), holding fire");
            }
            break;
        }

        resultingLine = default;
        __result = false;
        return false;
    }

    public static bool Prefix_KeepBurstOnNoShootLine(
        VerbCIWS __instance,
        bool suppressing,
        ref ShootLine shootLine,
        ref bool __result)
    {
        if (!CIWSFixMod.Settings.FixInterceptSolver)
        {
            return true;
        }

        shootLine = default;
        __result = false;
        return false;
    }

    public static bool Prefix_TryFindNewTarget<T>(
        VerbCIWS<T> __instance,
        ref LocalTargetInfo target,
        ref bool __result) where T : Thing
    {
        if (!CIWSFixMod.Settings.FixTargetLockout)
        {
            return true;
        }

        target = LocalTargetInfo.Invalid;
        __result = false;
        var turret = __instance.Turret;
        if (turret == null || __instance.Props == null || !CanOperate(turret, __instance))
            return false;

        var tracker = turret.Map.GetComponent<TurretTracker>();
        var current = turret.currentTargetInt.Thing as T;
        if (current != null && __instance.Targets.Contains(current) && CanSelect(__instance, current, tracker))
        {
            target = current;
            __result = true;
            return false;
        }

        foreach (T candidate in __instance.Targets)
        {
            if (candidate == current || !CanSelect(__instance, candidate, tracker))
                continue;

            target = candidate;
            __result = true;
            break;
        }
        return false;
    }

    private static readonly AccessTools.FieldRef<Building_TurretGunCE, bool> HoldFire =
        AccessTools.FieldRefAccess<Building_TurretGunCE, bool>("holdFire");

    private static readonly Func<Building_Turret, bool> IsStunned =
        AccessTools.MethodDelegate<Func<Building_Turret, bool>>(AccessTools.PropertyGetter(typeof(Building_Turret), "IsStunned"));

    private static bool CanOperate(Building_CIWS_CE turret, VerbCIWS verb) =>
        turret.Spawned && verb.Active && !IsStunned(turret) && !HoldFire(turret) &&
        !turret.isReloading && (turret.CompAmmo?.CanBeFiredNow ?? true) &&
        (turret.MannableComp?.MannedNow ?? true);

    private static bool CanIntercept(VerbCIWS verb, Thing candidate)
    {
        var turret = verb.Turret;
        var props = verb.Props;
        if (props == null || !props.Interceptable(candidate.def) || props.ignored.Contains(candidate.def) ||
            turret.IgnoredDefsSettings.Contains(candidate.def) || !(turret.CompFireArc?.WithinFireArc(candidate) ?? true) ||
            !verb.TryFindCEShootLineFromTo(turret.Position, candidate, out _, out Vector3 pos))
            return false;

        float min = props.EffectiveMinRange(candidate, turret);
        float distance = (pos - turret.TrueCenter()).MagnitudeHorizontalSquared();
        return distance > min * min && distance < props.range * props.range;
    }

    private static bool CanSelect<T>(VerbCIWS<T> verb, T candidate, TurretTracker tracker) where T : Thing
    {
        if (candidate == null || !candidate.Spawned || candidate.Map != verb.Caster.Map ||
            !verb.Props.Interceptable(candidate.def) || VerbCIWSAccess<T>.IsFriendlyTo(verb, candidate))
            return false;

        // CE keeps currentTargetInt through burst cooldown. A round in flight owns no lock.
        Building_CIWS_CE stale = null;
        if (tracker != null)
        {
            foreach (var other in tracker.CIWS)
            {
                if (other == null || other == verb.Turret || other.currentTargetInt.Thing != candidate ||
                    !other.Spawned || other.AttackVerb is not VerbCIWS owner)
                    continue;
                if (CanOperate(other, owner) && CanIntercept(owner, candidate))
                    return false;
                stale = other;
            }
        }
        if (!CanIntercept(verb, candidate))
            return false;

        stale?.ResetCurrentTarget();
        return true;
    }

    public static bool Prefix_IsFriendlyTo_NullGuard(
        VerbCIWSProjectile __instance,
        ProjectileCE thing,
        ref bool __result)
    {
        if (!CIWSFixMod.Settings.FixTargetLockout)
        {
            return true;
        }

        if (thing == null)
        {
            __result = true;
            return false;
        }

        if (thing.launcher != null)
        {
            return true;
        }

        // After mid-flight reload, destroyed launchers deserialize as null. Treat shells aimed at
        // hostiles as friendly and keep all other unattributed overhead shells interceptable.
        __result = thing.intendedTarget.HasThing &&
                   __instance.Caster != null &&
                   thing.intendedTarget.Thing.HostileTo(__instance.Caster);
        return false;
    }
}
