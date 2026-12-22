using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Hedra.Core;
using Hedra.Engine.Game;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Animation;
using Hedra.Engine.Rendering.Animation.ColladaParser;
using Hedra.Game;
using NUnit.Framework;
using ClipLoader = Hedra.Engine.Rendering.Animation.AnimationLoader;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class PoseTransitionTest
    {
        private IGameProvider _game;
        private IAssetProvider _assets;
        private IAnimationProvider _clips;
        private bool _paused;
        private float _delta;

        [SetUp]
        public void Setup()
        {
            Time.RegisterThread();
            _delta = Time.IndependentDeltaTime;
            _paused = GameSettings.Paused;
            _game = GameManager.Provider;
            _assets = AssetManager.Provider;
            _clips = ClipLoader.Provider;
            ClipLoader.Provider = new AnimationProvider(); // Other fixtures leave one that returns empty clips.
            GameManager.Provider = new SimpleGameProviderMock();
            AssetManager.Provider = new CompressedAssetProvider();
            GameSettings.Paused = false;
        }

        [TearDown]
        public void Cleanup()
        {
            GameManager.Provider = _game;
            AssetManager.Provider = _assets;
            ClipLoader.Provider = _clips;
            GameSettings.Paused = _paused;
            Time.Set(_delta, false);
        }

        private static string Folder()
        {
            var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "Hedra/Hedra.csproj"))) root = root.Parent;
            return Path.Combine(root!.FullName, "project-hedra-assets", "Animations");
        }

        private static Animation Clip(string Name, bool Loop, float Speed = 1)
        {
            var clip = ClipLoader.LoadAnimation(Path.Combine(Folder(), Name + ".dae"));
            clip.Loop = Loop;
            clip.Speed = Speed;
            return clip;
        }

        private static Joint[] Warrior()
        {
            var data = ColladaLoader.LoadColladaModel(File.ReadAllText(Path.Combine(Folder(), "WarriorIdle.dae")),
                new LoadOptions { LoadAllJoints = true });
            var create = (Func<JointData, Joint>)typeof(AnimationModelLoader)
                .GetMethod("CreateJoints", BindingFlags.NonPublic | BindingFlags.Static)!
                .CreateDelegate(typeof(Func<JointData, Joint>));
            var root = create(data.Joints.HeadJoint);
            root.CalculateInverseBindTransform(Matrix4x4.Identity);
            var joints = new List<Joint>();
            void Visit(Joint Node)
            {
                joints.Add(Node);
                foreach (var child in Node.Children) Visit(child);
            }
            Visit(root);
            return joints.ToArray();
        }

        private static Matrix4x4[] Pose(Joint[] Joints)
        {
            return Joints.Select(J => J.AnimatedTransform).ToArray();
        }

        /* The most any of the joint's axes turned. Works for the scaled and mirrored rigs some models have. */
        private static float Degrees(Matrix4x4 A, Matrix4x4 B)
        {
            float Turned(Vector3 Axis)
            {
                var a = Vector3.Normalize(Vector3.TransformNormal(Axis, A));
                var b = Vector3.Normalize(Vector3.TransformNormal(Axis, B));
                return MathF.Atan2(Vector3.Cross(a, b).Length(), Vector3.Dot(a, b)) * 180 / MathF.PI;
            }
            return Math.Max(Turned(Vector3.UnitX), Math.Max(Turned(Vector3.UnitY), Turned(Vector3.UnitZ)));
        }

        private static float Biggest(Matrix4x4[] A, Matrix4x4[] B)
        {
            return A.Zip(B, Degrees).Max();
        }

        /* Moves slowly, so whatever happens around a switch comes from the switch. */
        private static Animation Slow(Joint[] Rig, float Angle)
        {
            KeyFrame Key(float At) => new KeyFrame(At, Rig.ToDictionary(J => J.Name,
                _ => new JointTransform(Vector3.One, Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, Angle)))
                .Append(new KeyValuePair<JointName, JointTransform>(Animator.ArmatureJointName, JointTransform.Default))
                .ToDictionary(P => P.Key, P => P.Value));
            return new Animation(1, new[] { Key(0), Key(1) });
        }

        [Test]
        public void SwitchingStartsFromThePoseOnScreenAndSettlesOnTheNewOne()
        {
            var rig = AnimationPerformanceTest.CreateRig(1);
            var animator = new Animator(rig[0]);
            Time.Set(1f / 60, false);
            animator.PlayAnimation(Slow(rig, 0));
            animator.Update();
            var before = Pose(rig);

            animator.PlayAnimation(Slow(rig, 1.5f));
            animator.Update();
            Assert.Less(Biggest(before, Pose(rig)), 5f);
            Assert.Greater(Biggest(before, Pose(rig)), 0f);

            var previous = 0f;
            for (var i = 0; i < 60; i++)
            {
                animator.Update();
                var turned = Biggest(before, Pose(rig));
                Assert.GreaterOrEqual(turned, previous - .05f, "The transition should not swing back");
                previous = turned;
            }
            Assert.AreEqual(1.5f * 180 / MathF.PI, previous, .5f);
        }

        [Test]
        public void TransitionsLookTheSameAtAnyFrameRate()
        {
            float After(int Fps)
            {
                var rig = AnimationPerformanceTest.CreateRig(1);
                var animator = new Animator(rig[0]);
                Time.Set(1f / Fps, false);
                animator.PlayAnimation(Slow(rig, 0));
                animator.Update();
                var before = Pose(rig);
                animator.PlayAnimation(Slow(rig, 1.5f));
                for (var i = 0; i < Fps / 10; i++) animator.Update();
                return Biggest(before, Pose(rig));
            }
            Assert.AreEqual(After(30), After(120), .5f);
        }

        [Test]
        public void HeldPosesStayUntilTheyAreReset()
        {
            var rig = Warrior();
            var animator = new Animator(rig[0]);
            Time.Set(1f / 30, false);
            var stance = Clip("WarriorSmash-Stance", true);
            animator.PlayAnimation(Clip("WarriorIdle", true));
            animator.BlendAnimation(stance);
            for (var i = 0; i < 200; i++) animator.Update();
            Assert.AreSame(stance, animator.BlendingAnimation);
            animator.ResetBlending();
            Assert.IsNull(animator.BlendingAnimation);
        }

        [Test]
        public void TheWalkGoesOnFromTheSameStepAfterASkillResetsTheModel()
        {
            var rig = Warrior();
            var animator = new Animator(rig[0]);
            var walk = Clip("WarriorWalk", true);
            Time.Set(.1f, false);
            animator.PlayAnimation(walk);
            for (var i = 0; i < 4; i++) animator.Update();
            var step = animator.AnimationTime;
            animator.Reset();
            animator.PlayAnimation(walk);
            Assert.AreEqual(step, animator.AnimationTime);
            animator.PlayAnimation(walk);
            Assert.AreEqual(0, animator.AnimationTime);
        }

        [Test]
        public void AttacksTakeTheWholeUpperBodyAndLeaveUnusedLegsToTheWalk()
        {
            var walking = Warrior();
            var attacking = Warrior();
            var walk = new Animator(walking[0]);
            var attack = new Animator(attacking[0]);
            Time.Set(1f / 60, false);
            walk.PlayAnimation(Clip("WarriorWalk", true));
            attack.PlayAnimation(Clip("WarriorWalk", true));
            attack.BlendAnimation(Clip("ArcherShootStance", true));
            for (var i = 0; i < 90; i++)
            {
                walk.Update();
                attack.Update();
            }
            var a = Pose(walking);
            var b = Pose(attacking);
            for (var i = 0; i < walking.Length; i++)
            {
                var name = walking[i].Name.Name;
                if (name.StartsWith("Leg") || name.StartsWith("Calf") || name.StartsWith("Foot"))
                    Assert.Less(Degrees(a[i], b[i]), .5f, name);
                if (name.StartsWith("Arm") || name.StartsWith("Hand"))
                    Assert.Greater(Degrees(a[i], b[i]), 5f, name);
            }
        }

        /* Idle, slash, back to the stance, idle. A snap is a sudden change in how fast a joint turns. */
        [TestCase("WarriorSlash-Left", 1.4f)]
        [TestCase("WarriorSlash-Right", 1.4f)]
        [TestCase("ArcherShoot", .85f)]
        [TestCase("MageStaff-PrimaryAttack", 1.1f)]
        public void ActionsSnapLessThanWithThePreviousAnimator(string Attack, float Speed)
        {
            const int fps = 60;
            Time.Set(1f / fps, false);
            float Worst(Action<Animation> Play, Action<Animation> Blend, Action Stop, Action Update, Joint[] Rig)
            {
                var worst = 0f;
                Matrix4x4[] last = null, before = null;
                void Run(int Frames, bool Measure)
                {
                    for (var i = 0; i < Frames; i++)
                    {
                        Update();
                        var now = Pose(Rig);
                        if (Measure && before != null && i < 3)
                            for (var j = 0; j < now.Length; j++)
                                worst = Math.Max(worst, Math.Abs(Degrees(last[j], now[j]) - Degrees(before[j], last[j])));
                        before = last;
                        last = now;
                    }
                }
                var stance = Clip("WarriorSmash-Stance", true);
                var attack = Clip(Attack, false, Speed);
                Play(Clip("WarriorIdle", true));
                Run(60, false);
                Blend(attack);
                Run((int)MathF.Ceiling(attack.Length / Speed * fps) + 1, true);
                Blend(stance);
                Run(40, true);
                Stop();
                Run(40, true);
                return worst;
            }
            var oldRig = Warrior();
            var newRig = Warrior();
            var previous = new PreviousActorAnimator(oldRig[0]);
            var current = new Animator(newRig[0]);
            var old = Worst(previous.PlayAnimation, previous.BlendAnimation, previous.ResetBlending, () => previous.Update(), oldRig);
            var now = Worst(current.PlayAnimation, current.BlendAnimation, current.ResetBlending, () => current.Update(), newRig);
            TestContext.Progress.WriteLine($"SNAP {Attack}: previous={old:F1} current={now:F1} degrees per frame");
            Assert.Less(now, old * .7f);
        }
    }
}
