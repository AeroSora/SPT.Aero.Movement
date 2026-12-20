using System;

namespace Aero.Movement.Ground
{
    /// <summary>
    /// Unity-free walk scale: metres per model unit per pose and speed step (seeded from vanilla
    /// measurements, learned live), and the displacement curve used while the model decelerates.
    /// The displacement while slowing follows the vanilla walk's metres-per-second curve at the current
    /// speed instead of the target's scale, so changing from full speed to a slow walk does not dash.
    /// </summary>
    internal static class WalkScale
    {
        public const float SpeedStep = 0.025f;
        public const int SpeedBuckets = 49; // 0 .. 1.2 in model units (crouch settles above 1)
        private static readonly float[,] _metresPerUnit = new float[11, SpeedBuckets];

        // Vanilla standing walk, metres per second at a speed value (2 s walks from a standstill). Above the last point the scale is constant at 4.49 m per unit.
        public static readonly float[] SeedSpeeds = { 0.05f, 0.10f, 0.15f, 0.20f, 0.25f, 0.30f, 0.35f, 0.40f };
        public static readonly float[] SeedStandingMetresPerSecond = { 0.86f, 0.95f, 1.045f, 1.17f, 1.30f, 1.455f, 1.62f, 1.80f };
        public const float StandingMetresPerUnit = 4.49f;

        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        private static float Clamp01(float x) => x < 0f ? 0f : (x > 1f ? 1f : x);
        private static int Clamp(int x, int lo, int hi) => x < lo ? lo : (x > hi ? hi : x);
        private static int RoundToInt(float x) => (int)Math.Round(x, MidpointRounding.ToEven);

        public static float SeedMetresPerUnit(float pose, float speed)
        {
            float poseScale = Lerp(2.38f, StandingMetresPerUnit, Clamp01(pose)) / StandingMetresPerUnit;
            speed = Math.Max(speed, 0.01f);
            float metresPerSecond;
            if (speed >= SeedSpeeds[SeedSpeeds.Length - 1]) return StandingMetresPerUnit * poseScale;
            if (speed <= SeedSpeeds[0]) metresPerSecond = SeedStandingMetresPerSecond[0];
            else
            {
                int i = 1;
                while (SeedSpeeds[i] < speed) i++;
                float f = (speed - SeedSpeeds[i - 1]) / (SeedSpeeds[i] - SeedSpeeds[i - 1]);
                metresPerSecond = Lerp(SeedStandingMetresPerSecond[i - 1], SeedStandingMetresPerSecond[i], f);
            }
            return metresPerSecond / speed * poseScale;
        }

        public static int PoseBucket(float pose) => Clamp(RoundToInt(pose * 10f), 0, 10);
        public static int SpeedBucket(float speed) => Clamp(RoundToInt(speed / SpeedStep), 0, SpeedBuckets - 1);

        private static float BucketMetresPerUnit(int p, int s)
        {
            if (_metresPerUnit[p, s] <= 0f) _metresPerUnit[p, s] = SeedMetresPerUnit(p / 10f, Math.Max(s, 1) * SpeedStep);
            return _metresPerUnit[p, s];
        }

        /// <summary>Metres per model unit for a pose at a target speed (the animator speed the walk settles at).</summary>
        public static float MetresPerUnit(float pose, float targetSpeed) => BucketMetresPerUnit(PoseBucket(pose), SpeedBucket(targetSpeed));

        /// <summary>Calibrate's write.</summary>
        public static void Learn(int p, int s, float value) => _metresPerUnit[p, s] = value;

        public static void ResetLearned() => Array.Clear(_metresPerUnit, 0, _metresPerUnit.Length);

        /// <summary>
        /// Continuous walk curve in m/s: linear between bucket centres (i x step, running maximum of
        /// i x step x metres-per-unit), so it is non-decreasing for any learned state.
        /// </summary>
        public static float MetresPerSecond(float pose, float speed)
        {
            if (!(speed > 0f)) return 0f;
            int p = PoseBucket(pose);
            int last = SpeedBuckets - 1;
            int hi = (int)(speed / SpeedStep) + 1; // upper point of the interval
            bool above = hi > last;
            int stop = above ? last : hi;
            float prev = 0f, cur = 0f, run = 0f;
            for (int i = 1; i <= stop; i++)
            {
                prev = run;
                float y = i * SpeedStep * BucketMetresPerUnit(p, i);
                if (y > run) run = y;
                cur = run;
            }
            if (above) return cur + (speed - last * SpeedStep) * BucketMetresPerUnit(p, last);
            float x0 = (stop - 1) * SpeedStep;
            float f = (speed - x0) / SpeedStep;
            return prev + (cur - prev) * Clamp01(f);
        }

        /// <summary>
        /// Metres per second the body moves at a model speed. At or below the target it is the target's
        /// scale (start-up, stops, taps); above it the vanilla curve at the current speed, anchored at the target.
        /// </summary>
        public static float DisplacementMetresPerSecond(float pose, float current, float target)
        {
            float targetScale = MetresPerUnit(pose, target);
            if (current <= target) return current * targetScale;
            return target * targetScale + MetresPerSecond(pose, current) - MetresPerSecond(pose, target);
        }

        /// <summary>The speed in [0, maxSpeed] whose displacement equals metresPerSecond (bisection).</summary>
        public static float SpeedForMetresPerSecond(float pose, float metresPerSecond, float target, float maxSpeed)
        {
            if (metresPerSecond <= 0f) return 0f;
            if (DisplacementMetresPerSecond(pose, maxSpeed, target) <= metresPerSecond) return maxSpeed;
            float lo = 0f, hi = maxSpeed;
            for (int n = 0; n < 30; n++)
            {
                float mid = 0.5f * (lo + hi);
                if (DisplacementMetresPerSecond(pose, mid, target) < metresPerSecond) lo = mid; else hi = mid;
            }
            return 0.5f * (lo + hi);
        }
    }
}
