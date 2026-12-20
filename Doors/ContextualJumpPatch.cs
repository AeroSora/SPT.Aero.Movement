using Comfort.Common;
using EFT;
using EFT.Interactive;
using HarmonyLib;
using UnityEngine;

namespace Aero.Movement.Doors
{
    /// <summary>
    /// Contextual jump key: pressing jump while a breachable door is centered in view (within
    /// "Kick Door Range") kicks it instead of jumping; everywhere else, jump fires instantly
    /// and untouched. Decision is made in a single TryJump prefix — no detection windows, no
    /// input latency in either direction (the double-tap scheme's fatal flaws). While the kick
    /// is on cooldown the jump proceeds normally so the key is never dead.
    /// </summary>
    internal static class ContextualJumpPatch
    {

        [HarmonyPatch(typeof(MovementContext), nameof(MovementContext.TryJump))]
        [HarmonyPrefix]
        private static bool KickInsteadOfJump(MovementContext __instance)
        {
            if (!ReferenceEquals(__instance, Plugin.LocalMovementContext)) return true;

            Player player = Singleton<GameWorld>.Instance?.MainPlayer;


            if (!Settings.JumpKick.Value || !Settings.Kick.Value) return true;
            if (Time.time < Kick.CooldownUntil) return true;
            if (player == null) return true;

            Door door = DoorBreacher.FindBreachableDoor(player, logRejects: false);
            if (door == null) return true;

            // Always log a converted jump — rare (only when a breachable door is centered), so
            // not spammy, and it directly reveals contextual-kick eating tight-space jumps.
            Diag.Log(DiagChannel.Jump, $"[JumpBlock] jump->kick: contextual hit door '{door.Id}'");
            Kick.TryFire(player, __instance);
            return false;
        }
    }
}
