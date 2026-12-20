using EFT;
using EFT.Interactive;
using HarmonyLib;
using UnityEngine;

namespace Aero.Movement.Doors
{
    /// <summary>
    /// The kick animator state carries a PlayerStateContainer bridge (same mechanism the
    /// midair vault relies on), so our cosmetic kick CrossFade also enters
    /// BreachDoorState — with no door in InteractionInfo. Its Enter/Exit then NRE on the
    /// null Door_0, ProcessStateEnter aborts mid-switch, and the player is wedged in the breach
    /// state (movement stays locked after the kick). This prefix swallows
    /// only door-less BreachDoorState entries; our kick clears InteractionInfo when it fires,
    /// and real vanilla breaches set their door right before the state switch, so they pass.
    /// </summary>
    internal static class KickStatePatch
    {
        [HarmonyPatch(typeof(MovementContext), nameof(MovementContext.ProcessStateEnter))]
        [HarmonyPrefix]
        private static bool BlockDoorlessBreachState(MovementContext __instance, BaseMovementState enteredState)
        {
            if (!(enteredState is BreachDoorState))
                return true;
            if (__instance.InteractionInfo.WorldInteractiveObject is Door)
                return true;

            Diag.Log(DiagChannel.Jump, "[Kick] suppressed door-less BreachDoorState entry");
            return false;
        }
    }
}
