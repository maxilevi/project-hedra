using System;
using System.Diagnostics;
using System.Numerics;

namespace Hedra.Core
{
    /// <summary>
    ///     The impact of a landed hit: a short freeze of game time (hit stop) and a camera shake. Both run on wall
    ///     clock time, so they wear off while the game itself is frozen.
    /// </summary>
    public static class HitFeedback
    {
        /* Game time runs at this rate during a hit stop: almost frozen, so the hit reads as a heavy impact. */
        public const float StoppedTimeScale = .06f;
        private const float MaxHitStop = .15f;
        /* Shake strength fades by this factor per second; its square scales the offset so small shakes stay subtle. */
        private const float ShakeDecay = 6f;
        private const float MaxShakeOffset = .9f;
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly object Lock = new object();
        private static double _stopUntil;
        private static double _shakeStart;
        private static float _shake;
        [ThreadStatic] private static int _suppressed;

        private static double Now => Clock.Elapsed.TotalSeconds;

        public static bool Stopped => Now < _stopUntil;

        /// <summary>Damage dealt while suppressed (effects over time, like fire and poison) gets no impact.</summary>
        public static bool Suppressed => _suppressed > 0;

        public static IDisposable Suppress()
        {
            _suppressed++;
            return new Release();
        }

        /// <summary>Freezes game time for the given seconds; overlapping stops do not add up.</summary>
        public static void HitStop(float Seconds)
        {
            lock (Lock)
            {
                _stopUntil = Math.Max(_stopUntil, Now + Math.Min(Seconds, MaxHitStop));
            }
        }

        /// <summary>Shakes the camera with a strength from 0 to 1; a stronger shake replaces what is left of a weaker one.</summary>
        public static void Shake(float Strength)
        {
            lock (Lock)
            {
                var current = CurrentShake(Now);
                if (Strength <= current) return;
                _shake = Math.Min(Strength, 1f);
                _shakeStart = Now;
            }
        }

        /// <summary>The camera's offset for the current shake, in world units.</summary>
        public static Vector3 ShakeOffset(Vector3 Right, Vector3 Up)
        {
            var now = Now;
            var shake = CurrentShake(now);
            if (shake < .01f) return Vector3.Zero;
            var t = (float)now * 40f;
            /* Sums of unrelated sines: irregular like noise, but smooth from frame to frame. */
            var x = MathF.Sin(t * 1.3f) * .6f + MathF.Sin(t * 2.9f + 1.7f) * .4f;
            var y = MathF.Sin(t * 1.7f + 4.1f) * .6f + MathF.Sin(t * 3.3f + .3f) * .4f;
            return (Right * x + Up * y) * shake * shake * MaxShakeOffset;
        }

        private static float CurrentShake(double Now)
        {
            return _shake * MathF.Exp(-(float)(Now - _shakeStart) * ShakeDecay);
        }

        private sealed class Release : IDisposable
        {
            private bool _released;

            public void Dispose()
            {
                if (_released) return;
                _released = true;
                _suppressed--;
            }
        }
    }
}
