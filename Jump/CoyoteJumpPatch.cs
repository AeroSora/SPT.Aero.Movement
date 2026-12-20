using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Aero.Movement.Jump
{
    /// <summary>
    /// Coyote time: at a platform edge, IsGrounded flickers false for a few frames, and both
    /// IdlePlayerState.Jump and MovePlayerState.Jump silently swallow the press (they ChangePose
    /// instead of jumping). If the press arrives within the coyote window of last ground
    /// contact (and we're not falling fast), jump anyway. Both state classes carry their own
    /// identical Jump override, so both are patched; SprintPlayerState inherits Run's.
    /// Double-jump safe: once airborne via a jump, the state is JumpPlayerState, whose Jump()
    /// is a no-op — these patches are never reached mid-jump.
    /// </summary>
    internal static class CoyoteJumpPatch
    {
        [HarmonyPatch(typeof(IdlePlayerState), nameof(IdlePlayerState.Jump))]
        [HarmonyPrefix]
        private static bool CoyoteIdle(IdlePlayerState __instance) => Coyote(__instance.MovementContext);

        [HarmonyPatch(typeof(MovePlayerState), nameof(MovePlayerState.Jump))]
        [HarmonyPrefix]
        private static bool CoyoteRun(MovePlayerState __instance) => Coyote(__instance.MovementContext);

        /// <returns>true = run vanilla Jump; false = we already jumped (skip vanilla).</returns>
        private static bool Coyote(MovementContext mc)
        {
            if (!Settings.JumpFixes.Value) return true;
            if (!ReferenceEquals(mc, Plugin.LocalMovementContext)) return true;
            if (mc.IsGrounded) return true;                       // vanilla handles it
            if (mc.PoseLevel <= 0.6f) return true;                // vanilla would stand up — keep
            if (Time.time - Plugin.LastGroundedAt > Tuning.CoyoteTime) return true;

            Player player = Singleton<GameWorld>.Instance?.MainPlayer;
            if (player == null || player.Velocity.y < -3f) return true; // already truly falling

            Diag.Log(DiagChannel.Jump, $"[JumpPress] coyote jump: airborne {Time.time - Plugin.LastGroundedAt:F2}s, vy={player.Velocity.y:F2}");
            mc.TryJump(); // its own stamina/condition gates + contextual-kick patch still apply
            return false;
        }
    }
}
