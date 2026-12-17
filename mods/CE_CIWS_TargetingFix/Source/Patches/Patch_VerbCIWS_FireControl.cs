using System;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace CE_CIWS_TargetingFix.Patches;

internal static class VerbLaunchFireControlAccess
{
    internal delegate float ShotAngleDelegate(Verb_LaunchProjectileCE instance, Vector3 source, Vector3 targetPos);
    internal delegate float ShotRotationDelegate(Verb_LaunchProjectileCE instance, Vector3 source, Vector3 targetPos);
    internal delegate Vector2 IncrementBarrelDelegate(Verb_LaunchProjectileCE instance);

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, Vector2> SourceLoc =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, Vector2>("sourceLoc");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, Vector2> NewTargetLoc =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, Vector2>("newTargetLoc");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, float> RotationDegrees =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, float>("rotationDegrees");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, float> AngleRadians =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, float>("angleRadians");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, float> LastShotAngle =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, float>("lastShotAngle");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, float> LastShotRotation =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, float>("lastShotRotation");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, float> ShotRotationField =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, float>("shotRotation");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, float> ShotAngleField =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, float>("shotAngle");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, float> DistanceField =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, float>("distance");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, int> NumShotsFired =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, int>("numShotsFired");

    internal static readonly AccessTools.FieldRef<Verb_LaunchProjectileCE, float> LastRecoilDeg =
        AccessTools.FieldRefAccess<Verb_LaunchProjectileCE, float>("lastRecoilDeg");

    internal static readonly Func<Verb_LaunchProjectileCE, bool> GetLockRotationAndAngle =
        AccessTools.MethodDelegate<Func<Verb_LaunchProjectileCE, bool>>(
            AccessTools.PropertyGetter(typeof(Verb_LaunchProjectileCE), "LockRotationAndAngle"),
            virtualCall: true);

    internal static readonly ShotAngleDelegate CallShotAngle =
        AccessTools.MethodDelegate<ShotAngleDelegate>(
            AccessTools.DeclaredMethod(typeof(Verb_LaunchProjectileCE), "ShotAngle", new[] { typeof(Vector3), typeof(Vector3) }),
            virtualCall: true);

    internal static readonly ShotRotationDelegate CallShotRotation =
        AccessTools.MethodDelegate<ShotRotationDelegate>(
            AccessTools.DeclaredMethod(typeof(Verb_LaunchProjectileCE), "ShotRotation", new[] { typeof(Vector3), typeof(Vector3) }),
            virtualCall: true);

    internal static readonly IncrementBarrelDelegate CallIncrementBarrelCount =
        AccessTools.MethodDelegate<IncrementBarrelDelegate>(
            AccessTools.DeclaredMethod(typeof(Verb_LaunchProjectileCE), "IncrementBarrelCount", Type.EmptyTypes));
}

/// <summary>
/// Replaces infantry ground dispersion on CIWS verbs with stabilized radar fire-control aiming.
/// </summary>
internal static class Patch_VerbCIWS_FireControl
{
    private const float MaxStabilizedHorizRecoilDeg = 0.35f;
    private const float MaxStabilizedVertRecoilDeg = 0.50f;

    public static bool Prefix_ShiftTarget(
        Verb_LaunchProjectileCE __instance,
        ShiftVecReport report,
        Vector3 v,
        out float targetHeight,
        bool calculateMechanicalOnly,
        bool isInstant)
    {
        if (__instance is not VerbCIWS || !CIWSFixMod.Settings.FixFireControlDispersion)
        {
            targetHeight = 0f;
            return true;
        }

        targetHeight = 0f;

        Vector3 casterCenter = __instance.caster.TrueCenter();
        ref Vector2 sourceLoc = ref VerbLaunchFireControlAccess.SourceLoc(__instance);
        ref Vector2 newTargetLoc = ref VerbLaunchFireControlAccess.NewTargetLoc(__instance);
        ref float rotationDegrees = ref VerbLaunchFireControlAccess.RotationDegrees(__instance);
        ref float angleRadians = ref VerbLaunchFireControlAccess.AngleRadians(__instance);
        ref float lastShotAngle = ref VerbLaunchFireControlAccess.LastShotAngle(__instance);
        ref float lastShotRotation = ref VerbLaunchFireControlAccess.LastShotRotation(__instance);

        bool lockRotAndAngle = VerbLaunchFireControlAccess.GetLockRotationAndAngle(__instance);

        if (!calculateMechanicalOnly)
        {
            sourceLoc.Set(casterCenter.x, casterCenter.z);
            newTargetLoc.Set(v.x, v.z);

            rotationDegrees = 0f;
            angleRadians = 0f;

            __instance.GetSwayVec(ref rotationDegrees, ref angleRadians);
            ApplyScaledCIWSRecoil(__instance, ref rotationDegrees, ref angleRadians);

            targetHeight = __instance.GetTargetHeight(report.target, report.cover, report.roofed, v);
            report.targetHeight = targetHeight;

            if (!lockRotAndAngle)
            {
                Vector3 source3D = new Vector3(casterCenter.x, __instance.ShotHeight, casterCenter.z);
                Vector3 target3D = new Vector3(newTargetLoc.x, targetHeight, newTargetLoc.y);
                lastShotAngle = VerbLaunchFireControlAccess.CallShotAngle(__instance, source3D, target3D);
            }

            angleRadians += lastShotAngle;
        }

        ProjectilePropertiesCE pProps = __instance.projectilePropsCE;
        Vector2 spreadVec = (pProps != null && pProps.isInstant && pProps.damageFalloff)
            ? Vector2.zero
            : report.GetRandSpreadVec();

        if (!lockRotAndAngle)
        {
            Vector3 targetForRot = new Vector3(newTargetLoc.x, targetHeight, newTargetLoc.y);
            lastShotRotation = VerbLaunchFireControlAccess.CallShotRotation(__instance, casterCenter, targetForRot);
        }

        ref float shotRotation = ref VerbLaunchFireControlAccess.ShotRotationField(__instance);
        shotRotation = (lastShotRotation + rotationDegrees + spreadVec.x) % 360f;
        VerbLaunchFireControlAccess.ShotAngleField(__instance) = angleRadians + spreadVec.y * Mathf.Deg2Rad;
        VerbLaunchFireControlAccess.DistanceField(__instance) = (newTargetLoc - sourceLoc).magnitude;
        sourceLoc += VerbLaunchFireControlAccess.CallIncrementBarrelCount(__instance);

        return false;
    }

    private static void ApplyScaledCIWSRecoil(
        Verb_LaunchProjectileCE verb,
        ref float rotationDegrees,
        ref float angleRadians)
    {
        float recoilScale = CIWSFixMod.Settings.RecoilScale;
        int shotsFired = VerbLaunchFireControlAccess.NumShotsFired(verb);
        if (recoilScale <= 0f || shotsFired <= 0)
        {
            return;
        }

        float recoil = verb.RecoilAmount;
        if (recoil <= 0f)
        {
            return;
        }

        float maxX = recoil * 0.5f;
        float maxY = recoil;
        float minY = -recoil / 3f;
        float accBase = Mathf.Max(0.1f, 5f - verb.ShootingAccuracy);

        float recoilMag = Mathf.Pow(accBase, Mathf.Min(10, shotsFired) / 6.25f) * recoilScale;
        float nextRecoilMag = Mathf.Pow(accBase, Mathf.Min(10, shotsFired + 1) / 6.25f) * recoilScale;

        float horizKick = Mathf.Clamp(recoilMag * Rand.Range(-maxX, maxX), -MaxStabilizedHorizRecoilDeg, MaxStabilizedHorizRecoilDeg);
        float trd = Rand.Range(minY, maxY);
        float vertDeg = Mathf.Clamp(recoilMag * trd, -MaxStabilizedVertRecoilDeg, MaxStabilizedVertRecoilDeg);

        rotationDegrees += horizKick;
        angleRadians += vertDeg * Mathf.Deg2Rad;
        VerbLaunchFireControlAccess.LastRecoilDeg(verb) += Mathf.Clamp(nextRecoilMag * trd, -MaxStabilizedVertRecoilDeg, MaxStabilizedVertRecoilDeg);
    }
}
