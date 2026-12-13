using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Hedra.Core;
using Hedra.Engine.Game;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Animation;
using Hedra.Engine.Rendering.Animation.ColladaParser;
using Hedra.Game;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class ActorAnimationTest
    {
        private IGameProvider _game;
        private IAssetProvider _assets;
        private bool _paused;
        private float _delta;
        private static readonly Func<JointData, Joint> CreateJoint = (Func<JointData, Joint>)typeof(AnimationModelLoader)
            .GetMethod("CreateJoints", BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<JointData, Joint>));

        [SetUp]
        public void Setup()
        {
            Time.RegisterThread(); _delta = Time.IndependentDeltaTime; _paused = GameSettings.Paused;
            _game = GameManager.Provider; _assets = AssetManager.Provider;
            GameManager.Provider = new SimpleGameProviderMock();
            AssetManager.Provider = new CompressedAssetProvider(); GameSettings.Paused = false;
            Time.Set(1f / 90, false);
        }
        [TearDown]
        public void Cleanup()
        {
            GameManager.Provider = _game; AssetManager.Provider = _assets; GameSettings.Paused = _paused;
            Time.Set(_delta, false);
        }

        private static (AnimatedModelData Model, string Animation) Asset(bool Humanoid)
        {
            var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "Hedra/Hedra.csproj"))) root = root.Parent;
            if (root == null) throw new DirectoryNotFoundException("Repository source root");
            var folder = Path.Combine(root.FullName, "project-hedra-assets", Humanoid ? "Animations" : "Mobs/Overworld/Wolf");
            var model = Path.Combine(folder, Humanoid ? "WarriorIdle.dae" : "WolfIdle.dae");
            var animation = Path.Combine(folder, Humanoid ? "WarriorWalk.dae" : "WolfWalk.dae");
            return (ColladaLoader.LoadColladaModel(File.ReadAllText(model), new LoadOptions { LoadAllJoints = Humanoid }), animation);
        }

        private sealed class Pair
        {
            internal readonly Joint OldRoot, NewRoot;
            internal readonly Joint[] OldJoints, NewJoints;
            internal readonly PreviousActorAnimator Previous;
            internal readonly Animator Current;
            internal readonly Animation OldAnimation, NewAnimation;
            internal Pair(AnimatedModelData Model, string AnimationPath)
            {
                OldRoot = CreateJoint(Model.Joints.HeadJoint); NewRoot = CreateJoint(Model.Joints.HeadJoint);
                OldRoot.CalculateInverseBindTransform(Matrix4x4.Identity); NewRoot.CalculateInverseBindTransform(Matrix4x4.Identity);
                Joint[] List(Joint Root)
                {
                    var output = new List<Joint>();
                    void Visit(Joint Node) { output.Add(Node); foreach (var child in Node.Children) Visit(child); }
                    Visit(Root); return output.ToArray();
                }
                OldJoints = List(OldRoot); NewJoints = List(NewRoot);
                Previous = new PreviousActorAnimator(OldRoot); Current = new Animator(NewRoot);
                OldAnimation = Hedra.Engine.Rendering.Animation.AnimationLoader.LoadAnimation(AnimationPath);
                NewAnimation = Hedra.Engine.Rendering.Animation.AnimationLoader.LoadAnimation(AnimationPath);
                Previous.PlayAnimation(OldAnimation); Current.PlayAnimation(NewAnimation);
            }
        }

        private static void MatrixBits(Matrix4x4 A, Matrix4x4 B)
        {
            var a = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref A, 1));
            var b = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref B, 1));
            Assert.IsTrue(a.SequenceEqual(b), "Animation matrix bits");
        }
        private static void Same(Pair Pair)
        {
            Assert.AreEqual(BitConverter.SingleToInt32Bits(Pair.Previous.AnimationTime), BitConverter.SingleToInt32Bits(Pair.Current.AnimationTime));
            MatrixBits(Pair.Previous.ArmatureScaleMatrix, Pair.Current.ArmatureScaleMatrix);
            MatrixBits(Pair.Previous.ArmatureRotationMatrix, Pair.Current.ArmatureRotationMatrix);
            MatrixBits(Pair.Previous.ArmatureTranslationMatrix, Pair.Current.ArmatureTranslationMatrix);
            for (var i = 0; i < Pair.OldJoints.Length; i++) MatrixBits(Pair.OldJoints[i].AnimatedTransform, Pair.NewJoints[i].AnimatedTransform);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProductionWalkClipsRetainPoseBitsEventsAndLiveEdits(bool Humanoid)
        {
            var asset = Asset(Humanoid); var pair = new Pair(asset.Model, asset.Animation);
            var expectedEvents = new List<string>(); var actualEvents = new List<string>();
            void Observe(Animation Animation, List<string> Events)
            {
                Animation.OnAnimationStart += _ => Events.Add("start");
                Animation.OnAnimationMid += _ => Events.Add("mid");
                Animation.OnAnimationEnd += _ => Events.Add("end");
                Animation.OnAnimationUpdate += _ => Events.Add("update");
            }
            Observe(pair.OldAnimation, expectedEvents); Observe(pair.NewAnimation, actualEvents);
            for (var frame = 0; frame < 240; frame++)
            {
                Time.Set(frame % 47 == 0 ? 0 : 1f / 90, false);
                if (frame == 80)
                {
                    foreach (var animation in new[] { pair.OldAnimation, pair.NewAnimation })
                    foreach (var keyframe in animation.KeyFrames)
                    {
                        var key = keyframe.Pose.Keys.First(); var value = keyframe.Pose[key];
                        keyframe.Pose[key] = new JointTransform(new Vector3(1.1f), value.Position + new Vector3(.03f), value.Rotation);
                    }
                }
                var expected = pair.Previous.Update(); var actual = pair.Current.Update();
                Assert.AreEqual(expected, actual); Same(pair);
                CollectionAssert.AreEqual(expectedEvents, actualEvents);
            }
        }

        [TestCase(false, 64)]
        [TestCase(false, 128)]
        [TestCase(true, 128)]
        public void MeasureProductionAnimator(bool Humanoid, int Actors)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_ACTOR_ANIMATION_BENCHMARK") != "1") Assert.Ignore("Opt-in real-asset CPU animator comparison");
            var asset = Asset(Humanoid);
            var pairs = Enumerable.Range(0, Actors).Select(_ => new Pair(asset.Model, asset.Animation)).ToArray();
            var times = new[] { new double[21], new double[21] }; var bytes = new[] { new long[21], new long[21] };
            for (var sample = -5; sample < 21; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 5 + order) % 2;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < 8; frame++)
                foreach (var pair in pairs) { if (variant == 0) pair.Previous.Update(); else pair.Current.Update(); }
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / 8;
                var allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / 8;
                if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = allocated; }
            }
            foreach (var pair in pairs) Same(pair);
            var ratios = Enumerable.Range(0, 21).Select(i => times[0][i] / times[1][i]).OrderBy(v => v).ToArray();
            foreach (var values in times) Array.Sort(values); foreach (var values in bytes) Array.Sort(values);
            TestContext.Progress.WriteLine($"ACTOR_ANIMATION_BENCH humanoid={Humanoid} actors={Actors} joints={pairs[0].NewJoints.Length} previous_ms={times[0][10]:F6} current_ms={times[1][10]:F6} paired_speedup={ratios[10]:F4} previous_bytes={bytes[0][10]} current_bytes={bytes[1][10]} runtime={Environment.Version}");
        }
    }
}
