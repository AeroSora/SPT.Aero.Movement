using EFT.Interactive;
using HarmonyLib;

namespace Aero.Movement.Doors
{
    /// <summary>
    /// A reverse-opened door rests on the OPPOSITE side of its frame (e.g. −90° when vanilla
    /// open is +110°). Vanilla state transitions compute their sweep via DeltaAngle toward the
    /// VANILLA target angle, so from the reverse side the "shortest" path can go ~160-200°
    /// straight through the wall. SetDoorState is the
    /// single choke point for Open()/Close()/sync-driven smooth transitions — for tracked
    /// reverse doors we take over:
    ///  - Shut → ReverseClose: retrace our own arc back to the frame, then untrack (door is
    ///    fully vanilla again from Shut onward). Runs identically on Fika peers (each client
    ///    tracked the door when it replayed our reverse packet).
    ///  - Open → the door is ALREADY physically open on the reverse side: set the state without
    ///    any sweep (no rotation at all) — kills the wrong-way swing regardless of which state
    ///    the vanilla flow thought it was in.
    /// force=true transitions (teleport-style snaps) are left to vanilla.
    /// </summary>
    internal static class ReverseDoorClosePatch
    {
        [HarmonyPatch(typeof(WorldInteractiveObject), nameof(WorldInteractiveObject.SetDoorState))]
        [HarmonyPrefix]
        private static bool GuardReverseDoor(WorldInteractiveObject __instance, EDoorState state, bool force)
        {
            if (force) return true;
            if (!(__instance is Door door)) return true;
            if (!DoorBreacher.ReverseOpened.Contains(door.Id)) return true;

            Diag.Log($"[DoorKick] SetDoorState({state}) on reverse door '{door.Id}' (DoorState={door.DoorState} angle={door.CurrentAngle:F0}) — taking over");

            if (state == EDoorState.Shut)
            {
                if (!door.CanStartInteraction(EDoorState.Shut))
                    return false; // vanilla would refuse too; just swallow
                DoorBreacher.ReverseClose(door);
                return false;
            }
            if (state == EDoorState.Open)
            {
                // Already physically open (reverse side) — accept the state, move nothing.
                door.DoorState = EDoorState.Open;
                return false;
            }
            return true; // other states (Locked etc.) — vanilla
        }
    }
}
