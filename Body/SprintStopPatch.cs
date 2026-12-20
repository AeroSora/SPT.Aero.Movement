using EFT;
using HarmonyLib;

namespace Aero.Movement.Body
{
    /// <summary>
    /// Smooth W-release sprint stop. Vanilla SprintPlayerState.ManualAnimatorMoveUpdate disables
    /// the inertia animation (PlayerAnimatorEnableInert(false)) only when BOTH input axes hit
    /// zero — the reason a pure-forward sprint release halts hard while a diagonal one glides.
    /// This prefix swallows the disable while sprinting, so every release glides like the
    /// diagonal case. Local player only; all other callers (jump, idle...) pass through.
    /// </summary>
    internal static class SprintStopPatch
    {
        [HarmonyPatch(typeof(MovementContext), nameof(MovementContext.PlayerAnimatorEnableInert))]
        [HarmonyPrefix]
        private static bool SmoothSprintStop(MovementContext __instance, bool enabled)
        {
            if (enabled || !Settings.SmoothSprintStop.Value) return true;
            if (!ReferenceEquals(__instance, Plugin.LocalMovementContext)) return true;
            if (!(__instance.CurrentState is SprintPlayerState)) return true;
            return false;
        }
    }
}
