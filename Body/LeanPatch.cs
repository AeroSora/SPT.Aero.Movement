using EFT;
using HarmonyLib;

namespace Aero.Movement.Body
{
    /// <summary>
    /// Lean angle: player lean is the tilt input (clamped ±5 = full lean animation blend), NOT
    /// EFTHardSettings.MaxTiltAngle (bot/prone math; writing it has no effect on the player).
    /// Scaling the SetTilt input scales the blend and therefore the visual angle. The animation
    /// caps at vanilla's 30°, so the slider can only reduce; beyond-vanilla lean would need
    /// transform-level rotation (separate feature).
    /// </summary>
    internal static class LeanPatch
    {
        [HarmonyPatch(typeof(MovementContext), nameof(MovementContext.SetTilt))]
        [HarmonyPrefix]
        private static void ScaleTilt(MovementContext __instance, ref float tilt)
        {
            if (!ReferenceEquals(__instance, Plugin.LocalMovementContext)) return;
            tilt *= Settings.MaxLeanAngle.Value / 30f;
        }
    }
}
