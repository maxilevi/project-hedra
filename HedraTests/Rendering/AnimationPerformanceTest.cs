using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Hedra.Core;
using Hedra.Engine.Game;
using Hedra.Engine.Rendering.Animation;
using Hedra.Game;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class AnimationPerformanceTest
    {
        private bool _paused;
        private float _delta;
        private IGameProvider _game;

        [SetUp]
        public void Setup()
        {
            Time.RegisterThread();
            _delta = Time.IndependentDeltaTime;
            _paused = GameSettings.Paused;
            _game = GameManager.Provider;
            GameManager.Provider = new SimpleGameProviderMock();
            GameSettings.Paused = false;
            Time.Set(1f / 90, false);
        }

        [TearDown]
        public void Cleanup()
        {
            GameSettings.Paused = _paused;
            GameManager.Provider = _game;
            Time.Set(_delta, false);
        }

        [TestCase(24, false)]
        [TestCase(64, false)]
        [TestCase(64, true)]
        public void MeasureCompleteCpuAnimator(int Joints, bool Blend)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_ANIMATION_BENCHMARK") != "1") Assert.Ignore("Opt-in CPU animator benchmark; no rendering or physics");
            const int actors = 64;
            const int frames = 8;
            var animators = new Animator[actors];
            for (var i = 0; i < actors; i++)
            {
                var rig = CreateRig(Joints);
                animators[i] = new Animator(rig[0]);
                animators[i].PlayAnimation(CreateAnimation(rig));
                if (Blend) animators[i].BlendAnimation(CreateAnimation(rig, true));
            }
            var elapsed = new double[15];
            var allocations = new long[15];
            for (var sample = -4; sample < elapsed.Length; sample++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                for (var actor = 0; actor < actors; actor++) animators[actor].Update();
                if (sample < 0) continue;
                elapsed[sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            Array.Sort(elapsed);
            TestContext.Progress.WriteLine($"ANIMATION_BENCH joints={Joints} blend={Blend} actors={actors} median_frame_ms={elapsed[7]:F4} allocated_per_frame={allocations.Average():F0} runtime={RuntimeInformation.FrameworkDescription}");
        }

        [TestCase(24, false)]
        [TestCase(64, true)]
        public void CompleteAnimatorPreservesTimesBlendingAndEvents(int Count, bool Blend)
        {
            var rig = CreateRig(Count);
            var expectedRig = CreateRig(Count);
            var actual = new Animator(rig[0]);
            var expected = new LegacyAnimator(expectedRig[0]);
            var animation = CreateAnimation(rig);
            var expectedAnimation = CreateAnimation(expectedRig);
            var actualEvents = new List<string>();
            var expectedEvents = new List<string>();
            Observe(animation, actualEvents);
            Observe(expectedAnimation, expectedEvents);
            actual.PlayAnimation(animation);
            expected.PlayAnimation(expectedAnimation);
            if (Blend)
            {
                var blending = CreateAnimation(rig, true);
                var expectedBlending = CreateAnimation(expectedRig, true);
                blending.Loop = expectedBlending.Loop = false;
                Observe(blending, actualEvents);
                Observe(expectedBlending, expectedEvents);
                actual.BlendAnimation(blending);
                expected.BlendAnimation(expectedBlending);
            }
            for (var frame = 0; frame < 240; frame++)
            {
                Time.Set(frame % 37 == 0 ? .2f : 1f / 90, false);
                GameSettings.Paused = frame >= 45 && frame < 50;
                actual.Stop = expected.Stop = frame >= 65 && frame < 70;
                if (frame == 35)
                {
                    var extra = new JointName("headless_unused_curve");
                    foreach (var keyframe in animation.KeyFrames) keyframe.Pose[extra] = JointTransform.Default;
                    foreach (var keyframe in expectedAnimation.KeyFrames) keyframe.Pose[extra] = JointTransform.Default;
                }
                if (frame == 93) { actual.ResetBlending(); expected.ResetBlending(); }
                if (frame == 112)
                {
                    var name = rig[Count / 2].Name;
                    var value = new JointTransform(new Vector3(.9f, 1.1f, 1.2f), new Vector3(-3, 4, 5), Quaternion.Identity);
                    foreach (var keyframe in animation.KeyFrames) keyframe.Pose[name] = value;
                    foreach (var keyframe in expectedAnimation.KeyFrames) keyframe.Pose[name] = value;
                }
                if (frame == 160)
                {
                    // A looping clip goes on where it was after a reset; compare a fresh start.
                    actual.Reset(); expected.Reset();
                    animation.Loop = expectedAnimation.Loop = false;
                    actual.PlayAnimation(animation); expected.PlayAnimation(expectedAnimation);
                }
                expected.Update(); actual.Update();
                Assert.AreEqual(expected.AnimationTime, actual.AnimationTime);
                Assert.AreEqual(expected.AnimationPlaying == null, actual.AnimationPlaying == null);
                Assert.AreEqual(expected.BlendingAnimation == null, actual.BlendingAnimation == null);
                CollectionAssert.AreEqual(expectedEvents, actualEvents);
            }
        }

        internal static Joint[] CreateRig(int Count)
        {
            var joints = new Joint[Count];
            for (var i = 0; i < Count; i++)
            {
                joints[i] = new Joint(i, $"headless_bone_{i}", Matrix4x4.CreateTranslation(i * .01f, .1f, -.02f));
                if (i > 0) joints[(i - 1) / 3].AddChild(joints[i]);
            }
            joints[0].CalculateInverseBindTransform(Matrix4x4.Identity);
            return joints;
        }

        internal static Animation CreateAnimation(Joint[] Rig, bool Blend = false)
        {
            var frames = new KeyFrame[16];
            for (var frame = 0; frame < frames.Length; frame++)
            {
                var pose = new Dictionary<JointName, JointTransform>();
                for (var i = 0; i < Rig.Length; i++)
                {
                    var phase = frame * .25f + i * .1f;
                    var moving = !Blend || i % 3 == 0;
                    var angle = moving ? MathF.Sin(phase) * .15f : .05f;
                    pose.Add(Rig[i].Name, new JointTransform(new Vector3(1f + angle * .1f),
                        new Vector3(i * .02f, angle, -angle * .5f), Quaternion.CreateFromYawPitchRoll(angle, angle * .3f, -.03f)));
                }
                pose.Add(Animator.ArmatureJointName, new JointTransform(new Vector3(1.1f, .9f, 1.05f),
                    new Vector3(frame * .01f, -.1f, .2f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, frame * .02f)));
                frames[frame] = new KeyFrame(frame / 15f, pose);
            }
            return new Animation(1, frames);
        }

        private static void Observe(Animation Animation, List<string> Events)
        {
            Animation.OnAnimationStart += _ => Events.Add("start");
            Animation.OnAnimationMid += _ => Events.Add("mid");
            Animation.OnAnimationEnd += _ => Events.Add("end");
            Animation.RegisterOnProgressEvent(.3f, _ => Events.Add("progress"));
            Animation.OnAnimationUpdate += _ => Events.Add("update");
        }
    }
}
