using EFT;
using HarmonyLib;

namespace Aero.Movement.Body
{
    /// <summary>
    /// Lean speed, for the local player only. Two paths smooth the tilt: MovementContext.InertiaSmoothTilt steps by the
    /// per-character _maxTiltStep (vanilla 25), which is scaled on the local MovementContext; LegacySmoothTilt lerps by
    /// deltaTime * EFTHardSettings.TILT_CHANGING_SPEED, a setting every character shares, so instead of changing it the
    /// local player's deltaTime is scaled in that call. Bots and other players lean at the game's speed. The lean angle
    /// is LeanPatch's input scaling.
    /// </summary>
    internal static class LeanTuning
    {
        private static float _origMaxTiltStep = float.NaN;

        internal static void Apply()
        {
            try
            {
                float multiplier = Settings.LeanSpeed.Value;
                MovementContext mc = Plugin.LocalMovementContext;
                if (mc != null)
                {
                    if (float.IsNaN(_origMaxTiltStep)) _origMaxTiltStep = mc._maxTiltStep;
                    mc._maxTiltStep = _origMaxTiltStep * multiplier;
                    Diag.Log($"[Lean] local player speed x{multiplier:F2} (tiltStep={mc._maxTiltStep:F1}) maxAngle={Settings.MaxLeanAngle.Value:F0}");
                }
            }
            catch { }
        }

        [HarmonyPatch(typeof(MovementContext), nameof(MovementContext.LegacySmoothTilt))]
        [HarmonyPrefix]
        private static void ScaleLocalLegacyTilt(MovementContext __instance, ref float deltaTime)
        {
            if (ReferenceEquals(__instance, Plugin.LocalMovementContext))
                deltaTime *= Settings.LeanSpeed.Value;
        }
    }
}
