using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Hedra.Core;
using Hedra.Engine.Game;
using Hedra.Engine.Rendering.Animation;
using Hedra.Game;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class JointMatrixPaletteTest
    {
        private static Action<Joint, Matrix4x4[], Matrix4x4, Matrix4x4> Create(out object Palette)
        {
            var type = typeof(Joint).Assembly.GetType("Hedra.Engine.Rendering.Animation.JointMatrixPalette", true);
            Palette = Activator.CreateInstance(type, true);
            return (Action<Joint, Matrix4x4[], Matrix4x4, Matrix4x4>)type.GetMethod("Update",
                BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(
                typeof(Action<Joint, Matrix4x4[], Matrix4x4, Matrix4x4>), Palette);
        }

        // Frozen queue/traversal/matrix arithmetic from AnimatedModel.AddJointsToArray
        // immediately before queue reuse. Model/armature composition stays at its caller.
        private static void Previous(Joint Root, Matrix4x4[] Matrices, Matrix4x4 ScaleAndRotation,
            Matrix4x4 TransformationAndPosition)
        {
            var queue = new Queue<Joint>();
            queue.Enqueue(Root);
            while (queue.Count != 0)
            {
                var current = queue.Dequeue();
                var transform = current.AnimatedTransform == new Matrix4x4()
                    ? Matrix4x4.Identity
                    : current.AnimatedTransform;
                if (current.Index != -1)
                    Matrices[current.Index] = transform * ScaleAndRotation * current.TransformationMatrix *
                                              TransformationAndPosition;
                for (var i = 0; i < current.Children.Count; i++) queue.Enqueue(current.Children[i]);
            }
        }

        private static void Same(Matrix4x4[] Expected, Matrix4x4[] Actual)
        {
            var a = MemoryMarshal.Cast<Matrix4x4, int>(Expected.AsSpan());
            var b = MemoryMarshal.Cast<Matrix4x4, int>(Actual.AsSpan());
            for (var i = 0; i < a.Length; i++)
                if (a[i] != b[i]) Assert.Fail($"Matrix component {i}: {a[i]:X8} vs {b[i]:X8}");
        }

        private static Matrix4x4[] Values()
        {
            var nan = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00042));
            return new[] { default(Matrix4x4), Matrix4x4.Identity,
                Matrix4x4.CreateScale(-1, 2, .3f) * Matrix4x4.CreateRotationY(.73f),
                Matrix4x4.CreateTranslation(-0f, 3, -5),
                new Matrix4x4(-0f, float.Epsilon, -3, 4, 5, -6, 7, 8, 9, 10, -11, 12, 13, 14, 15, -16),
                Matrix4x4.CreateScale(float.MaxValue), Matrix4x4.CreateTranslation(nan, 0, 0),
                Matrix4x4.CreateScale(float.PositiveInfinity, float.NegativeInfinity, 0) };
        }

        [TestCase(1)]
        [TestCase(24)]
        [TestCase(64)]
        [TestCase(257)]
        public void LiveHierarchyAndExceptionalMatrixValuesRetainEveryBit(int Count)
        {
            var update = Create(out _);
            var joints = AnimationPerformanceTest.CreateRig(Count);
            var expected = new Matrix4x4[Count + 4]; var actual = new Matrix4x4[Count + 4];
            var matrices = Values();
            for (var frame = 0; frame < 256; frame++)
            {
                for (var i = 0; i < Count; i++)
                {
                    joints[i].AnimatedTransform = matrices[(frame + i) % matrices.Length];
                    joints[i].TransformationMatrix = matrices[(frame / 3 + i) % matrices.Length];
                }
                // Helper joints, repeated indices and shared descendants require the
                // original breadth-first visit order. Edits must be seen next call.
                if (frame % 4 == 0)
                {
                    var helper = new Joint(-1, "helper", Matrix4x4.Identity);
                    helper.AddChild(new Joint(0, "overwrite", Matrix4x4.Identity) {
                        AnimatedTransform = matrices[(frame + 3) % matrices.Length] });
                    if (Count > 1) helper.AddChild(joints[Count - 1]);
                    joints[0].AddChild(helper);
                }
                if (frame % 4 == 2) joints[0].Children.RemoveAt(joints[0].Children.Count - 1);
                var scale = matrices[frame % matrices.Length];
                var position = matrices[frame / 8 % matrices.Length];
                Previous(joints[0], expected, scale, position);
                update(joints[0], actual, scale, position);
                Same(expected, actual);
            }
        }

        [Test]
        public void FailedUpdatesPreservePartialWritesAndReleasePendingReferences()
        {
            var update = Create(out var palette);
            foreach (var bad in new[] { new Joint(-2, "negative", Matrix4x4.Identity),
                         new Joint(99, "oversized", Matrix4x4.Identity), null })
            {
                var rig = AnimationPerformanceTest.CreateRig(8);
                rig[0].Children.Insert(1, bad);
                var expected = new Matrix4x4[8]; var actual = new Matrix4x4[8];
                var oldError = Assert.Catch(() => Previous(rig[0], expected, Matrix4x4.Identity, Matrix4x4.Identity));
                var newError = Assert.Catch(() => update(rig[0], actual, Matrix4x4.Identity, Matrix4x4.Identity));
                Assert.AreEqual(oldError.GetType(), newError.GetType()); Same(expected, actual);
                var queue = (Queue<Joint>)palette.GetType().GetField("_queue",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(palette);
                Assert.Zero(queue.Count);
                var backing = (Joint[])typeof(Queue<Joint>).GetField("_array",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(queue);
                foreach (var reference in backing) Assert.IsNull(reference);
                rig[0].Children.RemoveAt(1);
                Previous(rig[0], expected, Matrix4x4.Identity, Matrix4x4.Identity);
                update(rig[0], actual, Matrix4x4.Identity, Matrix4x4.Identity);
                Same(expected, actual);
            }
        }

        [Test]
        public void ConcurrentCallsKeepTraversalScratchIndependent()
        {
            var update = Create(out _); var rig = AnimationPerformanceTest.CreateRig(257);
            Parallel.For(0, 6, worker => {
                var expected = new Matrix4x4[257]; var actual = new Matrix4x4[257];
                for (var frame = 0; frame < 256; frame++)
                {
                    var scale = Matrix4x4.CreateScale(worker + 1, 2, -3);
                    var position = Matrix4x4.CreateTranslation(frame, worker, -4);
                    Previous(rig[0], expected, scale, position);
                    update(rig[0], actual, scale, position); Same(expected, actual);
                }
            });
        }

        [Test]
        public void RepeatedUpdatesAllocateNothingAfterCapacityGrowth()
        {
            var update = Create(out _); var rig = AnimationPerformanceTest.CreateRig(257);
            var matrices = new Matrix4x4[257];
            update(rig[0], matrices, Matrix4x4.Identity, Matrix4x4.Identity);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 4096; i++) update(rig[0], matrices, Matrix4x4.Identity, Matrix4x4.Identity);
            Assert.Zero(GC.GetAllocatedBytesForCurrentThread() - before);
        }

        [TestCase(24, false)]
        [TestCase(64, true)]
        public void AnimatedPaletteMatchesDuring240Ticks(int Count, bool Blend)
        {
            WithClock(() => {
                var rig = AnimationPerformanceTest.CreateRig(Count);
                var animator = new Animator(rig[0]);
                animator.PlayAnimation(AnimationPerformanceTest.CreateAnimation(rig));
                if (Blend) animator.BlendAnimation(AnimationPerformanceTest.CreateAnimation(rig, true));
                var update = Create(out _); var expected = new Matrix4x4[Count]; var actual = new Matrix4x4[Count];
                for (var frame = 0; frame < 240; frame++)
                {
                    Time.Set(frame % 37 == 0 ? .2f : 1f / 90, false);
                    animator.Stop = frame >= 65 && frame < 70;
                    GameSettings.Paused = frame >= 45 && frame < 50;
                    animator.Update();
                    var scale = animator.ArmatureScaleMatrix * Matrix4x4.CreateScale(-1, 2, .5f) *
                        animator.ArmatureRotationMatrix * Matrix4x4.CreateRotationX(frame * .01f);
                    var position = Matrix4x4.CreateRotationY(.3f) * Matrix4x4.CreateTranslation(frame, 2, -3) *
                        animator.ArmatureTranslationMatrix;
                    Previous(rig[0], expected, scale, position); update(rig[0], actual, scale, position);
                    Same(expected, actual);
                }
            });
        }

        private static void WithClock(Action Body)
        {
            Time.RegisterThread(); var delta = Time.IndependentDeltaTime;
            var paused = GameSettings.Paused; var provider = GameManager.Provider;
            try
            {
                GameManager.Provider = new SimpleGameProviderMock(); GameSettings.Paused = false;
                Time.Set(1f / 90, false); Body();
            }
            finally { GameManager.Provider = provider; GameSettings.Paused = paused; Time.Set(delta, false); }
        }

        [TestCase(24, false, false)]
        [TestCase(64, false, false)]
        [TestCase(128, false, false)]
        [TestCase(24, true, false)]
        [TestCase(64, true, false)]
        [TestCase(128, true, false)]
        [TestCase(64, true, true)]
        public void MeasurePaletteAndCompleteAnimation(int Count, bool Animate, bool Blend)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_JOINT_PALETTE_BENCHMARK") != "1")
                Assert.Ignore("Opt-in joint packing/animation CPU benchmark; no graphics or physics");
            WithClock(() => {
                const int actors = 128, frames = 16, samples = 15;
                var run = new Action[2];
                for (var variant = 0; variant < 2; variant++)
                {
                    var rigs = new Joint[actors][]; var animators = new Animator[actors];
                    var palettes = new Action<Joint, Matrix4x4[], Matrix4x4, Matrix4x4>[actors];
                    var outputs = new Matrix4x4[actors][];
                    for (var actor = 0; actor < actors; actor++)
                    {
                        rigs[actor] = AnimationPerformanceTest.CreateRig(Count);
                        animators[actor] = new Animator(rigs[actor][0]);
                        animators[actor].PlayAnimation(AnimationPerformanceTest.CreateAnimation(rigs[actor]));
                        if (Blend)
                        {
                            var blending = AnimationPerformanceTest.CreateAnimation(rigs[actor], true);
                            blending.Speed = .2f; // Keep blending active throughout all timed samples.
                            animators[actor].BlendAnimation(blending);
                        }
                        animators[actor].Update(); // Packing-only cases also use a real animated pose.
                        palettes[actor] = variant == 0 ? Previous : Create(out _);
                        outputs[actor] = new Matrix4x4[Count];
                    }
                    run[variant] = () => {
                        for (var frame = 0; frame < frames; frame++)
                        for (var actor = 0; actor < actors; actor++)
                        {
                            var animator = animators[actor]; if (Animate) animator.Update();
                            var scale = animator.ArmatureScaleMatrix * Matrix4x4.CreateScale(.9f, 1.1f, -1) *
                                animator.ArmatureRotationMatrix * Matrix4x4.CreateRotationY(.1f);
                            var position = Matrix4x4.CreateTranslation(actor, 2, -3) * animator.ArmatureTranslationMatrix;
                            palettes[actor](rigs[actor][0], outputs[actor], scale, position);
                        }
                    };
                }
                var times = new[] { new double[samples], new double[samples] };
                var allocations = new[] { new long[samples], new long[samples] };
                for (var sample = -4; sample < samples; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 4 + order) % 2;
                    var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    run[variant]();
                    var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                    var bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                    if (sample >= 0) { times[variant][sample] = elapsed; allocations[variant][sample] = bytes; }
                }
                var ratios = new double[samples];
                for (var i = 0; i < samples; i++) ratios[i] = times[0][i] / times[1][i];
                Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]);
                Array.Sort(allocations[0]); Array.Sort(allocations[1]);
                TestContext.Progress.WriteLine($"JOINT_PALETTE_BENCH joints={Count} animate={Animate} blend={Blend} actors={actors} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={allocations[0][7]} current_bytes={allocations[1][7]}");
                Assert.Zero(allocations[1][7]);
            });
        }
    }
}
