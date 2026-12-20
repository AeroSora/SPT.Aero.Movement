using BepInEx;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Aero.Movement.Fika")]

namespace Aero.Movement
{
    /// <summary>
    /// Wiring only: binds the settings, migrates old ones, applies the patches and dispatches the per-frame features.
    /// Each feature folder (Ground, Jump, Climb, Body, Doors, Fika) owns its patches and state.
    /// </summary>
    [BepInPlugin("aero.movement", "Aero.Movement", VERSION)]
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string VERSION = "0.3.0";

        internal static ManualLogSource Log;
        internal static Plugin Instance;

        /// <summary>The local player's MovementContext, refreshed every frame; patches scope to it.</summary>
        internal static MovementContext LocalMovementContext;

        /// <summary>Time.time of the local player's last frame with ground contact (coyote window).</summary>
        internal static float LastGroundedAt = -10f;

        internal static bool FikaPresent;

        /// <summary>Fika broadcasts, set by Aero.Movement.Fika.dll; null without Fika.</summary>
        internal static System.Action FikaKick;
        internal static System.Action<bool> FikaVault;
        internal static System.Action<string, Vector3, bool> FikaDoor;

        /// <summary>True while the climb assist is moving the player. Read by Aero.FPTweak's jump and landing camera (by
        /// reflection on this instance) so the corrective lift does not count as a landing.</summary>
        internal bool ClimbAssisting => Climb.ClimbAssist.Active;

        private Player _raidPlayer;

        private void Awake()
        {
            Log = Logger;
            Instance = this;

            Settings.Bind(Config);
            ConfigMigration.Run(Config);

            Harmony.CreateAndPatchAll(typeof(Ground.GroundMovementPatch));
            Harmony.CreateAndPatchAll(typeof(Ground.InertiaCurvePatch));
            Harmony.CreateAndPatchAll(typeof(Jump.JumpCurvePatch));
            Harmony.CreateAndPatchAll(typeof(Jump.CoyoteJumpPatch));
            Harmony.CreateAndPatchAll(typeof(Jump.ReliableJumpPatch));
            Harmony.CreateAndPatchAll(typeof(Climb.VaultGatePatches));
            Harmony.CreateAndPatchAll(typeof(Climb.ClimbDetection));
            Harmony.CreateAndPatchAll(typeof(Body.LeanPatch));
            Harmony.CreateAndPatchAll(typeof(Body.LeanTuning));
            Harmony.CreateAndPatchAll(typeof(Body.SprintStopPatch));
            Harmony.CreateAndPatchAll(typeof(Doors.KickStatePatch));
            Harmony.CreateAndPatchAll(typeof(Doors.ContextualJumpPatch));
            Harmony.CreateAndPatchAll(typeof(Doors.ReverseDoorClosePatch));

            Settings.ThinLedges.SettingChanged += (_, __) => Climb.ClimbDetection.Apply();
            Settings.ClimbReach.SettingChanged += (_, __) => Climb.ClimbDetection.Apply();
            Settings.LeanSpeed.SettingChanged += (_, __) => Body.LeanTuning.Apply();
            Settings.MaxLeanAngle.SettingChanged += (_, __) => Body.LeanTuning.Apply();
            // OnWeightUpdated runs only when the carried weight changes, so a toggle re-runs it.
            Settings.InertiaCurve.SettingChanged += (_, __) => Ground.InertiaCurvePatch.Refresh();

            // The Fika sync lives in Aero.Movement.Fika.dll, loaded only when Fika is installed.
            FikaPresent = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.fika.core")
                && Shared.FikaLoader.Load(System.IO.Path.GetDirectoryName(Info.Location), "Aero.Movement.Fika.dll", "Aero.Movement.Fika.MovementSync", Log);
            Log.LogInfo($"Aero.Movement {Info.Metadata.Version} loaded" + (FikaPresent ? " with Fika sync" : ""));
        }

        private void Update()
        {
            Player player = Singleton<GameWorld>.Instance?.MainPlayer;
            MovementContext mc = player?.MovementContext;
            LocalMovementContext = mc;
            if (mc == null) return;

            if (mc.IsGrounded)
                LastGroundedAt = Time.time;

            if (!ReferenceEquals(player, _raidPlayer))
            {
                _raidPlayer = player;
                Body.LeanTuning.Apply();
                Ground.InertiaCurvePatch.Refresh();
                Climb.ClimbDetection.Apply();
                Ground.OverweightRegen.Apply(player);
                Doors.DoorBreacher.ReverseOpened.Clear();
            }

            Doors.Kick.Update(player, mc);
            Climb.MidairVault.Update(player, mc);
            Body.CrawlSpeed.Update(mc);
            Climb.ClimbAssist.Update(player, mc);
        }

        /// <summary>Broadcasts a door breach to Fika peers; no-op without Fika.</summary>
        internal static void BroadcastDoor(string doorId, Vector3 kickerPosition, bool reverse)
        {
            FikaDoor?.Invoke(doorId, kickerPosition, reverse);
        }

        internal static void BroadcastKick()
        {
            FikaKick?.Invoke();
        }

        internal static void BroadcastVault(bool isVault)
        {
            FikaVault?.Invoke(isVault);
        }
    }
}
