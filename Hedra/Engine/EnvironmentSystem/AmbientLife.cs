using System;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.PhysicsSystem;
using Hedra.Engine.Rendering.Particles;
using Hedra.Game;
using Hedra.Numerics;

namespace Hedra.Engine.EnvironmentSystem
{
    /// <summary>
    ///     Small life around the player so the land never looks still: fireflies hovering over the ground at
    ///     night and pollen drifting on the wind by day.
    /// </summary>
    public class AmbientLife : IDisposable
    {
        private const float FireflyRadius = 72;
        private const float PollenRadius = 56;
        private const float FirefliesPerSecond = 24;
        private const float PollenPerSecond = 14;
        private static readonly Vector3 Wind = new Vector3(1f, .12f, .45f);

        private readonly ParticleSystem _fireflies;
        private readonly ParticleSystem _pollen;
        private readonly Random _rng = new Random();
        private float _fireflyDebt;
        private float _pollenDebt;

        public AmbientLife()
        {
            _fireflies = new ParticleSystem
            {
                Emissive = true,
                Grayscale = false,
                VariateUniformly = true,
                RandomRotation = false,
                GravityEffect = 0,
                PositionErrorMargin = Vector3.Zero,
                ScaleErrorMargin = Vector3.One * .05f,
                Scale = Vector3.One * .3f,
                ParticleLifetime = 5f
            };
            _pollen = new ParticleSystem
            {
                Grayscale = false,
                VariateUniformly = true,
                RandomRotation = true,
                GravityEffect = 0,
                PositionErrorMargin = Vector3.Zero,
                ScaleErrorMargin = Vector3.One * .04f,
                Scale = Vector3.One * .14f,
                ParticleLifetime = 7f
            };
        }

        /// <summary>0 by day, 1 at night, with an hour or so of dusk and dawn in between.</summary>
        private static float Night
        {
            get
            {
                var t = SkyManager.DayTime;
                var dusk = Mathf.Clamp((t - 18500) / 2000, 0, 1);
                var dawn = Mathf.Clamp((7000 - t) / 2000, 0, 1);
                return Math.Max(dusk, dawn);
            }
        }

        public void Update(Vector3 PlayerPosition)
        {
            if (GameManager.InStartMenu || GameSettings.UnderWaterEffect || Time.Paused) return;

            var night = Night;
            _fireflyDebt += FirefliesPerSecond * night * Time.DeltaTime;
            _pollenDebt += PollenPerSecond * (1 - night) * Time.DeltaTime;
            for (; _fireflyDebt >= 1; _fireflyDebt -= 1) EmitFirefly(PlayerPosition);
            for (; _pollenDebt >= 1; _pollenDebt -= 1) EmitPollen(PlayerPosition);
        }

        private void EmitFirefly(Vector3 Center)
        {
            if (!GroundNear(Center, FireflyRadius, out var ground)) return;
            _fireflies.Position = ground + Vector3.UnitY * (1.5f + _rng.NextFloat() * 8f);
            /* Slow wandering: each one drifts its own way at about a unit per second. */
            _fireflies.Direction = new Vector3(_rng.NextFloat() - .5f, (_rng.NextFloat() - .5f) * .5f,
                _rng.NextFloat() - .5f) * .09f;
            _fireflies.Color = _rng.Next(0, 4) == 0
                ? new Vector4(1f, .86f, .32f, 1)
                : new Vector4(.8f, 1f, .36f, 1);
            _fireflies.Emit();
        }

        private void EmitPollen(Vector3 Center)
        {
            if (!GroundNear(Center, PollenRadius, out var ground)) return;
            _pollen.Position = ground + Vector3.UnitY * (2f + _rng.NextFloat() * 12f);
            _pollen.Direction = (Wind + new Vector3(_rng.NextFloat() - .5f, _rng.NextFloat() * .3f,
                _rng.NextFloat() - .5f) * .6f) * .1f;
            _pollen.Color = _rng.Next(0, 3) == 0
                ? new Vector4(1f, .93f, .55f, 1)
                : new Vector4(.97f, .97f, .9f, 1);
            _pollen.Emit();
        }

        /* A random point on the land within Radius of Center; none over water or unloaded ground. */
        private bool GroundNear(Vector3 Center, float Radius, out Vector3 Ground)
        {
            var angle = _rng.NextFloat() * MathF.PI * 2;
            var distance = MathF.Sqrt(_rng.NextFloat()) * Radius;
            var x = Center.X + MathF.Cos(angle) * distance;
            var z = Center.Z + MathF.Sin(angle) * distance;
            var height = Physics.HeightAtPosition(x, z);
            Ground = new Vector3(x, height, z);
            var chunk = World.GetChunkAt(Ground);
            if (chunk == null || !chunk.BuildedWithStructures) return false;
            if (!chunk.HasWater) return true;
            var block = World.ToBlockSpace(Ground);
            return height > (chunk.GetHighestWaterY((int)block.X, (int)block.Z) + 1) * Chunk.BlockSize;
        }

        public void Dispose()
        {
            _fireflies.Dispose();
            _pollen.Dispose();
        }
    }
}
