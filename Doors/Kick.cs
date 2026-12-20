using EFT;
using EFT.Interactive;
using UnityEngine;

namespace Aero.Movement.Doors
{
    /// <summary>
    /// Free kick. The body animator is CrossFaded straight into the kick state (setting the Kick bool would route into
    /// the door-approach machinery: pose forced to 0, movement and camera locked, no clip away from doors). A door in
    /// front that may be kicked open is breached at the foot's impact; a wall or a refused door plays the failed variant
    /// with reduced recoil; open air plays the animation only. Animator.speed scales the whole body animator, so the kick
    /// speed is held only for the kick window.
    /// </summary>
    internal static class Kick
    {
        private static float _cooldownUntil = -1f;
        private static Door _pendingDoor;
        private static Vector3 _pendingPosition;
        private static float _impactAt;
        private static bool _impactPending;
        private static bool _impactFail;
        private static Animator _speedBody;
        private static float _speedRestoreAt;

        internal static float CooldownUntil => _cooldownUntil;
        internal static bool HoldsAnimatorSpeed => _speedBody != null;

        /// <summary>Fires the kick (kick key or contextual jump press), cooldown-gated.</summary>
        internal static void TryFire(Player player, MovementContext mc)
        {
            if (!Settings.Kick.Value || Time.time < _cooldownUntil) return;
            // A planted-foot action: no air kicks (this also blocks a coyote jump turning into a contextual kick).
            if (!mc.IsGrounded) return;

            Animator body = BodyAnimator.Get(mc.PlayerAnimator);
            if (body == null)
            {
                Diag.Warn("[Kick] body animator unavailable");
                return;
            }

            Door door = DoorBreacher.FindBreachableDoor(player);
            bool fail = door == null && DoorBreacher.IsFailedKick(player);
            mc.PlayerAnimatorSetKickSucceed(!fail);

            // Clear stale interaction targets so the kick state's bridge never enters BreachDoorState against a door from
            // an earlier interaction (KickStatePatch guards the door-less case).
            mc.InteractionInfo = default(InteractionInfo);
            bool useShort = body.HasState(0, BodyAnimator.KickStateShortHash);
            body.CrossFade(useShort ? BodyAnimator.KickStateShortHash : BodyAnimator.KickStateFullHash, 0.1f, 0);

            float speed = Mathf.Max(0.1f, Settings.KickAnimationSpeed.Value);
            body.speed = speed;
            _speedBody = body;
            _speedRestoreAt = Time.time + 1.4f / speed;
            _cooldownUntil = Time.time + 1.5f / speed;

            // Impact only when the foot meets something: a door to breach, or a wall (failed kick).
            _pendingDoor = door;
            _pendingPosition = player.Position;
            _impactFail = fail;
            _impactAt = Time.time + Tuning.KickImpactDelay / speed;
            _impactPending = door != null || fail;
            Diag.Log(DiagChannel.Jump, $"[Kick] fired fail={fail} contact={_impactPending} door={(door != null ? door.Id : "none")} state={mc.CurrentState?.GetType().Name} pose={mc.PoseLevel:F2}");

            Plugin.BroadcastKick();
        }

        internal static void Update(Player player, MovementContext mc)
        {
            KeyCode kickKey = Settings.KickKey.Value.MainKey;
            if (Settings.Kick.Value && kickKey != KeyCode.None && Input.GetKeyDown(kickKey))
                TryFire(player, mc);

            if (_impactPending && Time.time >= _impactAt)
            {
                _impactPending = false;
                if (_pendingDoor != null)
                {
                    DoorBreacher.KickOpenAwayFromPlayer(_pendingDoor, _pendingPosition);
                    _pendingDoor = null;
                }
                float recoil = _impactFail ? Tuning.KickFailRecoilMultiplier : 1f;
                player.ProceduralWeaponAnimation?.ForceReact?.AddForce(1f, Tuning.KickRecoilHands * recoil, Tuning.KickRecoilCamera * recoil);
            }

            if (_speedBody != null && Time.time >= _speedRestoreAt)
            {
                _speedBody.speed = 1f;
                _speedBody = null;
            }
        }


        /// <summary>Replays the kick animation on an observed (remote) player's body animator.</summary>
        internal static void PlayOnObserved(Player player)
        {
            try
            {
                Animator body = BodyAnimator.Get(player.MovementContext?.PlayerAnimator);
                if (body != null && body.HasState(0, BodyAnimator.KickStateShortHash))
                    body.CrossFade(BodyAnimator.KickStateShortHash, 0.1f, 0);
            }
            catch { }
        }
    }
}
