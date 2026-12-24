using System.Globalization;
using System.Numerics;
using Hedra.Components.Effects;
using Hedra.Core;
using Hedra.Engine.Management;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering.Animation;
using Hedra.EntitySystem;
using Hedra.Localization;
using Hedra.Numerics;
using Hedra.Rendering;
using Hedra.WeaponSystem;
using Hedra.Sound;
using Hedra.WorldObjects;

namespace Hedra.Engine.SkillSystem.Rogue.Ninja
{
    public sealed class FanOfKnives : SingleAnimationSkill<IPlayer>
    {
        private static readonly VertexData KnifeModel =
            AssetManager.PLYLoader("Assets/Items/Ammo/Kunai.ply", Vector3.One);

        public FanOfKnives()
        {
            SkillAnimation.RegisterOnProgressEvent(.25f, Animation => { ThrowAll(); });
        }

        public override uint IconId { get; } = Graphics2D.LoadFromAssets("Assets/Skills/FanOfKnives.png");

        protected override Animation SkillAnimation { get; } =
            AnimationLoader.LoadAnimation("Assets/Chr/RogueKnifeThrow.dae");

        protected override bool EquipWeapons => false;
        protected override float AnimationSpeed => 1.25f;

        protected override int MaxLevel => 15;
        private float Damage => 12 + Level * 1.5f;
        private float BleedChance => .1f + .2f * (Level / (float)MaxLevel);
        public override float ManaCost => 15;
        public override float MaxCooldown => 12;
        public override string Description => Translations.Get("fan_of_knives_desc");
        public override string DisplayName => Translations.Get("fan_of_knives_skill");

        public override string[] Attributes => new[]
        {
            Translations.Get("fan_of_knives_damage_change", Damage.ToString("0.0", CultureInfo.InvariantCulture)),
            Translations.Get("fan_of_knives_bleed_change", (int)(BleedChance * 100))
        };

        private void ThrowAll()
        {
            Throw(-14f);
            TaskScheduler.After(.15f, () => Throw(0f));
            TaskScheduler.After(.25f, () => Throw(14f));
        }

        private void Throw(float Degrees)
        {
            var weaponData = KnifeModel.Clone().Scale(Vector3.One * 1.35f).RotateX(90);
            var startingLocation = User.Model.LeftWeaponPosition;

            var weaponProj = new Projectile(User, startingLocation, weaponData)
            {
                Target = startingLocation + Vector3.Transform(Aim.PointFor(User) - startingLocation,
                    Matrix4x4.CreateRotationY(Degrees * Mathf.Radian)),
                LaunchSpeed = 160f,
                GravityScale = .5f,
                HitMargin = Aim.HitMargin,
                Lifetime = 5f
            };
            weaponProj.HitEventHandler += delegate(Projectile Sender, IEntity Hit)
            {
                Hit.Damage(Damage, User, out var exp);
                User.XP += exp;
                if (Utils.Rng.NextFloat() < BleedChance && Hit.SearchComponent<BleedingComponent>() == null)
                    Hit.AddComponent(new BleedingComponent(Hit, User, 5f, Damage * .15f));
            };
            SoundPlayer.PlaySound(SoundType.BowSound, User.Position, false, 1f + Utils.Rng.NextFloat() * .2f - .1f);
            World.AddWorldObject(weaponProj);
        }
    }
}