using System;
using BulletSharp;

namespace Hedra.Engine.Bullet
{
    internal readonly struct CollisionPair : IEquatable<CollisionPair>
    {
        internal readonly CollisionObject One, Two;
        internal CollisionPair(CollisionObject One, CollisionObject Two) { this.One = One; this.Two = Two; }

        // Retain Tuple's ordered, virtual object equality and two-item hash.
        public bool Equals(CollisionPair Other) => object.Equals(One, Other.One) && object.Equals(Two, Other.Two);
        public override bool Equals(object Other) => Other is CollisionPair pair && Equals(pair);
        public override int GetHashCode()
        {
            var first = One?.GetHashCode() ?? 0;
            return unchecked(((first << 5) + first) ^ (Two?.GetHashCode() ?? 0));
        }
    }
}
