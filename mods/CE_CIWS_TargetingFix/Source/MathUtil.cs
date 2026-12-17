using UnityEngine;

namespace CE_CIWS_TargetingFix;

internal static class MathUtil
{
    private const float Eps = 1e-6f;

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
}
