using CombatExtended;
using RimWorld;
using UnityEngine;
using Verse;

namespace CE_CIWS_TargetingFix.Patches;

/// <summary>
/// Replaces single-tick horizontal DrawPos distance checks on ProjectileCE_CIWS with continuous
/// 3D segment-to-segment closest approach in ExactPosition space.
/// </summary>
internal static class Patch_ProjectileCE_CIWS
{
    public static bool Prefix_CanCollideWith(
        ProjectileCE_CIWS __instance,
        Thing thing,
        ref float dist,
        ref bool __result)
    {
        if (__instance == null || __instance.Destroyed || thing == null || thing.Destroyed)
        {
            dist = 0f;
            __result = false;
            return false;
        }

        if (!CIWSFixMod.Settings.FixProjectileCollision)
        {
            return true;
        }

        if (!Rand.Chance(__instance.ImpactChance))
        {
            dist = 0f;
            __result = false;
            return false;
        }

        bool? compResult = thing.TryGetComp<CompCIWSTarget>()?.CanCollideWith(__instance, out dist);
        if (compResult.HasValue)
        {
            __result = compResult.Value;
            return false;
        }

        Vector3 p0 = __instance.LastPos;
        Vector3 p1 = __instance.ExactPosition;
        float stepLen = (p1 - p0).magnitude;

        if (thing is Skyfaller skyfaller)
        {
            Vector3 targetPos = Skyfaller_Utility.CurrentPosition(skyfaller);
            Bounds bounds = new Bounds(targetPos, Vector3.one);

            if (bounds.Contains(p0))
            {
                dist = 0f;
                __result = true;
                return false;
            }

            if (stepLen > 1e-5f &&
                bounds.IntersectRay(__instance.ShotLine, out float hitDist) &&
                hitDist >= 0f &&
                hitDist <= stepLen)
            {
                dist = hitDist;
                __result = true;
                return false;
            }

            if (bounds.Contains(p1))
            {
                dist = stepLen;
                __result = true;
                return false;
            }

            dist = 0f;
            __result = false;
            return false;
        }

        if (thing is ProjectileCE targetProj)
        {
            float radius = Mathf.Max(__instance.CollideDistance, CIWSFixMod.Settings.MinInterceptRadius);
            float minDistSqr = MathUtil.ClosestPointsBetweenSegments(
                p0,
                p1,
                targetProj.LastPos,
                targetProj.ExactPosition,
                out float s,
                out _);

            if (minDistSqr <= radius * radius)
            {
                dist = s * stepLen;
                __result = true;
                return false;
            }

            dist = 0f;
            __result = false;
            return false;
        }

        float fallbackRadius = __instance.CollideDistance;
        float fallbackDistSqr = MathUtil.SegmentDistanceSqrToPoint(p0, p1, thing.TrueCenter(), out float fallbackS);
        if (fallbackDistSqr <= fallbackRadius * fallbackRadius)
        {
            dist = fallbackS * stepLen;
            __result = true;
            return false;
        }

        dist = 0f;
        __result = false;
        return false;
    }
}
