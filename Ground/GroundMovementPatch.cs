using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Aero.Movement.Ground
{
    /// <summary>
    /// Source-engine ground dynamics on EFT's own values. Vanilla MovePlayerState.UpdateMovementDirection
    /// eases the speed vector toward the input with Vector2.SmoothDamp (smooth time scaled by weight
    /// inertia, longer for diagonal and sideways, a separate deceleration factor), zeroes the input for
    /// MoveTimeRange seconds whenever it reverses, and lerps the animator speed by
    /// SuddenChangesSmoothness. Together that reads as sluggish rather than heavy.
    ///
    /// This replacement keeps everything that decides HOW FAST (the wish vector: direction × EFT's
    /// target speed × EFT's pose and crouch factors) and replaces only HOW YOU GET THERE, with Source's
    /// CGameMovement ground step (SDK 2013 gamemovement.cpp):
    ///   Friction:   control = max(speed, stopSpeed) when coasting, speed when driven (deviation from
    ///               Source, see Step); speed -= control × friction × dt (floored at 0)
    ///   Accelerate: addspeed = wishspeed − dot(v, wishdir); v += wishdir × min(accel × wishspeed × dt, addspeed)
    /// With accel above friction the steady speed is exactly the wish speed, so EFT's walk/run speeds
    /// and anything derived from them (jump lift from takeoff magnitude) are unchanged at steady state.
    /// Units are EFT's normalised speed (1 = full speed for the pose), so stopSpeed is a fraction.
    ///
    /// Weight still matters: acceleration and friction are scaled down toward the "heavy" scales as
    /// MovementContext.Inertia (0..1, already weight-curved by InertiaCurvePatch) rises.
    /// Local player only; bots and remote players run vanilla. Toggle off = vanilla, untouched.
    /// </summary>
    internal static class GroundMovementPatch
    {
        // Animator-speed scale EFT settles at (above 1 only where _lowerRange exceeds the wish speed,
        // i.e. crouch); kept through a coast so a crouched stop decelerates at the same scale.
        private static float _floorRatio = 1f;

        [HarmonyPatch(typeof(MovePlayerState), nameof(MovePlayerState.UpdateMovementDirection))]
        [HarmonyPrefix]
        private static bool SourceGroundStep(MovePlayerState __instance, float deltaTime)
        {
            if (!Settings.GroundModel.Value) return true;
            MovementContext mc = __instance.MovementContext;
            if (mc == null || !ReferenceEquals(mc, Plugin.LocalMovementContext) || mc.IsAI) return true;
            // Sprint keeps its own path, including the Run frames while sprint is engaged: with the model
            // in charge of those, the Run→Sprint hand-off came at 0.45 s instead of vanilla's 0.20 s.
            // Stopping out of a sprint still uses the model.
            if (__instance is SprintPlayerState || mc.IsSprintEnabled) return true;

            try
            {
                Step(__instance, mc, deltaTime);
                return false;
            }
            catch (System.Exception ex)
            {
                Diag.Warn("[GroundModel] falling back to vanilla this frame: " + ex.Message);
                return true;
            }
        }

        // Vanilla Enter seeds _speed with (0, 1) after a sprint: a local "forward at full speed" that only
        // its magnitude matters for. The model reads _speed as a world-space velocity, so that seed pushed
        // the player toward world +Z on every sprint exit, sideways or backwards relative to the run
        // (the player sidestepped as if dodging). The hand-off is seeded from
        // the character controller's actual velocity instead, so direction and speed carry over unchanged.
        // Enter also zeroes _speed after a jump or landing, so landing with movement held restarted the
        // model from rest and the animator and body speed collapsed in one frame. Jump and JumpLanding
        // are seeded the same way, only when there is movement input. Jump counts because a sprint jump
        // goes straight to Move without a landing state.
        [HarmonyPatch(typeof(MovePlayerState), nameof(MovePlayerState.Enter))]
        [HarmonyPostfix]
        private static void SeedCarriedVelocity(MovePlayerState __instance)
        {
            if (!Settings.GroundModel.Value || __instance is SprintPlayerState) return;
            MovementContext mc = __instance.MovementContext;
            if (mc == null || !ReferenceEquals(mc, Plugin.LocalMovementContext) || mc.IsAI || mc.IsInPronePose) return;
            if (mc.PreviousState == null) return;
            EPlayerState prev = mc.PreviousState.Name;
            if (prev != EPlayerState.Sprint && prev != EPlayerState.Jump && prev != EPlayerState.JumpLanding) return;
            if (prev != EPlayerState.Sprint && mc.MovementDirection == Vector2.zero) return;
            Vector3 world = mc.Velocity;
            Vector2 flat = new Vector2(world.x, world.z);
            float floor = Mathf.Max(_floorRatio, 1f);
            float c = WalkScale.SpeedForMetresPerSecond(mc.PoseLevel, flat.magnitude, TargetSpeed, 2f * floor);
            Vector2 seeded = Vector2.ClampMagnitude(flat.magnitude > 1e-6f ? flat / flat.magnitude * (c / floor) : Vector2.zero, 2f);
            __instance._speed = seeded;
            __instance._velocity = Vector2.zero;
            Diag.Log(DiagChannel.Ground, $"[GroundModel] {prev} exit: seeded velocity {seeded.x:F2},{seeded.y:F2} ({seeded.magnitude:F2}) from {new Vector2(world.x, world.z).magnitude:F2} m/s");
        }

        private static void Step(MovePlayerState s, MovementContext mc, float dt)
        {
            GlobalConfiguration.InertiaSettings inertia = Singleton<GlobalConfiguration>.Instance.Inertia;

            // Reversal dead-time: vanilla zeroes the input for MoveTimeRange(Inertia) s. Source has none.
            s.moveTime = 0f;

            s.prevDirection = s.Direction.IsZero() ? s.prevDirection : s.Direction;
            s.TransformDirection();
            s._targetSpeed = Mathf.Clamp(mc.ClampedSpeed, 0.01f, 1f);
            float crouch = Mathf.Lerp(1f, inertia.CrouchSpeedAccelerationRange.Evaluate(mc.ClampedSpeed),
                EFTHardSettings.Instance.CrouchAccelerationWeightRange.Evaluate(1f - mc.PoseLevel));
            Vector2 wish = s.Direction.normalized * s._targetSpeed * s._speedAcceleration * crouch;

            // Bookkeeping vanilla keeps for other readers (sprint entry, transitions).
            if (s.FirstZeroDirection) s.TransitionCoef = mc.SmoothedCharacterMovementSpeed;
            else if (s.FirstNonZeroDirection) s.TransitionCoef = s._targetSpeed;
            else if (!s._previousSpeed.Equals(s._targetSpeed))
            {
                s._lowerRange = Mathf.Max(0f, mc.ClampedSpeed - EFTHardSettings.Instance.MovementAccelerationRange.Evaluate(mc.WalkInertia));
                s.TransitionCoef = Mathf.Abs(s._targetSpeed - s._speed.magnitude);
            }
            s._previousSpeed = s._targetSpeed;

            // Source ground step.
            float heaviness = Mathf.Clamp01(mc.Inertia);
            float accel = Settings.Acceleration.Value * Mathf.Lerp(1f, Tuning.HeavyAccelerationScale, heaviness);
            float friction = Settings.StoppingFriction.Value * Mathf.Lerp(1f, Tuning.HeavyFrictionScale, heaviness);
            // Steady speed equals the wish speed only while accel >= friction; the heavy scales can invert
            // that (defaults at inertia 1: accel 6 vs friction 7.2, settling at 83 % of EFT's speed), so
            // the invariant is enforced after weight scaling.
            friction = Mathf.Min(friction, accel);
            Vector2 v = s._speed;

            float wishSpeed = wish.magnitude;
            float speed = v.magnitude;
            if (speed > 0f)
            {
                // The stop-speed floor applies only when coasting with no input. While driven, a floor
                // above the wish speed out-drains acceleration and slow targets (slow-walk slider, deep
                // crouch) would settle far below EFT's speed, frame-rate dependently. Proportional
                // friction while driven keeps the steady state exactly at the wish speed whenever
                // accel >= friction.
                float control = wishSpeed > 0f ? speed : Mathf.Max(speed, Tuning.StopSpeed);
                float newSpeed = Mathf.Max(0f, speed - control * friction * dt);
                v *= newSpeed / speed;
            }

            if (wishSpeed > 0f)
            {
                Vector2 wishDir = wish / wishSpeed;
                float add = wishSpeed - Vector2.Dot(v, wishDir);
                if (add > 0f) v += wishDir * Mathf.Min(accel * wishSpeed * dt, add);
            }
            // EFT's speed floor without its snap. Vanilla snaps the speed to _lowerRange (about 90 % of
            // full speed) on the first frame of movement, which is why a 30 ms tap travels about 32 cm,
            // nearly all of it after release. EFT needs that floor for one thing:
            // in crouch the floor exceeds the crouch-scaled wish speed and vanilla feeds the animator
            // _lowerRange instead of the vector length (dropping it cut crouch 1.47 -> 1.05 m/s). So the
            // velocity itself is never floored and ramps up from zero; the animator speed is scaled by
            // the ratio EFT settles at, which reproduces crouch exactly at steady state.
            if (wishSpeed > 0f) _floorRatio = s._lowerRange > wishSpeed ? s._lowerRange / wishSpeed : 1f;
            float magnitude = v.magnitude * _floorRatio;
            s._speed = v;
            s._velocity = Vector2.zero;
            if (!mc.IsSprintEnabled)
            {
                mc.SmoothedCharacterMovementSpeed = magnitude;
            }

            // The animator's direction follows the velocity, not the keys, when the body is moved by the
            // velocity: mid-reversal the legs keep stepping the old way while the character slows. The
            // input direction is restored by ProcessDirection (InverseTransformDirection) afterwards.
            if (wishSpeed > 0f) _lastWishSpeed = wishSpeed;
            if (!mc.IsInPronePose)
            {
                float reference = Mathf.Max(_lastWishSpeed, 0.01f);
                s.Direction = Vector2.ClampMagnitude(v / reference, 1f);
            }
            _lastVelocity = v;
            _modelFrame = Time.frameCount;

            // Direction blend at its global minimum time instead of the inertia-scaled smooth time.
            s.ProcessDirection(dt, 0f);

            if (s.Direction.IsZero()) s._timeWithoutInput += dt;
            else s._timeWithoutInput = 0f;
            if (s._moveCalled) s._timeWithOutExternalMoveCall = 0f;
            else s._timeWithOutExternalMoveCall += dt;
            s._moveCalled = false;
            if (s._timeWithOutExternalMoveCall > MovePlayerState.MAX_WITHOUT_MOVE_CALL) s.Direction = Vector2.zero;

        }

        // ── Velocity-driven motion ────────────────────────────────────────────────────────────
        // EFT moves the body by the animation's root motion, which follows the keys and lags them, so the
        // model's velocity never reached the screen: a 2-frame tap moved 0.1 cm while held and 15 cm after
        // release, and reversals switched direction at once. Here
        // the body is displaced by the model's world-space velocity instead. Its metres-per-unit scale is
        // calibrated live from the animator's own speed at steady state, per pose, so top speeds stay
        // EFT's; the seeds are the measured 2.83 m/s standing at 0.63 and 1.38 m/s crouched.
        private static Vector2 _lastVelocity;
        private static float _lastWishSpeed = 0.63f;
        private static int _modelFrame = -1;
        private static float _steadyTime;

        // The walk animation's speed is not proportional to the speed value: EFT's slow walk has a floor of about
        // 0.85 m/s, so at the lowest scroll steps the metres per unit are several times those at normal walking.
        // A single scale per pose made the lowest steps a crawl (2 s from a standstill at 0.05: 0.40 m against
        // vanilla's 1.72 m), and learning that single scale at a slow speed made normal
        // walking 1.8x too fast afterwards. The scale is therefore kept per pose
        // and per speed step, seeded from vanilla measurements and learned live from the animator per step.
        /// <summary>The animator speed the current walk settles at.</summary>
        private static float TargetSpeed => _lastWishSpeed * Mathf.Max(_floorRatio, 1f);

        private static float _lastCalibrationLog = -10f;

        private static void Calibrate(MovementContext mc, Vector3 animatorDelta, float dt)
        {
            float modelSpeed = _lastVelocity.magnitude * _floorRatio;
            float target = _lastWishSpeed * _floorRatio;
            bool steady = modelSpeed > 0.01f && target > 0f && Mathf.Abs(modelSpeed - target) < 0.02f * target;
            _steadyTime = steady ? _steadyTime + dt : 0f;
            if (_steadyTime < 0.4f) return;
            float animatorSpeed = new Vector2(animatorDelta.x, animatorDelta.z).magnitude / dt;
            if (animatorSpeed < 0.05f) return;
            int p = WalkScale.PoseBucket(mc.PoseLevel), s = WalkScale.SpeedBucket(target);
            float current = WalkScale.MetresPerUnit(mc.PoseLevel, target);
            float seed = WalkScale.SeedMetresPerUnit(p / 10f, Mathf.Max(s, 1) * WalkScale.SpeedStep);
            WalkScale.Learn(p, s, Mathf.Clamp(Mathf.Lerp(current, animatorSpeed / modelSpeed, 0.05f), seed * 0.7f, seed * 1.3f));
            if (Time.time - _lastCalibrationLog > 2f)
            {
                _lastCalibrationLog = Time.time;
                Diag.Log(DiagChannel.Ground, $"[GroundModel] scale pose={p / 10f:F1} speed={target:F3}: {WalkScale.MetresPerUnit(mc.PoseLevel, target):F2} m/unit " +
                                             $"(seed {seed:F2}, animator {animatorSpeed:F2} m/s)");
            }
        }

        [HarmonyPatch(typeof(MovePlayerState), nameof(MovePlayerState.UpdatePosition))]
        [HarmonyPrefix]
        private static bool VelocityDrivenPosition(MovePlayerState __instance, float deltaTime)
        {
            if (!Settings.GroundModel.Value) return true;
            MovementContext mc = __instance.MovementContext;
            // Only on frames where the model computed this state's velocity (never sprint, AI or remote).
            if (_modelFrame != Time.frameCount || mc == null || !ReferenceEquals(mc, Plugin.LocalMovementContext) || deltaTime <= 0f) return true;
            // Prone keeps EFT's animation-driven displacement and never feeds the calibration: prone sets
            // PoseLevel to 0, so it would share the fully crouched scale despite its own animation set.
            if (mc.IsInPronePose) return true;
            try
            {
                Vector3 animatorDelta = mc.PlayerAnimatorDeltaPosition;
                Calibrate(mc, animatorDelta, deltaTime);
                float current = _lastVelocity.magnitude * _floorRatio;
                float target = TargetSpeed;
                float ms = WalkScale.DisplacementMetresPerSecond(mc.PoseLevel, current, target);
                Vector3 motion = current > 1e-6f
                    ? new Vector3(_lastVelocity.x, 0f, _lastVelocity.y) / _lastVelocity.magnitude * (ms * deltaTime)
                    : Vector3.zero;
                motion.y = animatorDelta.y;
                __instance.ApplyMotion(ref motion, deltaTime);
                if (!mc.IsGrounded) mc.PlayerAnimatorEnableFallingDown(true);
                return false;
            }
            catch (System.Exception ex)
            {
                Diag.Warn("[GroundModel] velocity-driven motion fell back to root motion this frame: " + ex.Message);
                return true;
            }
        }
    }
}
