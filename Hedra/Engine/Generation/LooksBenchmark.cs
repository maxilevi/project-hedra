using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.EnvironmentSystem;
using Hedra.Engine.IO;
using Hedra.Engine.PhysicsSystem;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering;
using Hedra.EntitySystem;

namespace Hedra.Engine.Generation
{
    /// <summary>
    ///     HEDRA_LOOKS_TEST=folder: after the area loads, lines up groups of creatures and saves a screenshot of each
    ///     group and of the landscape, to compare how they look between versions.
    /// </summary>
    public static class LooksBenchmark
    {
        private const float SecondsPerShot = 2.5f;
        private const float Noon = 12000f;
        private const float Dusk = 18200f;
        private const float Night = 23000f;
        private static readonly string Folder = Environment.GetEnvironmentVariable("HEDRA_LOOKS_TEST");

        private const string Dying = "dying";

        private static readonly Shot[] Shots =
        {
            new Shot("oozes", Noon, 17f, "Ooze", "Ooze", "Ooze"),
            new Shot("animals", Noon, 17f, "Wolf", "Boar", "Sheep", "Fox"),
            new Shot("insects", Noon, 24f, "Spider", "GiantBeetle", "Crab", "Wasp"),
            new Shot("brutes", Noon, 26f, "Troll", "Gorilla", "Golem", "Ent"),
            new Shot("undead", Noon, 17f, "Skeleton", "Ghost", "Lich", "Werewolf"),
            new Shot(Dying, Noon, 17f, "Ooze", "Wolf", "Ghost"),
            new Shot("land", Noon, 0f),
            new Shot("land-dusk", Dusk, 0f),
            new Shot("night", Night, 17f, "Ooze", "Wolf", "Ghost")
        };

        private static readonly List<IEntity> Mobs = new List<IEntity>();
        private static readonly List<Vector3> Places = new List<Vector3>();
        private static Vector3 _center;
        private static float _time;
        private static int _index = -1;
        private static bool _saved;
        private static bool _done;
        public static bool Enabled => !string.IsNullOrEmpty(Folder);

        public static void Update()
        {
            if (_done) return;
            var player = LocalPlayer.Instance;
            player.Health = player.MaxHealth;
            if (_index < 0)
            {
                Directory.CreateDirectory(Folder);
                player.View.AllowClipping = true;
                player.View.MaxDistance = 100f;
                Next(player);
            }

            _time += Time.IndependentDeltaTime;
            var shot = Shots[_index];
            SkyManager.SetTime(shot.Time);
            for (var i = 0; i < Mobs.Count; ++i)
            {
                Mobs[i].Position = Places[i];
                /* A bit to the side of the camera. */
                Mobs[i].Model.TargetRotation = Mobs[i].Model.LocalRotation = new Vector3(0f, 205f, 0f);
                Mobs[i].Health = Mobs[i].MaxHealth;
                if (shot.Name == Dying && Mobs[i].Model is IDisposeAnimation dying)
                {
                    /* Hold them halfway through the death effect. */
                    dying.DisposeAnimation();
                    dying.DisposeTime = .8f;
                }
            }

            var isLandscape = Mobs.Count == 0;
            player.View.PositionDelegate = () => isLandscape ? _center + Vector3.UnitY * 14f : _center - Vector3.UnitY * 5f;
            player.View.TargetDistance = player.View.Distance = isLandscape ? 4f : shot.Distance;
            player.View.TargetYaw = player.View.Yaw = (float)Math.PI * .5f;
            player.View.TargetPitch = player.View.Pitch = isLandscape ? -.12f : -.22f;
            if (_time > SecondsPerShot * .8f && !_saved)
            {
                _saved = true;
                Log.WriteLine($"LOOKS_SHOT {shot.Name} {Recorder.SaveScreenshot(Folder.TrimEnd('/') + "/")}");
            }

            if (_time > SecondsPerShot) Next(player);
        }

        private static void Next(IPlayer Player)
        {
            foreach (var mob in Mobs) mob.Dispose();
            Mobs.Clear();
            Places.Clear();
            _time = 0;
            _saved = false;
            if (++_index >= Shots.Length)
            {
                _done = true;
                Program.GameWindow.Close();
                return;
            }

            /* In front of the camera, which looks along the Z axis, with the player out of the picture. */
            if (_center == Vector3.Zero) _center = FindFlatGround(Player.Position);
            var shot = Shots[_index];
            var spacing = shot.Distance * .42f;
            for (var i = 0; i < shot.Mobs.Length; ++i)
            {
                var place = _center + Vector3.UnitX * (i - (shot.Mobs.Length - 1) * .5f) * spacing;
                place.Y = Physics.HeightAtPosition(place);
                var mob = World.SpawnMob(shot.Mobs[i], place, 100 + i);
                if (mob == null) continue;
                mob.Position = place;
                Mobs.Add(mob);
                Places.Add(place);
            }
        }

        private static bool IsSunny(Vector3 Place)
        {
            var toSun = Vector3.Normalize(ShadowRenderer.LightPosition);
            for (var distance = 8f; distance < 240f; distance += 8f)
            {
                var point = Place + Vector3.UnitY * 3f + toSun * distance;
                if (Physics.HeightAtPosition(point) > point.Y) return false;
            }

            return true;
        }

        internal static Vector3 FindFlatGround(Vector3 Around)
        {
            var best = Around;
            var bestSlope = float.MaxValue;
            for (var x = -120; x <= 120; x += 12)
            for (var z = -120; z <= 120; z += 12)
            {
                var place = Around + new Vector3(x, 0f, z);
                place.Y = Physics.HeightAtPosition(place);
                var slope = 0f;
                /* The space for the creatures and the view towards them, which comes from behind the center. */
                for (var side = -20; side <= 20; side += 10)
                for (var ahead = -24; ahead <= 24; ahead += 8)
                    slope = Math.Max(slope, Math.Abs(
                        Physics.HeightAtPosition(place + new Vector3(side, 0f, ahead)) - place.Y));
                if (slope >= bestSlope || !IsSunny(place)) continue;
                bestSlope = slope;
                best = place;
            }

            return best;
        }

        private readonly struct Shot
        {
            public readonly string Name;
            public readonly float Time;
            public readonly float Distance;
            public readonly string[] Mobs;

            public Shot(string Name, float Time, float Distance, params string[] Mobs)
            {
                this.Name = Name;
                this.Time = Time;
                this.Distance = Distance;
                this.Mobs = Mobs;
            }
        }
    }
}
