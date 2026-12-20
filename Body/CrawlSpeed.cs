using EFT;
using UnityEngine;

namespace Aero.Movement.Body
{
    /// <summary>
    /// Prone crawl speed. The crawl is root-motion driven, so scaling the body Animator.speed while in
    /// ProneMovePlayerState scales movement and animation together. Restored on leaving the state, and never touched
    /// while the kick holds its own animator speed.
    /// </summary>
    internal static class CrawlSpeed
    {
        private static bool _applied;

        internal static void Update(MovementContext mc)
        {
            bool scale = mc.CurrentState is ProneMovePlayerState
                && !Mathf.Approximately(Settings.CrawlSpeed.Value, 1f)
                && !Doors.Kick.HoldsAnimatorSpeed;

            if (scale)
            {
                Animator body = BodyAnimator.GetCached(mc);
                if (body != null)
                {
                    body.speed = Settings.CrawlSpeed.Value;
                    _applied = true;
                }
            }
            else if (_applied)
            {
                if (!Doors.Kick.HoldsAnimatorSpeed)
                {
                    Animator body = BodyAnimator.GetCached(mc);
                    if (body != null) body.speed = 1f;
                }
                _applied = false;
            }
        }
    }
}
