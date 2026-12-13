using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Hedra.Core;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.PhysicsSystem;
using Hedra.Engine.Rendering;
using Hedra.Game;
using NUnit.Framework;

namespace HedraTests.EntitySystem
{
    [NonParallelizable]
    public class ModelGroupUpdateTest
    {
        private bool _paused;
        private float _delta;
        [SetUp] public void Setup() { Time.RegisterThread(); _delta = Time.IndependentDeltaTime; _paused = GameSettings.Paused; GameSettings.Paused = false; Time.Set(1f / 90, false); }
        [TearDown] public void Cleanup() { GameSettings.Paused = _paused; Time.Set(_delta, false); }

        private interface IGroup
        {
            BaseUpdatableModel Value { get; }
            void Root(Part Model);
            void Add(IModel Model);
            void Remove(IModel Model);
        }
        private sealed class CurrentGroup : UpdatableModel<Part>, IGroup
        {
            public CurrentGroup() : base(null) { }
            public BaseUpdatableModel Value => this;
            public void Root(Part Value) => Model = Value;
            public void Add(IModel Value) => RegisterModel(Value);
            public void Remove(IModel Value) => UnregisterModel(Value);
        }
        private sealed class OriginalGroup : LegacyUpdatableModel<Part>, IGroup
        {
            public OriginalGroup() : base(null) { }
            public BaseUpdatableModel Value => this;
            public void Root(Part Value) => Model = Value;
            public void Add(IModel Value) => RegisterModel(Value);
            public void Remove(IModel Value) => UnregisterModel(Value);
        }
        private struct State
        {
            public Vector4 Tint, BaseTint, OutlineColor;
            public Vector3 Scale, Position, LocalRotation;
            public float Alpha, AnimationSpeed;
            public bool Enabled, ApplyFog, Pause, Outline;
        }
        private sealed class Part : ICullableModel
        {
            public readonly string Name;
            public State Data;
            public List<string> Events;
            public Action<Part, string> Access;
            public Part(int Index)
            {
                Name = "part" + Index;
                Data = new State { Tint = new Vector4(.1f + Index * .13f, .3f, .7f, 1),
                    BaseTint = new Vector4(.2f + Index * .17f, .4f, .8f, 1), Scale = Vector3.One,
                    Alpha = .2f + Index * .11f, AnimationSpeed = 1, Enabled = true, ApplyFog = true };
            }
            private T Read<T>(T Value, string Operation) { Events?.Add(Name + ":" + Operation); Access?.Invoke(this, Operation); return Value; }
            private void Write<T>(ref T Target, T Value, string Operation) { Target = Value; Events?.Add(Name + ":" + Operation); Access?.Invoke(this, Operation); }
            public Vector4 Tint { get => Read(Data.Tint, "get:Tint"); set => Write(ref Data.Tint, value, "set:Tint"); }
            public Vector4 BaseTint { get => Read(Data.BaseTint, "get:BaseTint"); set => Write(ref Data.BaseTint, value, "set:BaseTint"); }
            public Vector4 OutlineColor { get => Read(Data.OutlineColor, "get:OutlineColor"); set => Write(ref Data.OutlineColor, value, "set:OutlineColor"); }
            public Vector3 Scale { get => Read(Data.Scale, "get:Scale"); set => Write(ref Data.Scale, value, "set:Scale"); }
            public Vector3 Position { get => Read(Data.Position, "get:Position"); set => Write(ref Data.Position, value, "set:Position"); }
            public Vector3 LocalRotation { get => Read(Data.LocalRotation, "get:LocalRotation"); set => Write(ref Data.LocalRotation, value, "set:LocalRotation"); }
            public float Alpha { get => Read(Data.Alpha, "get:Alpha"); set => Write(ref Data.Alpha, value, "set:Alpha"); }
            public float AnimationSpeed { get => Read(Data.AnimationSpeed, "get:AnimationSpeed"); set => Write(ref Data.AnimationSpeed, value, "set:AnimationSpeed"); }
            public bool Enabled { get => Read(Data.Enabled, "get:Enabled"); set => Write(ref Data.Enabled, value, "set:Enabled"); }
            public bool ApplyFog { get => Read(Data.ApplyFog, "get:ApplyFog"); set => Write(ref Data.ApplyFog, value, "set:ApplyFog"); }
            public bool Pause { get => Read(Data.Pause, "get:Pause"); set => Write(ref Data.Pause, value, "set:Pause"); }
            public bool Outline { get => Read(Data.Outline, "get:Outline"); set => Write(ref Data.Outline, value, "set:Outline"); }
            public Box CullingBox { get; set; }
            public bool PrematureCulling => true;
            public bool WasCulled { get; set; }
            public Vector3 Max => Vector3.One;
            public Vector3 Min => Vector3.Zero;
            public void Dispose() => Access?.Invoke(this, "dispose");
        }
        private sealed class Scene
        {
            public readonly IGroup Group;
            public readonly Part[] Parts;
            public readonly List<string> Events = new List<string>();
            public Scene(bool Original, int Count, bool Record = false)
            {
                Group = Original ? new OriginalGroup() : new CurrentGroup();
                Parts = Enumerable.Range(0, Math.Max(Count, 8)).Select(i => new Part(i)).ToArray();
                if (Count > 0) Group.Root(Parts[0]);
                for (var i = 1; i < Count; i++) Group.Add(Parts[i]);
                if (Record) foreach (var part in Parts) part.Events = Events;
            }
        }
        private static void Bits<T>(T A, T B) where T : unmanaged => Assert.IsTrue(
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref A, 1)).SequenceEqual(
                MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref B, 1))), typeof(T).Name);
        private static void Compare(Scene A, Scene B)
        {
            CollectionAssert.AreEqual(A.Events, B.Events);
            for (var i = 0; i < A.Parts.Length; i++)
            {
                var x = A.Parts[i].Data; var y = B.Parts[i].Data;
                Bits(x.Tint, y.Tint); Bits(x.BaseTint, y.BaseTint); Bits(x.OutlineColor, y.OutlineColor);
                Bits(x.Scale, y.Scale); Bits(x.Position, y.Position); Bits(x.LocalRotation, y.LocalRotation);
                Bits(x.Alpha, y.Alpha); Bits(x.AnimationSpeed, y.AnimationSpeed);
                Assert.AreEqual(x.Enabled, y.Enabled); Assert.AreEqual(x.ApplyFog, y.ApplyFog);
                Assert.AreEqual(x.Pause, y.Pause); Assert.AreEqual(x.Outline, y.Outline);
            }
        }
        private static void SetProperties(BaseUpdatableModel Group, float Value, bool Flag)
        {
            Group.Pause = Flag; Group.ApplyFog = !Flag; Group.Enabled = Flag; Group.Outline = !Flag;
            Group.Tint = new Vector4(Value, -Value, Value * .3f, 1);
            Group.BaseTint = new Vector4(-Value, Value * .7f, Value, -0f);
            Group.OutlineColor = new Vector4(Value, 1, Value * -.2f, Value);
            Group.Position = new Vector3(Value, -Value, Value * .3f);
            Group.LocalRotation = new Vector3(-Value, Value * .7f, Value);
            Group.Scale = new Vector3(Value * -.2f, Value, 1);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(4)]
        public void BulkPropertyWritesAndFrameUpdatesPreserveAllBitsAndAccessOrder(int Parts)
        {
            var a = new Scene(true, Parts, true); var b = new Scene(false, Parts, true);
            var values = new[] { 0f, -0f, float.Epsilon, -float.Epsilon, .125f, 3f, float.MinValue, float.MaxValue,
                float.PositiveInfinity, float.NegativeInfinity, BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00042)) };
            for (var i = 0; i < values.Length; i++)
            {
                a.Events.Clear(); b.Events.Clear();
                SetProperties(a.Group.Value, values[i], i % 2 == 0); SetProperties(b.Group.Value, values[i], i % 2 == 0);
                Compare(a, b);
                foreach (var paused in new[] { false, true })
                foreach (var delta in new[] { 0f, 1f / 90, .2f, float.NaN })
                {
                    GameSettings.Paused = paused;
                    Time.Set(delta, false); a.Group.Value.Update(); b.Group.Value.Update(); Compare(a, b);
                }
            }
            TestContext.Progress.WriteLine($"MODEL_GROUP_CHECK parts={Parts} values={values.Length} frame_steps=4 pause_states=2 access_order_and_value_bits_identical=true");
        }

        [Test]
        public void CallbackRegistrationChangesRefreshBetweenPassesAndKeepCurrentPassSnapshot()
        {
            Scene Configure(bool Original)
            {
                var scene = new Scene(Original, 3, true); var first = true; var second = true;
                scene.Parts[0].Access = (_, operation) =>
                {
                    if (!first || operation != "set:BaseTint") return;
                    first = false; scene.Group.Remove(scene.Parts[1]); scene.Group.Add(scene.Parts[3]); scene.Group.Root(scene.Parts[2]);
                    Time.Set(.2f, false);
                };
                scene.Parts[3].Access = (_, operation) =>
                {
                    if (!second || operation != "set:Tint") return;
                    second = false; scene.Group.Remove(scene.Parts[2]); scene.Group.Add(scene.Parts[4]); scene.Group.Value.Alpha = -.25f;
                };
                return scene;
            }
            var a = Configure(true); var b = Configure(false);
            Time.Set(1f / 90, false); a.Group.Value.Update();
            Time.Set(1f / 90, false); b.Group.Value.Update(); Compare(a, b);
            Assert.That(b.Events, Does.Contain("part1:set:BaseTint"));
            Assert.That(b.Events, Does.Not.Contain("part1:set:Tint"));
            Assert.That(b.Events, Does.Contain("part2:set:Tint"));
            Assert.That(b.Events, Does.Not.Contain("part2:set:Alpha"));
            Assert.That(b.Events, Does.Contain("part4:set:Alpha"));
        }

        [Test]
        public void ReentrantSetterRetainsOuterSnapshotAndCapturedValue()
        {
            Scene Configure(bool Original)
            {
                var scene = new Scene(Original, 3, true); var once = true;
                scene.Parts[0].Access = (_, operation) =>
                {
                    if (!once || operation != "set:Tint") return;
                    once = false; scene.Group.Remove(scene.Parts[1]); scene.Group.Add(scene.Parts[3]);
                    scene.Group.Value.Tint = new Vector4(7, 8, 9, 10);
                };
                return scene;
            }
            var a = Configure(true); var b = Configure(false);
            a.Group.Value.Tint = new Vector4(1, 2, 3, 4); b.Group.Value.Tint = new Vector4(1, 2, 3, 4); Compare(a, b);
            Assert.AreEqual(new Vector4(1, 2, 3, 4), b.Parts[1].Data.Tint);
            Assert.AreEqual(new Vector4(7, 8, 9, 10), b.Parts[3].Data.Tint);
        }

        [Test]
        public void CallbackExceptionsAndNullMembersPreservePartialWrites()
        {
            var a = new Scene(true, 3, true); var b = new Scene(false, 3, true);
            foreach (var scene in new[] { a, b }) scene.Parts[1].Access = (_, operation) => { if (operation == "set:Position") throw new InvalidOperationException("stop"); };
            Assert.Throws<InvalidOperationException>(() => a.Group.Value.Position = Vector3.One);
            Assert.Throws<InvalidOperationException>(() => b.Group.Value.Position = Vector3.One); Compare(a, b);
            foreach (var scene in new[] { a, b }) { scene.Group.Add(null); scene.Parts[1].Access = null; }
            Assert.Throws<NullReferenceException>(() => a.Group.Value.Scale = new Vector3(2));
            Assert.Throws<NullReferenceException>(() => b.Group.Value.Scale = new Vector3(2)); Compare(a, b);
        }

        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(4, false)]
        [TestCase(8, false)]
        [TestCase(0, true)]
        [TestCase(1, true)]
        [TestCase(4, true)]
        [TestCase(8, true)]
        public void MeasureModelGroupFrameWork(int Parts, bool Transforms)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_MODEL_GROUP_BENCHMARK") != "1") Assert.Ignore("Opt-in model group CPU update/transform benchmark");
            const int actors = 256, frames = 8;
            var groups = new[] { Enumerable.Range(0, actors).Select(_ => new Scene(true, Parts).Group.Value).ToArray(),
                Enumerable.Range(0, actors).Select(_ => new Scene(false, Parts).Group.Value).ToArray() };
            var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + order + 4) % 2;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                for (var actor = 0; actor < actors; actor++)
                {
                    var group = groups[variant][actor];
                    if (Transforms)
                    {
                        group.Position = new Vector3(actor, frame, actor * .3f);
                        group.LocalRotation = new Vector3(frame, actor * .7f, actor);
                    }
                    group.Update();
                }
                if (sample >= 0)
                {
                    times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                    bytes[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                }
            }
            foreach (var row in times) Array.Sort(row);
            TestContext.Progress.WriteLine($"MODEL_GROUP_BENCH actors={actors} parts={Parts} transforms={Transforms} original_frame_ms={times[0][7]:F6} optimized_frame_ms={times[1][7]:F6} original_frame_bytes={bytes[0].Average():F0} optimized_frame_bytes={bytes[1].Average():F0} native_model_rendering=false");
        }
    }
}
