using System;
using System.Numerics;
using BulletSharp;
using Hedra.Components;
using Hedra.Engine.Bullet;
using Hedra.Engine.PhysicsSystem;
using Hedra.Engine.Player;
using Hedra.EntitySystem;
using Hedra.Game;

namespace Hedra.WeaponSystem
{
    /// <summary>
    ///     Finds what the crosshair points at, so that every ranged attack flies from the weapon to that point.
    /// </summary>
    public static class Aim
    {
        /* World units. Beyond this the crosshair counts as pointing at the open sky. */
        public const float MaxDistance = 200f;
        /* How far away an enemy lights up the crosshair and attracts shots. */
        public const float EnemyRange = 150f;
        /* Extra size of an enemy per unit of distance when aim assist is on, about 1.5 degrees. */
        private const float AssistSlope = .026f;
        /* Extra size of an enemy against flying shots when aim assist is on. */
        public const float AssistHitMargin = .6f;
        private const float MinTargetDistance = 4f;

        public static float HitMargin => GameSettings.AimAssist ? AssistHitMargin : 0f;

        /// <summary>The point under the crosshair, pulled onto a near enemy when aim assist is on.</summary>
        public static Vector3 PointFor(IPlayer Player)
        {
            return Find(Player, true).Point;
        }

        /// <summary>The hostile entity a shot would go for right now, or null.</summary>
        public static IEntity EnemyFor(IPlayer Player)
        {
            var target = Find(Player, false);
            return target.Hostile ? target.Entity : null;
        }

        /// <summary>The direction from a muzzle to the point under the crosshair.</summary>
        public static Vector3 DirectionFrom(IPlayer Player, Vector3 Muzzle)
        {
            return Vector3.Normalize(PointFor(Player) - Muzzle);
        }

        private static AimTarget Find(IPlayer Player, bool NeedsGround)
        {
            var eye = Player.View.CameraEyePosition;
            var direction = Player.View.CrossDirection;
            /* Start level with the player: whatever stands between the camera and them is not a target. */
            var chest = Player.Position + Vector3.UnitY * Player.Model.Height * .5f;
            var start = eye + direction * Math.Max(0, Vector3.Dot(chest - eye, direction));

            var groundDistance = GroundDistance(start, direction, NeedsGround);
            var best = default(IEntity);
            var bestDistance = groundDistance;
            var bestHostile = false;
            var assisted = default(IEntity);
            var assistedDistance = float.MaxValue;
            var entities = World.InRadius<IEntity>(Player.Position, MaxDistance);
            for (var i = 0; i < entities.Length; ++i)
            {
                var entity = entities[i];
                if (!IsTarget(Player, entity)) continue;
                GetHitbox(entity, out var center, out var half);
                var hostile = IsHostile(Player, entity) &&
                              (entity.Position - Player.Position).LengthSquared() < EnemyRange * EnemyRange;
                if (Intersects(start, direction, center, half, out var distance))
                {
                    if (distance >= bestDistance) continue;
                    best = entity;
                    bestDistance = distance;
                    bestHostile = hostile;
                }
                else if (hostile && GameSettings.AimAssist)
                {
                    var margin = Math.Max(0, Vector3.Dot(center - start, direction)) * AssistSlope;
                    if (!Intersects(start, direction, center, half + new Vector3(margin), out distance) ||
                        distance >= assistedDistance) continue;
                    assisted = entity;
                    assistedDistance = distance;
                }
            }

            if (!bestHostile && assisted != null)
            {
                var point = PullInside(assisted, start, direction);
                var blocked = best != null && bestDistance < assistedDistance || IsBlocked(start, point);
                if (!blocked) return new AimTarget(point, assisted, true);
            }

            return new AimTarget(start + direction * Math.Max(bestDistance, MinTargetDistance), best, bestHostile);
        }

        /* The spot of the enemy closest to the crosshair, a bit inside its outline. */
        private static Vector3 PullInside(IEntity Entity, Vector3 Start, Vector3 Direction)
        {
            GetHitbox(Entity, out var center, out var half);
            var closest = Start + Direction * Vector3.Dot(center - Start, Direction);
            return Vector3.Clamp(closest, center - half * .7f, center + half * .7f);
        }

        private static float GroundDistance(Vector3 Start, Vector3 Direction, bool SearchHeights)
        {
            if (Raycast(Start, Start + Direction * MaxDistance, out var point)) return (point - Start).Length();
            if (!SearchHeights) return MaxDistance;
            /* Terrain far from every creature has no active colliders, so walk over the heights instead. */
            const float step = 4f;
            for (var distance = step; distance < MaxDistance; distance += step)
            {
                if (!IsUnderground(Start + Direction * distance)) continue;
                var low = distance - step;
                var high = distance;
                for (var i = 0; i < 5; ++i)
                {
                    var middle = (low + high) * .5f;
                    if (IsUnderground(Start + Direction * middle)) high = middle;
                    else low = middle;
                }

                /* Starting under a roof or in a cave says nothing about what is ahead. */
                return low <= 0 ? MaxDistance : high;
            }

            return MaxDistance;
        }

        private static bool IsUnderground(Vector3 Point)
        {
            return World.GetChunkAt(Point) != null && Point.Y < Physics.HeightAtPosition(Point);
        }

        private static bool IsBlocked(Vector3 Start, Vector3 End)
        {
            return Raycast(Start, End, out _);
        }

        /// <summary>First solid ground or structure between two points.</summary>
        public static bool Raycast(Vector3 Start, Vector3 End, out Vector3 Point)
        {
            var from = Start.Compatible();
            var to = End.Compatible();
            using var callback = new SolidRayCallback(ref from, ref to);
            BulletPhysics.Raycast(ref from, ref to, callback);
            Point = callback.HasHit ? callback.HitPointWorld.Compatible() : End;
            return callback.HasHit;
        }

        private static bool IsTarget(IPlayer Player, IEntity Entity)
        {
            return Entity != Player && Entity != Player.Companion?.Entity && Entity.Model != null &&
                   !Entity.Disposed && !Entity.IsDead && !Entity.IsStatic && !Entity.IsInvisible;
        }

        private static bool IsHostile(IPlayer Player, IEntity Entity)
        {
            if (Entity.IsFriendly) return false;
            var damage = Entity.SearchComponent<DamageComponent>();
            return damage != null && !damage.HasIgnoreFor(Player);
        }

        public static void GetHitbox(IEntity Entity, out Vector3 Center, out Vector3 Half)
        {
            var size = Entity.Size;
            /* Bodies turn around, so use the average width on both sides. */
            var width = (size.X + size.Z) * .25f;
            Half = new Vector3(width, size.Y * .5f, width);
            Center = Entity.Position + Vector3.UnitY * Half.Y;
        }

        /// <summary>
        ///     Distance along a ray to where it enters a box. A ray that starts inside doesn't count, which leaves
        ///     out the player's own mount.
        /// </summary>
        public static bool Intersects(Vector3 Start, Vector3 Direction, Vector3 Center, Vector3 Half,
            out float Distance)
        {
            Distance = 0;
            var near = float.MinValue;
            var far = float.MaxValue;
            var offset = Center - Start;
            for (var axis = 0; axis < 3; ++axis)
            {
                var (o, d, h) = axis switch
                {
                    0 => (offset.X, Direction.X, Half.X),
                    1 => (offset.Y, Direction.Y, Half.Y),
                    _ => (offset.Z, Direction.Z, Half.Z)
                };
                if (Math.Abs(d) < 1e-6f)
                {
                    if (Math.Abs(o) > h) return false;
                    continue;
                }

                var a = (o - h) / d;
                var b = (o + h) / d;
                near = Math.Max(near, Math.Min(a, b));
                far = Math.Min(far, Math.Max(a, b));
            }

            if (near > far || near <= 0) return false;
            Distance = near;
            return true;
        }

        /// <summary>
        ///     The velocity that makes something thrown at a given speed pass through the target, on the flatter of
        ///     the two possible arcs. Out of reach it throws as far as it can.
        /// </summary>
        public static Vector3 LaunchVelocity(Vector3 Origin, Vector3 Target, float Speed, float Gravity)
        {
            var offset = Target - Origin;
            var flat = new Vector3(offset.X, 0, offset.Z);
            var distance = flat.Length();
            if (offset.LengthSquared() < 1e-4f) return Vector3.Zero;
            if (Gravity <= 1e-3f || distance < 1e-2f) return Vector3.Normalize(offset) * Speed;
            var squared = Speed * Speed;
            var root = squared * squared - Gravity * (Gravity * distance * distance + 2f * offset.Y * squared);
            var tangent = (squared - (float)Math.Sqrt(Math.Max(0, root))) / (Gravity * distance);
            return Vector3.Normalize(flat / distance + Vector3.UnitY * tangent) * Speed;
        }

        private readonly struct AimTarget
        {
            public readonly Vector3 Point;
            public readonly IEntity Entity;
            public readonly bool Hostile;

            public AimTarget(Vector3 Point, IEntity Entity, bool Hostile)
            {
                this.Point = Point;
                this.Entity = Entity;
                this.Hostile = Hostile;
            }
        }

        private sealed class SolidRayCallback : ClosestRayResultCallback
        {
            public SolidRayCallback(ref BulletSharp.Math.Vector3 From, ref BulletSharp.Math.Vector3 To)
                : base(ref From, ref To)
            {
                CollisionFilterMask = (int)(CollisionFilterGroups.StaticFilter | BulletPhysics.TerrainFilter);
            }

            public override bool NeedsCollision(BroadphaseProxy Proxy)
            {
                /* Shots fly through invisible walls. */
                return base.NeedsCollision(Proxy) && Proxy.ClientObject is CollisionObject body &&
                       (body.CollisionFlags & CollisionFlags.NoContactResponse) == 0;
            }
        }
    }
}
