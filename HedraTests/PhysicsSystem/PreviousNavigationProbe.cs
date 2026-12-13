using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Hedra.Core;
using Hedra.Engine;
using BulletSharp;
using BulletSharp.Math;
using Hedra.Engine.Bullet;
using Hedra.Engine.IO;
using Hedra.Numerics;
using Vector3 = System.Numerics.Vector3;
namespace HedraTests.PhysicsSystem
{
    // Frozen pre-change CollidesWithOffset, with an independent old callback.
    internal sealed class PreviousNavigationProbe : IDisposable
    {
        private readonly PhysicsComponent _owner;
        private readonly RigidBody _body, _sensor;
        private readonly AllHitsRayResultCallback _rayResult;
        public PreviousNavigationProbe(PhysicsComponent Owner)
        {
            _owner=Owner;
            _body=(RigidBody)typeof(PhysicsComponent).GetField("_body",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(Owner);
            _sensor=(RigidBody)typeof(PhysicsComponent).GetField("_sensor",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(Owner);
            _rayResult=new AllHitsRayResultCallback(BulletSharp.Math.Vector3.Zero,BulletSharp.Math.Vector3.Zero);
        }
        public bool CollidesWithOffset(Vector3 Offset)
        {
            bool DoRaycast(Vector3 From)
            {
                BulletPhysics.ResetCallback(_rayResult);
                /*
                 * We don't include the terrain in the raycast hit
                 * But we include the sensors so we get more accuracy on where the other characters are
                 */
                _rayResult.CollisionFilterMask = (int)(CollisionFilterGroups.StaticFilter |
                                                       CollisionFilterGroups.CharacterFilter |
                                                       CollisionFilterGroups.SensorTrigger);
                var from = From.Compatible() - BulletSharp.Math.Vector3.UnitY * 4;
                var to = from + BulletSharp.Math.Vector3.UnitY * 4;
                _rayResult.RayFromWorld = from;
                _rayResult.RayToWorld = to;
                BulletPhysics.Raycast(ref from, ref to, _rayResult);
                return _rayResult.CollisionObjects.Count(
                    C => !ReferenceEquals(C, _sensor) && !ReferenceEquals(C, _body)) > 0;
            }

            _body.CollisionShape.GetAabb(Matrix.Identity, out var aabbMin, out var aabbMax);
            var position = Offset + _owner.RigidbodyPosition;
            var aabbMinXz = aabbMin.Compatible().Xz().ToVector3();
            var aabbMaxXz = aabbMax.Compatible().Xz().ToVector3();
            return DoRaycast(aabbMinXz * .5f + position)
                   || DoRaycast(new Vector3(aabbMinXz.X, 0, aabbMaxXz.Z) * .5f + position)
                   || DoRaycast(new Vector3(aabbMaxXz.X, 0, aabbMinXz.Z) * .5f + position)
                   || DoRaycast(aabbMaxXz * .5f + position)
                   || DoRaycast(position)
                   || DoRaycast(aabbMinXz + position)
                   || DoRaycast(new Vector3(aabbMinXz.X, 0, aabbMaxXz.Z) + position)
                   || DoRaycast(new Vector3(aabbMaxXz.X, 0, aabbMinXz.Z) + position)
                   || DoRaycast(aabbMaxXz + position);
        }
        public void Dispose()=>_rayResult.Dispose();
    }
}
