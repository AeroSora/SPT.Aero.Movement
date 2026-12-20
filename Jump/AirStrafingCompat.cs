using BepInEx.Bootstrap;
using BepInEx.Configuration;

namespace Aero.Movement.Jump
{
    /// <summary>
    /// Air Strafing (com.dark.airstrafing) replaces JumpPlayerState.ProcessJumpMovement with a prefix that returns false,
    /// as JumpCurvePatch does. Harmony runs every prefix even after one returns false, so with both installed each moved
    /// the player in the same frame and the air motion was applied twice. While Air Strafing is loaded and its own
    /// "Enable air strafing" setting is on, it owns the air step and JumpCurvePatch's replacement stands aside (Aero's
    /// ascent/descent curve is not applied to those jumps); everything else in Aero.Movement is unaffected. Its setting is
    /// read live, so switching it off in-game gives the air step back to Aero.Movement.
    /// </summary>
    internal static class AirStrafingCompat
    {
        internal const string Guid = "com.dark.airstrafing";

        private static bool _resolved;
        private static ConfigEntry<bool> _enabled;
        private static bool? _lastOwned;

        /// <summary>True while Air Strafing is loaded and its air control is on.</summary>
        internal static bool OwnsAirStep
        {
            get
            {
                Resolve();
                bool owned = _enabled != null && _enabled.Value;
                if (_lastOwned != owned)
                {
                    _lastOwned = owned;
                    if (_enabled != null)
                        Plugin.Log.LogInfo(owned
                            ? "[AirStrafing] Air Strafing's air control is on: it moves the player in the air and Aero.Movement's jump curve stands aside"
                            : "[AirStrafing] Air Strafing's air control is off: Aero.Movement's jump curve moves the player in the air");
                }
                return owned;
            }
        }

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            if (!Chainloader.PluginInfos.TryGetValue(Guid, out var info) || info.Instance == null) return;
            if (info.Instance.Config.TryGetEntry(new ConfigDefinition("1. Air Strafing", "Enable air strafing"), out ConfigEntry<bool> entry))
            {
                _enabled = entry;
                Plugin.Log.LogInfo($"[AirStrafing] Air Strafing {info.Metadata.Version} found");
            }
            else
            {
                Plugin.Log.LogWarning($"[AirStrafing] Air Strafing {info.Metadata.Version} found, but its \"Enable air strafing\" setting was not; Aero.Movement's jump curve stays on and both will move the player in the air");
            }
        }
    }
}
