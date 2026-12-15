using System;
using System.Numerics;
using Hedra.Numerics;

namespace Hedra.Engine.WorldBuilding
{
    public class SquaredPlateau : BasePlateau, IBoundingBox
    {
        public SquaredPlateau(Vector2 Position, float Width) : base(Position)
        {
            this.Width = Width;
        }

        private float Width { get; }
        public float Hardness { get; set; } = 1f;

        public override bool Collides(Vector2 Point)
        {
            return DoCollides(Point, Width);
        }

        public Vector2 LeftCorner => Position - new Vector2(Width * .5f, 0);
        public Vector2 RightCorner => Position + new Vector2(Width * .5f, 0);
        public Vector2 BackCorner => Position - new Vector2(0, Width * .5f);
        public Vector2 FrontCorner => Position + new Vector2(0, Width * .5f);

        private bool DoCollides(Vector2 Point, float Width)
        {
            var unCenteredPosition = Position - Width * Vector2.One * .5f;
            return Point.X < unCenteredPosition.X + Width && Point.X > unCenteredPosition.X &&
                   Point.Y < unCenteredPosition.Y + Width && Point.Y > unCenteredPosition.Y;
        }

        public override float Density(Vector2 Point)
        {
            if (Collides(Point)) return 1;
            if (!DoCollides(Point, Width * BorderMultiplier)) return 0;
            var halfWidth = Width * .5f;
            var nearest = new Vector2(
                Mathf.Clamp(Point.X, Position.X - halfWidth, Position.X + halfWidth),
                Mathf.Clamp(Point.Y, Position.Y - halfWidth, Position.Y + halfWidth)
            );
            return Math.Max(0f, 1.0f - (nearest - Point).LengthFast() * .04f * Hardness);
        }

        public override BoundingBox ToBoundingBox()
        {
            return new BoundingBox(Position, Width * BorderMultiplier);
        }

        public override BasePlateau Clone() => Clone(BaseHeightAt(Position));

        public override BasePlateau Clone(float BaseHeight)
        {
            return new RoundedPlateau(Position, Width, BaseHeight)
            {
                Hardness = Hardness,
                NoPlants = NoPlants,
                NoTrees = NoTrees
            };
        }
    }
}