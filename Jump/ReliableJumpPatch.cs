using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Aero.Movement.Jump
{
    /// <summary>
    /// Reliable jump tap. Player.Jump() is the input entry every jump goes through; it skips the jump when
    /// _vaultingTiming exceeds VaultingInputTime, because Space is both jump and vault and a held key counts as vault
    /// intent. That ate about 40% of jump presses. On a fresh press (a gap since the previous Player.Jump call, so a new
    /// tap rather than a sustained hold) while grounded, the timer is reset so the tap jumps; a continuous hold still
    /// vaults. Local player only. Development builds also log every press with the reason it did or did not jump.
    /// </summary>
    internal static class ReliableJumpPatch
    {
        private static readonly AccessTools.FieldRef<Player, float> VaultingTiming =
            AccessTools.FieldRefAccess<Player, float>("_vaultingTiming");

        private static float _lastJumpCall = -10f;

        [HarmonyPatch(typeof(Player), nameof(Player.Jump))]
        [HarmonyPrefix]
        private static void ResetVaultTimingOnTap(Player __instance)
        {
            try
            {
                if (__instance == null || !__instance.IsYourPlayer) return;

                MovementContext mc = __instance.MovementContext;
                float vaultInputTime = Singleton<GlobalConfiguration>.Instance.VaultingSettings.VaultingInputTime;
                bool grounded = mc.IsGrounded;
                float timing = VaultingTiming(__instance);
                bool freshPress = Time.time - _lastJumpCall > 0.1f;
                _lastJumpCall = Time.time;
                bool reset = Settings.JumpFixes.Value && freshPress && grounded && timing > vaultInputTime;
                if (reset)
                    VaultingTiming(__instance) = 0f;
            }
            catch { }
        }

    }
}
