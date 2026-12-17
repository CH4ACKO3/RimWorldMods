using CombatExtended;
using RimWorld;
using UnityEngine;
using Verse;

namespace CE_CIWS_TargetingFix;

/// <summary>
/// Continuous 3D segment geometry and intercept closure helpers for CIWS projectiles.
/// </summary>
internal static class MathUtil
{
    private const float Eps = 1e-6f;

    /// <summary>
    /// Computes squared minimum 3D distance between segments [p1, q1] and [p2, q2],
    /// returning normalized parameters s and t in [0, 1] along each segment.
    /// Based on Ericson, Real-Time Collision Detection (Section 5.1.9).
    /// </summary>
    public static float ClosestPointsBetweenSegments(
        Vector3 p1,
        Vector3 q1,
        Vector3 p2,
        Vector3 q2,
        out float s,
        out float t)
    {
        Vector3 d1 = q1 - p1;
        Vector3 d2 = q2 - p2;
        Vector3 r = p1 - p2;
        float a = Vector3.Dot(d1, d1);
        float e = Vector3.Dot(d2, d2);
        float f = Vector3.Dot(d2, r);

        if (a <= Eps && e <= Eps)
        {
            s = 0f;
            t = 0f;
            return (p1 - p2).sqrMagnitude;
        }

        if (a <= Eps)
        {
            s = 0f;
            t = Mathf.Clamp01(f / e);
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= Eps)
            {
                t = 0f;
                s = Mathf.Clamp01(-c / a);
            }
            else
            {
                float b = Vector3.Dot(d1, d2);
                float denom = a * e - b * b;

                s = denom > Eps ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                t = (b * s + f) / e;

                if (t < 0f)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = Mathf.Clamp01((b - c) / a);
                }
            }
        }

        Vector3 c1 = p1 + d1 * s;
        Vector3 c2 = p2 + d2 * t;
        return (c1 - c2).sqrMagnitude;
    }

    /// <summary>
    /// Computes squared distance from a 3D point to segment [a, b], returning normalized s in [0, 1].
    /// </summary>
    public static float SegmentDistanceSqrToPoint(Vector3 a, Vector3 b, Vector3 point, out float s)
    {
        Vector3 ab = b - a;
        float abSqr = Vector3.Dot(ab, ab);
        if (abSqr <= Eps)
        {
            s = 0f;
            return (point - a).sqrMagnitude;
        }

        s = Mathf.Clamp01(Vector3.Dot(point - a, ab) / abSqr);
        Vector3 closest = a + ab * s;
        return (closest - point).sqrMagnitude;
    }

    public static Vector3 GetTargetCurrentPos3D(Thing target) => target switch
    {
        ProjectileCE proj => proj.ExactPosition,
        Skyfaller skyfaller => Skyfaller_Utility.CurrentPosition(skyfaller),
        _ => target.TrueCenter()
    };

    public static Vector3 GetTargetVelocity3D(Thing target) => target switch
    {
        ProjectileCE proj => proj.ExactPosition - proj.LastPos,
        _ => Vector3.zero
    };

    /// <summary>
    /// Returns true while an airborne interceptor round is still approaching its intended target,
    /// false once it has passed the point of closest approach or been destroyed.
    /// </summary>
    public static bool IsProjectileClosingOnTarget(ProjectileCE_CIWS bullet, Thing target)
    {
        if (bullet == null || bullet.Destroyed || !bullet.Spawned || target == null || target.Destroyed)
        {
            return false;
        }

        if (bullet.FlightTicks <= 1)
        {
            return true;
        }

        Vector3 bulletVel = bullet.ExactPosition - bullet.LastPos;
        Vector3 relVel = bulletVel - GetTargetVelocity3D(target);
        Vector3 toTarget = GetTargetCurrentPos3D(target) - bullet.ExactPosition;
        return Vector3.Dot(toTarget, relVel) > 0f;
    }
}
