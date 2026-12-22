using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Hedra.Components;
using Hedra.Core;
using Hedra.Engine.ClassSystem;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.IO;
using Hedra.Engine.ItemSystem;
using Hedra.Engine.PhysicsSystem;
using Hedra.Engine.Player;
using Hedra.EntitySystem;
using Hedra.Game;
using Hedra.Items;
using Hedra.WeaponSystem;

namespace Hedra.Engine.Generation
{
    /// <summary>
    ///     HEDRA_AIM_TEST=folder: after the area loads, points the crosshair at creatures and at the ground, shoots a
    ///     bow at them and logs how many shots landed there. Saves a screenshot while aiming to the folder.
    /// </summary>
    public static class AimBenchmark
    {
        private static readonly string Folder = Environment.GetEnvironmentVariable("HEDRA_AIM_TEST");
        private static readonly float[] Distances = { 12, 30, 60, 100, 140 };
        private static readonly List<string> Captured = new List<string>();
        private static IEntity _mob;
        private static int _index = -1;
        private static float _time;
        private static bool _fired;
        private static int _hits;
        private static bool _shot;
        private static int _framesAfterHit;
        private static int _framesAfterShot;
        private static Vector3 _aimed;
        private static Vector3 _mobPosition;
        private static bool _done;
        public static bool Enabled => !string.IsNullOrEmpty(Folder);

        /* Rounds: single shot, charged volley and ground shot for every distance; then beside the enemy with the
         * assist on and off. */
        private static int Rounds => Distances.Length * 3 + 2;

        public static void Update()
        {
            if (_done) return;
            var player = LocalPlayer.Instance;
            player.Health = player.MaxHealth;
            if (_index < 0)
            {
                player.Position = new Vector3(player.Position.X,
                    Physics.HeightAtPosition(player.Position.X, player.Position.Z), player.Position.Z);
                player.Class = ClassDesign.FromString("Archer");
                var bow = ItemPool.Grab("CommonWoodenBow");
                player.Inventory.SetRestrictions(PlayerInventory.WeaponHolder, new[] { "Bow" });
                player.Inventory.SetItem(PlayerInventory.WeaponHolder, bow);
                ((RangedWeapon)player.LeftWeapon).Miss += P =>
                    Log.WriteLine($"AIM_LAND round={_index} error={(P.Position - _aimed).Length():F2} distance={(_aimed - player.Position).Length():F0}");
                AimFeedback.Hit += _ => _hits++;
                AimFeedback.Shot += () => _shot = true;
                Directory.CreateDirectory(Folder);
                NextRound();
                return;
            }

            _time += Time.IndependentDeltaTime;
            var kind = _index / Distances.Length;
            var beside = kind == 3;
            var volley = kind == 1;
            var ground = kind == 2;
            GameSettings.AimAssist = beside && _index % Distances.Length == 0;
            if (_mob != null)
            {
                _mob.Position = _mobPosition;
                _mob.Health = _mob.MaxHealth;
            }

            var target = _mobPosition;
            if (!ground)
            {
                Aim.GetHitbox(_mob, out target, out var half);
                if (beside) target += player.View.Right * (half.X + .8f);
            }

            /* Each frame turns towards the target from wherever the camera is by now. */
            var offset = target - player.View.CameraEyePosition;
            player.View.TargetYaw = (float)Math.Atan2(offset.Z, offset.X);
            player.View.TargetPitch = offset.Y / new Vector2(offset.X, offset.Z).Length();
            player.LeftWeapon.Charging = volley && _time < 1.2f;
            player.LeftWeapon.ChargingIntensity = player.LeftWeapon.Charging ? Math.Min(1f, _time) : 0f;
            if (player.LeftWeapon.Charging) player.LeftWeapon.InAttackStance = true;
            Capture(volley && _index == Distances.Length + 1 && _time > 1.1f, "charging");
            /* A few frames later, once the crosshair had the chance to draw it. */
            Capture(_index == 2 && _fired && _hits > 0 && ++_framesAfterHit > 5, "hit");
            Capture(_index == 4 && _shot && ++_framesAfterShot > 12, "flight");
            Capture(ground && _time > 3f && _index == Distances.Length * 2, "landed");

            if (_time > 1.2f && !_fired)
            {
                _fired = true;
                _hits = 0;
                _aimed = Aim.PointFor(player);
                Log.WriteLine($"AIM_ROUND {_index} enemy={Aim.EnemyFor(player)?.Name ?? "none"} assist={GameSettings.AimAssist} aimed_off_target={(_aimed - target).Length():F2}");
                if (volley) player.LeftWeapon.Attack2(player, new AttackOptions { Charge = 1f });
                else player.LeftWeapon.Attack1(player);
            }

            if (_time < 3.2f) return;
            Log.WriteLine($"AIM_RESULT kind={(beside ? "beside" : volley ? "volley" : ground ? "ground" : "single")} distance={(target - player.Position).Length():F0} hits={_hits}");
            NextRound();
        }

        private static void Capture(bool Condition, string Name)
        {
            if (!Condition || Captured.Contains(Name)) return;
            Captured.Add(Name);
            Log.WriteLine($"AIM_SCREENSHOT {Name} {Recorder.SaveScreenshot(Folder.TrimEnd('/') + "/")}");
        }

        private static void NextRound()
        {
            _mob?.Dispose();
            _mob = null;
            _time = 0;
            _fired = false;
            _shot = false;
            if (++_index >= Rounds)
            {
                _done = true;
                Log.WriteLine("AIM_DONE");
                Program.GameWindow.Close();
                return;
            }

            var player = LocalPlayer.Instance;
            var kind = _index / Distances.Length;
            var distance = kind == 3 ? 60 : Distances[_index % Distances.Length];
            _mobPosition = FindVisibleSpot(player, distance);
            if (kind == 2) return;
            _mob = World.SpawnMob(MobType.Boar, _mobPosition, new Random(1));
            _mob.Position = _mobPosition;
            /* Leave out the random misses of the damage system. */
            _mob.SearchComponent<DamageComponent>().MissChance = 0f;
        }

        /* Somewhere on the ground at this distance that the player can see. */
        private static Vector3 FindVisibleSpot(IPlayer Player, float Distance)
        {
            var eye = Player.Position + Vector3.UnitY * 10f;
            var spot = Vector3.Zero;
            for (var i = 0; i < 72; ++i)
            {
                var angle = i * Math.PI / 36;
                spot = Player.Position + new Vector3((float)Math.Cos(angle), 0, (float)Math.Sin(angle)) * Distance;
                spot.Y = Physics.HeightAtPosition(spot);
                var clear = true;
                for (var t = .1f; t < .95f && clear; t += .05f)
                {
                    var point = Vector3.Lerp(eye, spot + Vector3.UnitY * 3f, t);
                    clear = point.Y > Physics.HeightAtPosition(point) + 2f;
                }

                if (clear && !Aim.Raycast(eye, spot + Vector3.UnitY * 3f, out _)) return spot;
            }

            Log.WriteLine($"AIM_WARNING no clear view at {Distance}");
            return spot;
        }
    }
}
