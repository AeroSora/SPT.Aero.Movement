using EFT;
using HarmonyLib;
using UnityEngine;

namespace Aero.Movement.Jump
{
    /// <summary>
    /// Replaces the vanilla jump vertical-velocity profile (single closed-form lift + gravity)
    /// with a piecewise curve: gravity * AscentMultiplier while rising, gravity *
    /// DescentMultiplier while falling. The initial lift speed is scaled by sqrt(ascent) so the
    /// apex height stays EXACTLY vanilla for any multiplier (h = v0^2 / 2g*a is invariant when
    /// v0 *= sqrt(a)). Everything else in JumpPlayerState.ProcessJumpMovement (air control, head-bump snap,
    /// motion limiting) is replicated verbatim from the decompile.
    /// </summary>
    internal static class JumpCurvePatch
    {
        // Consistent moving jump. There is no hard speed GATE on jumping (CanJump only
        // checks meds/healing/JumpDisabled), but lift height AND travel both scale off _initialMagnitude
        // (horizontal speed at takeoff via LIFT_VELOCITY_BY_SPEED). In tight spaces you can't
        // build speed → tiny _initialMagnitude → a low, short jump that won't clear anything. When a movement key is held (_initialMagnitude > 0.1) but below the floor, raise
        // _initialMagnitude / _currentMagnitude / lift / delay to the floor so every movement-jump is a full one,
        // speed-independent. Pure standing jumps (_initialMagnitude ~ 0) stay 100% vanilla (hands-off).
        [HarmonyPatch(typeof(JumpPlayerState), nameof(JumpPlayerState.Enter))]
        [HarmonyPostfix]
        private static void ConsistentMovingJump(JumpPlayerState __instance)
        {
            if (!Settings.SnappierJump.Value || !Settings.JumpFixes.Value) return;
            // Local player only — bots share JumpPlayerState instances.
            if (!ReferenceEquals(__instance.MovementContext, Plugin.LocalMovementContext)) return;
            float floor = Tuning.MovingJumpFloorSpeed;
            float old = __instance._initialMagnitude;
            if (old <= 0.1f || old >= floor) return; // standing jump, or already fast enough

            AnimationCurve liftCurve = EFTHardSettings.Instance.LIFT_VELOCITY_BY_SPEED;
            float oldEval = Mathf.Max(0.01f, liftCurve.Evaluate(old));
            float newEval = liftCurve.Evaluate(floor);

            __instance._initialMagnitude = floor;
            __instance._currentMagnitude = floor;
            Vector3 lift = __instance._liftForce;
            lift.y *= newEval / oldEval; // raise lift to floor-speed, preserving baked leg-damage factor
            __instance._liftForce = lift;
            __instance._liftDelay = EFTHardSettings.Instance.JUMP_DELAY_BY_SPEED.Evaluate(floor); // moving-jump squat timing

            Diag.Log(DiagChannel.Jump, $"[JumpDiag] CONSISTENT moving-jump floor: speed {old:F2}->{floor:F2}, lift {oldEval:F2}->{newEval:F2}");
        }

        [HarmonyPatch(typeof(JumpPlayerState), nameof(JumpPlayerState.ProcessJumpMovement))]
        [HarmonyPrefix]
        private static bool CurvedJumpVelocity(JumpPlayerState __instance, float deltaTime)
        {
            if (!Settings.SnappierJump.Value)
                return true;
            // Local player only — bot jumps keep pure vanilla physics.
            if (!ReferenceEquals(__instance.MovementContext, Plugin.LocalMovementContext))
                return true;
            // Air Strafing moves the player in the air itself; a second ApplyMotion here would double the motion.
            if (AirStrafingCompat.OwnsAirStep)
                return true;
            // Jump-in-place is left as in the game — only moving jumps are
            // altered; standing jumps (input speed ~0) run pure vanilla everything.
            if (__instance._initialMagnitude <= 0.5f)
                return true;

            var mc = __instance.MovementContext;
            float num = __instance._stateTime - __instance._liftDelay;

            if (__instance._stateTime < __instance._liftDelay)
            {
                __instance._currentLiftforce = Vector3.zero;
            }
            else
            {
                float g = -Physics.gravity.y;
                float asc = Tuning.AscentGravity;
                float desc = Tuning.DescentGravity;
                float v0 = __instance._liftForce.y * __instance._skilledBoost * Mathf.Sqrt(asc);
                float tApex = v0 / (g * asc);
                float vy = (num < tApex)
                    ? v0 - g * asc * num
                    : -g * desc * (num - tApex);
                __instance._currentLiftforce = new Vector3(0f, vy, 0f);
            }

            // From here on: verbatim vanilla ProcessJumpMovement
            Vector3 rhs = (Utils.IsZero(__instance._moveDirection)
                ? Vector3.zero
                : mc.TransformVector(new Vector3(__instance._moveDirection.x, 0f, __instance._moveDirection.y).normalized));
            float num2 = Vector3.Dot(__instance._initialNormalizedDirection, rhs);
            if (mc.TransformPosition.y < __instance._potentialH)
            {
                __instance._currentLiftforce.y += (__instance._potentialH - mc.TransformPosition.y) / deltaTime * 0.9f;
            }
            float b = ((num2 < -0.966f)
                ? (__instance._initialMagnitude * EFTHardSettings.Instance.AIR_CONTROL_BACK_DIR)
                : ((!(num2 > 0.966f))
                    ? (__instance._initialMagnitude * EFTHardSettings.Instance.AIR_CONTROL_NONE_OR_ORT_DIR)
                    : Mathf.Max(EFTHardSettings.Instance.AIR_MIN_SPEED, __instance._initialMagnitude * EFTHardSettings.Instance.AIR_CONTROL_SAME_DIR)));
            if (__instance._jumpState == JumpPlayerState.EJumpState.Jump)
            {
                __instance._currentMagnitude = Mathf.Lerp(__instance._currentMagnitude, b, deltaTime * EFTHardSettings.Instance.AIR_LERP);
            }
            Vector3 motion = (__instance._initialNormalizedDirection * __instance._currentMagnitude + __instance._currentLiftforce) * deltaTime;
            if (__instance._jumpState == JumpPlayerState.EJumpState.Bumbped)
            {
                motion.y = Mathf.Min(motion.y, 0f);
            }
            float y = mc.TransformPosition.y;
            __instance._potentialH = mc.TransformPosition.y + __instance._currentLiftforce.y * deltaTime;
            __instance.LimitMotion(ref motion, deltaTime);
            mc.ApplyMotion(motion, deltaTime);
            if (mc.TransformPosition.y - y < 0.001f || __instance._currentLiftforce.y < 0f)
            {
                __instance._timeDescending += deltaTime;
            }
            return false;
        }
    }
}
