/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 10/01/2017
 * Time: 11:35 p.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using System;
using System.Collections.Generic;
using System.Numerics;
using BulletSharp;
using Hedra.Core;
using Hedra.Engine.Bullet;
using Hedra.Engine.Management;
using Hedra.Engine.PhysicsSystem;
using Hedra.Engine.WorldBuilding;
using Hedra.EntitySystem;
using Hedra.WeaponSystem;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering.Particles;
using Hedra.Numerics;
using Hedra.Rendering;
using Hedra.Sound;

namespace Hedra.WorldObjects
{
    /// <summary>
    ///     Description of Projectile.
    /// </summary>
    public delegate void OnProjectileHitEvent(Projectile Sender, IEntity Hit);

    public delegate void OnProjectileLandEvent(Projectile Sender, LandType Type);

    public delegate void OnProjectileMoveEvent(Projectile Sender);

    public class Projectile : IDisposable, IWorldObject
    {
        private readonly HashSet<IEntity> _alreadyCollidedList;
        private readonly RigidBody _body;

        private readonly IEntity _parent;
        private bool _firstTime;
        private bool _landed;
        private bool _bodyRemoved;
        private TrailRenderer _trail;


        public Projectile(IEntity Parent, Vector3 Origin, VertexData MeshData)
        {
            Mesh = ObjectMesh.FromVertexData(MeshData);
            Mesh.Position = Origin;
            _parent = Parent;
            _alreadyCollidedList = new HashSet<IEntity>();

            var dimensions = GetCollisionBox(MeshData);
            using (var bodyInfo =
                new RigidBodyConstructionInfo(1, new DefaultMotionState(), BulletPhysics.ShapeFrom(dimensions)))
            {
                _body = new RigidBody(bodyInfo);
                _body.CollisionFlags |= CollisionFlags.NoContactResponse;
                _body.Translate(Mesh.Position.Compatible());
                _body.ActivationState = ActivationState.DisableDeactivation;
            }

            BulletPhysics.Add(_body, new PhysicsObjectInformation
            {
                Group = CollisionFilterGroups.DefaultFilter,
                Mask = CollisionFilterGroups.AllFilter,
                Name = $"Projectile from '{_parent.Name}'"
            });
            BulletPhysics.OnCollision += OnCollision;
            UpdateManager.Add(this);
        }

        public bool DisposeOnHit { get; set; } = true;
        public Vector3 Propulsion { get; set; }
        public Vector3 Direction { get; set; }
        public float Lifetime { get; set; } = 10f;
        public ObjectMesh Mesh { get; }
        public bool Collide { get; set; } = true;
        protected bool HandleLifecycle { get; set; } = true;
        public bool Disposed { get; private set; }
        public bool UsePhysics { get; set; } = true;
        public float Speed { get; set; } = 1;
        public float Falloff { get; set; } = 1f;
        public IEntity[] IgnoreEntities { get; set; }
        public bool CollideWithWater { get; set; }
        public bool PlaySound { get; set; } = true;
        public bool ShowParticlesOnDestroy { get; set; } = true;
        public bool ManuallyDispose { get; set; } = false;
        public Vector3 Delta { get; private set; }

        /* When set, the projectile is thrown so that its arc passes exactly through this point. */
        public Vector3? Target { get; set; }
        public float LaunchSpeed { get; set; } = 100f;
        public float GravityScale { get; set; } = 1f;
        /* Extra size of creatures against this projectile. */
        public float HitMargin { get; set; }
        /* How long it stays stuck in whatever it hit, other than creatures. */
        public float StickSeconds { get; set; }

        public Vector3 Rotation
        {
            get => Mesh.LocalRotation;
            set => Mesh.LocalRotation = value;
        }

        public virtual void Dispose()
        {
            if (Disposed) return;
            Disposed = true;
            Mesh.Dispose();
            _trail?.Dispose();
            RemoveBody();
            UpdateManager.Remove(this);
            OnDispose?.Invoke();
        }

        public virtual void Update()
        {
            if (Disposed) return;

            Lifetime -= Time.DeltaTime;
            _trail?.Update();
            if (_bodyRemoved)
            {
                if (Lifetime < 0) Dispose();
                return;
            }

            if (!_firstTime)
            {
                if (UsePhysics && Target.HasValue)
                    LaunchAtTarget();
                else if (UsePhysics)
                    _body.ApplyCentralImpulse(Propulsion.Compatible() * 50f + Vector3.UnitY.Compatible() *
                        (12.5f + (Utils.Rng.NextFloat() * 8f - 4f) * Falloff));
                else if (Direction == Vector3.Zero) Direction = Propulsion.NormalizedFast();
                _firstTime = true;
            }

            if (!UsePhysics) _body.LinearVelocity = Direction.Compatible() * 100f * Speed;
            if (_landed) _body.LinearVelocity = BulletSharp.Math.Vector3.Zero;

            var lastPosition = Mesh.Position;
            if (!_landed)
                Mesh.Position = _body.WorldTransform.Origin.Compatible();
            Delta = Mesh.Position - lastPosition;
            if (Delta.LengthSquared() > 0.05f) Mesh.LocalRotation = Physics.DirectionToEuler(Delta.NormalizedFast());

            if (Target.HasValue && !_landed && Collide) SweepCollisions(lastPosition, Mesh.Position);
            if (Disposed || _bodyRemoved) return;
            HandleMovement();
        }

        public void AddTrail(Vector4 Color)
        {
            _trail = new TrailRenderer(() => Mesh.Position, Color)
            {
                UpdateRate = 1,
                Thickness = .6f,
                MaxLifetime = 1.4f,
                Emit = true
            };
        }

        private void RemoveBody()
        {
            if (_bodyRemoved) return;
            _bodyRemoved = true;
            BulletPhysics.OnCollision -= OnCollision;
            BulletPhysics.RemoveAndDispose(_body);
        }

        private void LaunchAtTarget()
        {
            /* A steadier shot falls less. */
            var gravity = BulletPhysics.Gravity * GravityScale * Falloff;
            /* Without this flag the simulation brings the default gravity back whenever it adds the body again. */
            _body.Flags |= RigidBodyFlags.DisableWorldGravity;
            _body.Gravity = (-Vector3.UnitY * gravity).Compatible();
            _body.LinearVelocity =
                Aim.LaunchVelocity(Mesh.Position, Target.Value, LaunchSpeed * Speed, gravity).Compatible();
        }

        /* Fast shots move further than their own length every step, so check everything along the way. */
        private void SweepCollisions(Vector3 From, Vector3 To)
        {
            var length = (To - From).Length();
            if (length < .01f) return;
            var direction = (To - From) / length;
            var reach = length;
            var solid = Aim.Raycast(From, To, out var point);
            if (solid) reach = (point - From).Length();

            var entities = World.InRadius<IEntity>(To, 48f + length);
            while (true)
            {
                IEntity closest = null;
                var closestDistance = reach;
                for (var i = 0; i < entities.Length; ++i)
                {
                    var entity = entities[i];
                    if (entity.Model == null || entity.IsDead || entity.IsStatic || !CanHit(entity)) continue;
                    Aim.GetHitbox(entity, out var center, out var half);
                    if (!Aim.Intersects(From, direction, center, half + new Vector3(HitMargin), out var distance) ||
                        distance > closestDistance) continue;
                    closest = entity;
                    closestDistance = distance;
                }

                if (closest == null) break;
                HitEntity(closest);
                if (Disposed) return;
            }

            if (!solid) return;
            Mesh.Position = point;
            InvokeLand(LandType.Ground);
        }

        public Vector3 Position
        {
            get => Mesh.Position;
            set => Mesh.Position = value;
        }

        public event OnDisposedEvent OnDispose;
        public event OnProjectileHitEvent HitEventHandler;
        public event OnProjectileMoveEvent MoveEventHandler;
        public event OnProjectileLandEvent LandEventHandler;

        protected virtual Box GetCollisionBox(VertexData MeshData)
        {
            return Physics.BuildBroadphaseBox(MeshData);
        }

        private void HandleMovement()
        {
            if (_landed) return;
            if (HandleLifecycle)
            {
                if (Collide) ProcessWaterCollision();

                if (Lifetime < 0 && !ManuallyDispose) Dispose();
            }

            MoveEventHandler?.Invoke(this);
        }

        private void ProcessWaterCollision()
        {
            if (CollideWithWater && Mesh.Position.Y <= Physics.WaterHeight(Mesh.Position)) InvokeLand(LandType.Water);
        }

        private void OnCollision(CollisionObject Object0, CollisionObject Object1)
        {
            if (Disposed || _landed || !Collide || !ReferenceEquals(Object0, _body) && !ReferenceEquals(Object1, _body)) return;
            var other = ReferenceEquals(Object0, _body) ? Object1 : Object0;
            var objectInformation = (PhysicsObjectInformation)other.UserObject;
            /* Ignore collision on deactivated colliders */
            if ((other.CollisionFlags & CollisionFlags.NoContactResponse) == CollisionFlags.NoContactResponse &&
                objectInformation.DisableCollisionIfNoContactResponse) return;
            if (!objectInformation.IsEntity)
            {
                var type = objectInformation.IsLand
                    ? LandType.Ground
                    : LandType.Structure;
                InvokeLand(type);
            }
            else if (objectInformation.Entity.Model != null && !objectInformation.Entity.Disposed)
            {
                var entity = objectInformation.Entity;
                if (CanHit(entity)) HitEntity(entity);
            }
        }

        private bool CanHit(IEntity Entity)
        {
            return !Entity.Disposed && _parent != Entity && !_alreadyCollidedList.Contains(Entity) &&
                   (IgnoreEntities == null || Array.IndexOf(IgnoreEntities, Entity) == -1);
        }

        private void HitEntity(IEntity Entity)
        {
            _alreadyCollidedList.Add(Entity);
            var health = Entity.Health;
            HitEventHandler?.Invoke(this, Entity);
            var damage = health - Entity.Health;
            if (damage > 0 && _parent is LocalPlayer player)
            {
                AimFeedback.ReportHit(damage, player.BaseDamageEquation, Entity.IsDead);
                if (Target.HasValue) EmitImpact();
            }

            if (DisposeOnHit) Dispose();
        }

        private void EmitImpact()
        {
            World.Particles.Color = new Vector4(1f, .92f, .7f, 1f);
            World.Particles.ParticleLifetime = .4f;
            World.Particles.GravityEffect = .2f;
            World.Particles.Scale = Vector3.One * .35f;
            World.Particles.Position = Mesh.Position;
            World.Particles.PositionErrorMargin = Vector3.One * .6f;
            for (var i = 0; i < 12; i++)
            {
                /* Sprays back towards the shooter. */
                World.Particles.Direction = (new Vector3(Utils.Rng.NextFloat(), Utils.Rng.NextFloat(),
                    Utils.Rng.NextFloat()) - Vector3.One * .5f - Delta.NormalizedFast() * .4f) * .5f;
                World.Particles.Emit();
            }
        }

        private void InvokeLand(LandType Type)
        {
            if (PlaySound) SoundPlayer.PlaySound(SoundType.HitGround, Mesh.Position);
            if (ShowParticlesOnDestroy)
            {
                World.Particles.Color = new Vector4(1, 1, 1, 1);
                World.Particles.ParticleLifetime = 0.75f;
                World.Particles.GravityEffect = .0f;
                World.Particles.Scale = new Vector3(.75f, .75f, .75f);
                World.Particles.Position = Mesh.Position;
                World.Particles.PositionErrorMargin = Vector3.One * 1.5f;
                for (var i = 0; i < 10; i++)
                {
                    World.Particles.Direction =
                        new Vector3(Utils.Rng.NextFloat(), Utils.Rng.NextFloat(), Utils.Rng.NextFloat()) * .15f;
                    World.Particles.Emit();
                }
            }

            LandEventHandler?.Invoke(this, Type);

            _landed = true;
            if (StickSeconds > 0 && Type != LandType.Water && !Disposed)
            {
                Lifetime = StickSeconds;
                if (_trail != null) _trail.Emit = false;
                RemoveBody();
                return;
            }

            if (!ManuallyDispose) Dispose();
        }
    }
}