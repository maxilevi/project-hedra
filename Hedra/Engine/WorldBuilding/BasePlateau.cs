using System;
using System.Numerics;
using Hedra.Engine.BiomeSystem;
using Hedra.Numerics;

namespace Hedra.Engine.WorldBuilding
{
    public abstract class BasePlateau
    {
        protected const float BorderMultiplier = 1.5f;

        protected BasePlateau(Vector2 Position) : this(Position, BaseHeightAt(Position))
        {
        }

        /* BaseHeight is the terrain height at Position, as BaseHeightAt returns it. */
        protected BasePlateau(Vector2 Position, float BaseHeight)
        {
            this.Position = Position;
            MaxHeight = Math.Max(BaseHeight, BiomePool.SeaLevel + 1);
        }

        /* Terrain height a new plateau at Position starts from. Expensive: it evaluates a full noise column. */
        public static float BaseHeightAt(Vector2 Position)
        {
            var region = World.BiomePool.GetRegion(Position.ToVector3());
            return region.Generation.GetAccurateMaxHeight(Position.X, Position.Y);
        }

        public Vector2 Position { get; }

        public float MaxHeight { get; set; }

        public bool NoTrees { get; set; }

        public bool NoPlants { get; set; }

        public abstract bool Collides(Vector2 Point);

        public abstract float Density(Vector2 Point);

        public virtual float Apply(Vector2 Point, float Height, out float Final, float SmallFrequency = 0)
        {
            Final = Density(Point);
            var addonHeight = (MaxHeight - Height) * Math.Max(Final, 0f);

            return Mathf.Lerp(
                Height,
                Math.Min(MaxHeight + SmallFrequency, Height + addonHeight),
                Final
            );
        }

        public abstract BoundingBox ToBoundingBox();

        public abstract BasePlateau Clone();

        /* Same as Clone, with the clone's base height already known (see BaseHeightAt). */
        public virtual BasePlateau Clone(float BaseHeight) => Clone();
    }
}