using EFT;
using UnityEngine;

namespace Aero.Movement.Ground
{
    /// <summary>
    /// Stamina regeneration while severely overweight. Once Overweight >= 1 EFT activates the OverweightIdle
    /// consumption, whose drain is SelfRestoration + OverweightConsumptionByPose[pose]: it cancels regeneration exactly
    /// and bleeds on top, so a severely overweight player never recovers. The drain is rewritten to
    /// SelfRestoration x (1 - percent / 100), a small net recovery. Swapping the Func on the game's own deferred value
    /// keeps its dirty caching and every SetDirty() the game issues on weight, pose and energy changes.
    /// </summary>
    internal static class OverweightRegen
    {
        private static PhysicalBase _patched;

        internal static void Apply(Player player)
        {
            Physical physical = player?.Physical as Physical;
            if (physical == null || ReferenceEquals(_patched, physical)) return;
            if (!physical.Consumptions.TryGetValue(Physical.EConsumptionType.OverweightIdle, out Physical.Consumption idle)
                || idle?.Delta?.Update == null) return;

            System.Func<float> vanilla = idle.Delta.Update;
            idle.Delta.Update = () =>
            {
                try
                {
                    float percent = Settings.OverweightRegenPercent.Value;
                    if (percent <= 0f) return vanilla();
                    return physical.Stamina.SelfRestoration * (1f - Mathf.Clamp01(percent / 100f));
                }
                catch { return vanilla(); }
            };
            _patched = physical;
            Diag.Log($"[Encumbrance] overweight drain rewritten: severely overweight regenerates at {Settings.OverweightRegenPercent.Value:F0}% of normal");
        }
    }
}
