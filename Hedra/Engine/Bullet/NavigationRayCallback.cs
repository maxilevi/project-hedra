using BulletSharp;

namespace Hedra.Engine.Bullet
{
    // Navigation needs only the existence of a foreign blocker, not hit arrays.
    internal sealed class NavigationRayCallback : RayResultCallback
    {
        private readonly CollisionObject _body, _sensor;
        internal NavigationRayCallback(CollisionObject Body, CollisionObject Sensor)
        {
            _body = Body;
            _sensor = Sensor;
            CollisionFilterGroup = (int)CollisionFilterGroups.DefaultFilter;
            CollisionFilterMask = (int)(CollisionFilterGroups.StaticFilter | CollisionFilterGroups.CharacterFilter |
                                        CollisionFilterGroups.SensorTrigger);
        }

        internal bool Found { get; private set; }
        internal void Reset()
        {
            Found = false;
            ClosestHitFraction = 1;
        }

        public override bool NeedsCollision(BroadphaseProxy Proxy)
        {
            if (!base.NeedsCollision(Proxy)) return false;
            var candidate = Proxy.ClientObject;
            return !ReferenceEquals(candidate, _body) && !ReferenceEquals(candidate, _sensor);
        }

        public override float AddSingleResult(ref LocalRayResult Result, bool NormalInWorldSpace)
        {
            Found = true;
            // Bullet stops traversing once the closest fraction reaches zero.
            ClosestHitFraction = 0;
            return 0;
        }
    }
}
