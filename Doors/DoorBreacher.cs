using Comfort.Common;
using EFT;
using EFT.GlobalEvents;
using EFT.Interactive;
using HarmonyLib;
using UnityEngine;

namespace Aero.Movement.Doors
{
    /// <summary>
    /// Door handling for the free kick: finds the door in front of the player and swings it
    /// open AWAY from the kicker regardless of hinge side. Wrong-side kicks replicate
    /// Door.KickOpen with the open angle mirrored across the shut position
    /// (2*CloseAngle - OpenAngle); the vanilla interaction state machine handles the rest
    /// (DoorState=Open at the mirrored angle, smooth close works from any current angle).
    /// Vanilla door interactions (prompts, handles, AI, breach UI) are untouched.
    /// Raycast/side-test patterns adapted from the spt-doordash reference source.
    /// </summary>
    internal static class DoorBreacher
    {
        public static Door FindBreachableDoor(Player player, bool logRejects = true)
        {
            return Eligible(AimCast(player), logRejects);
        }

        private static Door Eligible(Door door, bool logRejects)
        {
            if (door == null) return null;
            bool stateOk = door.DoorState == EDoorState.Shut
                || (door.DoorState == EDoorState.Locked && Settings.KickLocked.Value);
            bool breachOk = door.CanBeBreached || Settings.KickReinforced.Value;
            if (!stateOk || !door.Operatable || !breachOk)
            {
                if (logRejects)
                    Diag.Log(DiagChannel.Jump, $"[DoorKick] door '{door.Id}' rejected: state={door.DoorState} operatable={door.Operatable} canBeBreached={door.CanBeBreached}");
                return null;
            }
            return door;
        }

        // Camera-aim with a SphereCast fallback. The doordash body-forward thin-ray pattern only
        // works at contact distance (you literally run into the door); a kick fires from 1-2 m
        // out where aim deviation made it miss most of the time.
        private static Door AimCast(Player player)
        {
            Vector3 origin, dir;
            Camera cam = Camera.main;
            if (cam != null)
            {
                origin = cam.transform.position;
                dir = cam.transform.forward;
            }
            else
            {
                Transform t = player.gameObject.transform;
                origin = t.position + new Vector3(0f, 1.4f, 0f);
                dir = t.forward;
            }

            if (Physics.Raycast(origin, dir, out RaycastHit hit, Tuning.KickDoorRange, LayersMaskController.PlayerStaticDoorMask))
            {
                Door door = hit.collider.GetComponentInParent<Door>();
                if (door != null) return door;
            }
            if (Physics.SphereCast(origin, 0.25f, dir, out hit, Tuning.KickDoorRange, LayersMaskController.PlayerStaticDoorMask))
                return hit.collider.GetComponentInParent<Door>();
            return null;
        }

        /// <summary>Camera-aim ray helper shared by the door and obstacle checks. Returns the
        /// origin/direction the player is "kicking" along.</summary>
        private static void AimRay(Player player, out Vector3 origin, out Vector3 dir)
        {
            Camera cam = Camera.main;
            if (cam != null) { origin = cam.transform.position; dir = cam.transform.forward; }
            else { Transform t = player.gameObject.transform; origin = t.position + new Vector3(0f, 1.4f, 0f); dir = t.forward; }
        }

        /// <summary>Fail detection: is the kick hitting something solid that it can't open —
        /// a wall, an object, or a door we just rejected (locked / non-breachable per config)?
        /// Returns true → play the failed-breach animation with reduced recoil. Hitting open air
        /// or a breachable door is NOT a fail.</summary>
        public static bool IsFailedKick(Player player)
        {
            AimRay(player, out Vector3 origin, out Vector3 dir);
            float range = Tuning.KickDoorRange;

            // A breachable door in front = success (handled separately); a door that AimCast
            // finds but Eligible rejects (locked / non-breachable) = fail.
            if (Physics.Raycast(origin, dir, out RaycastHit dhit, range, LayersMaskController.PlayerStaticDoorMask))
            {
                Door d = dhit.collider.GetComponentInParent<Door>();
                if (d != null)
                {
                    bool breachable = Eligible(d, logRejects: false) != null;
                    Diag.Log(DiagChannel.Jump, $"[KickFail] door '{d.Id}' in front, breachable={breachable} → {(breachable ? "success" : "FAIL")}");
                    return !breachable;
                }
            }

            // No door — solid world geometry within range = kicking a wall/object = fail.
            bool wall = Physics.Raycast(origin, dir, out RaycastHit whit, range, LayersMaskController.PlayerStaticCollisionsMask);
            Diag.Log(DiagChannel.Jump, $"[KickFail] no door; wallInFront={wall}" + (wall ? $" ('{whit.collider.name}' @ {whit.distance:F2}m)" : "") + $" → {(wall ? "FAIL" : "success/whiff")}");
            return wall;
        }

        public static void KickOpenAwayFromPlayer(Door door, Vector3 playerPosition)
        {
            bool reverse = SwingsTowardsPlayer(door, playerPosition);
            if (reverse)
                ReverseKickOpen(door, playerPosition);
            else
                door.KickOpen(playerPosition);
            Plugin.BroadcastDoor(door.Id, playerPosition, reverse);
        }

        /// <summary>Hinge-side test: does the vanilla swing arc move toward the player?</summary>
        public static bool SwingsTowardsPlayer(Door door, Vector3 playerPosition)
        {
            Vector3 shutNormal = door.GetDoorRotation(door.GetAngle(EDoorState.Shut)) * WorldInteractiveObject.GetRotationAxis(door.DoorForward, door.transform);
            Vector3 openNormal = door.GetDoorRotation(door.GetAngle(EDoorState.Open)) * WorldInteractiveObject.GetRotationAxis(door.DoorForward, door.transform);
            Vector3 swing = shutNormal + openNormal;
            Vector3 toPlayer = playerPosition - door.transform.position;
            return Vector2.Dot(new Vector2(toPlayer.x, toPlayer.z).normalized, new Vector2(swing.x, swing.z).normalized) > 0f;
        }

        /// <summary>Doors currently sitting on their REVERSE side (opened by our kick/ram, locally
        /// or via a received Fika packet). Their close/open transitions must be driven along the
        /// reverse path (ReverseDoorClosePatch) or the vanilla angle math sweeps ~200° through
        /// the wall. Cleared per raid.</summary>
        internal static readonly System.Collections.Generic.HashSet<string> ReverseOpened =
            new System.Collections.Generic.HashSet<string>();

        /// <summary>Door.KickOpen replicated with the mirrored open angle. Internal: also the
        /// replay entry for received Fika door packets (which must NOT re-broadcast).</summary>
        internal static void ReverseKickOpen(Door door, Vector3 playerPosition)
        {
            var interaction = (WorldInteractiveObject.InteractionState)AccessTools.Field(typeof(WorldInteractiveObject), "_interaction").GetValue(door);
            if (interaction.ResultState == EDoorState.Breaching && !interaction.Break)
                return;

            // Fixed reverse arc (default 90°) instead of mirroring the full OpenAngle: many
            // hinges aren't built for a reverse swing and a mirrored 110-120° buries the door
            // model in the wall. There is no usable map-geometry query for the
            // swing arc, so a conservative fixed angle is the safe choice.
            float swingSign = Mathf.Sign(Mathf.DeltaAngle(door.CloseAngle, door.OpenAngle));
            float mirroredAngle = door.CloseAngle - swingSign * Tuning.KickReverseAngle;
            interaction.InitSmoothOpen(EDoorState.Breaching, door.CloseAngle, mirroredAngle, door.KickCurve);
            door.StartCoroutine(door.SmoothDoorOpenCoroutine(EDoorState.Open, isLocalInteraction: true));
            door.IsBroken = true;

            var brokenDoor = Traverse.Create(door).Field("brokenDoor_0").GetValue<BrokenDoor>();
            if (brokenDoor != null)
                brokenDoor.Breach(playerPosition);
            if (door.BreachSound != null)
                door.PlaySoundAtPoint(door.GetSoundPos(), door.BreachSound, BetterAudio.AudioSourceGroupType.InteractiveObjects, 60, 1f);
            if (Singleton<GameWorld>.Instantiated && Singleton<GameWorld>.Instance.IsLocalGame())
                GlobalEventsController.CreateEvent<InteractiveObjectInteractionResultEvent>().Invoke(door, EDoorState.Open);

            ReverseOpened.Add(door.Id);
            Diag.Log($"[DoorKick] reverse-breached '{door.Id}' to {mirroredAngle:F0} deg (vanilla open={door.OpenAngle:F0} deg)");
        }

        /// <summary>Closes a reverse-opened door along the REVERSE path: from wherever it rests
        /// back to CloseAngle — a sweep that retraces our own opening arc and can never pass
        /// through the wall. Untracks the door: from Shut onward it is fully vanilla again.</summary>
        internal static void ReverseClose(Door door)
        {
            var interaction = (WorldInteractiveObject.InteractionState)AccessTools.Field(typeof(WorldInteractiveObject), "_interaction").GetValue(door);
            interaction.InitSmoothOpen(EDoorState.Shut, door.CurrentAngle, door.CloseAngle);
            door.StartCoroutine(door.SmoothDoorOpenCoroutine(EDoorState.Shut, isLocalInteraction: true));
            ReverseOpened.Remove(door.Id);
            if (Singleton<GameWorld>.Instantiated && Singleton<GameWorld>.Instance.IsLocalGame())
                GlobalEventsController.CreateEvent<InteractiveObjectInteractionResultEvent>().Invoke(door, EDoorState.Shut);
            Diag.Log($"[DoorKick] reverse-closed '{door.Id}' from {door.CurrentAngle:F0} deg back to {door.CloseAngle:F0} deg");
        }
    }
}
