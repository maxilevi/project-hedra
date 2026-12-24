using System.Numerics;
using Hedra.Engine.Player;
using Hedra.EntitySystem;
using Hedra.Numerics;
using Hedra.Rendering;
using Hedra.Sound;
using Hedra.WorldObjects;

namespace Hedra.WeaponSystem
{
    public delegate void OnProjectileEvent(Projectile Arrow);

    public abstract class RangedWeapon : Weapon
    {
        protected RangedWeapon(VertexData MeshData) : base(MeshData)
        {
        }

        public override bool IsMelee => false;
        public override float FullChargeTime => 1.2f;
        /* While true the camera looks over the shoulder. */
        public virtual bool IsAiming => false;
        protected override bool ShouldPlaySound => false;
        protected override bool ContinousAttack => true;
        protected abstract SoundType Sound { get; }
        public event OnProjectileEvent BowModifiers;
        public event OnProjectileEvent Hit;
        public event OnProjectileEvent Miss;


        protected override void OnPrimaryAttackEvent(AttackEventType Type, AttackOptions Options)
        {
            if (Type != AttackEventType.Mid) return;
            var player = Owner as IPlayer;
            Shoot(Owner.Orientation, player != null ? Aim.PointFor(player) : null, Options,
                player?.Companion?.Entity);
            Recoil(.6f);
            SoundPlayer.PlaySound(Sound, Owner.Position, false, 1f + Utils.Rng.NextFloat() * .2f - .1f);
        }

        /* Players shoot at the point under their crosshair, everyone else in a direction. */
        protected abstract Projectile Shoot(Vector3 Direction, Vector3? Target, AttackOptions Options,
            params IEntity[] ToIgnore);

        protected void Recoil(float Strength)
        {
            if (Owner is not LocalPlayer player) return;
            player.View.Kick(Strength);
            AimFeedback.ReportShot();
        }

        protected void AddModifiers(Projectile ArrowProj)
        {
            BowModifiers?.Invoke(ArrowProj);
            /* This is because some arrows can penetrate through enemies */
            var gotHit = false;
            ArrowProj.LandEventHandler += (S, _) =>
            {
                Miss?.Invoke(ArrowProj);
                if (!gotHit)
                    Owner.ProcessHit(false);
            };
            ArrowProj.HitEventHandler += (S, V) =>
            {
                Hit?.Invoke(ArrowProj);
                Owner.ProcessHit(gotHit = true);
            };
        }
    }
}