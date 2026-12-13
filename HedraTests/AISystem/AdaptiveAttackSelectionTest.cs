using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using Hedra;
using Hedra.AISystem.Behaviours;
using Hedra.Core;
using Hedra.Engine;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.Management;
using Hedra.Engine.ModuleSystem.Templates;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Animation;
using Hedra.EntitySystem;
using Hedra.Game;
using Hedra.Numerics;
using Moq;
using NUnit.Framework;

namespace HedraTests.AISystem
{
    [NonParallelizable]
    public class AdaptiveAttackSelectionTest
    {
        private Random _random;
        private bool _paused;
        private float _scale;
        private Dictionary<FieldInfo, object> _time;
        [SetUp]
        public void Setup()
        {
            Time.RegisterThread(); _random = Utils.Rng; _paused = GameSettings.Paused; _scale = Time.TimeScale;
            _time = typeof(Time.TimeProvider).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .ToDictionary(f => f, f => f.GetValue(Time.Current));
            GameSettings.Paused = false; Time.Set(0, false);
        }
        [TearDown]
        public void Cleanup()
        {
            Utils.Rng = _random; GameSettings.Paused = _paused;
            foreach (var p in _time) p.Key.SetValue(Time.Current, p.Value);
            typeof(Time).GetProperty(nameof(Time.TimeScale)).SetValue(null, _scale);
        }
        private sealed class Mob : Entity, IEntity
        {
            public QuadrupedModel Display;
            public IPhysicsComponent Body;
            public List<string> Events;
            public Action<string> Access;
            public Vector3 Location;
            private Vector3 _rotation, _orientation;
            private T Read<T>(string Name, T Value) { Events?.Add(Name); Access?.Invoke(Name); return Value; }
            public new BaseUpdatableModel Model { get => Read("model", Display); set => Display = (QuadrupedModel)value; }
            public new IPhysicsComponent Physics => Body;
            public new Vector3 Size => new Vector3(4);
            public new Vector3 Position { get => Read("position", Location); set => Location = value; }
            public new Vector3 Rotation { get => _rotation; set { Events?.Add("rotation:" + value); _rotation = value; } }
            public new Vector3 Orientation { get => _orientation; set { Events?.Add("orientation:" + value); _orientation = value; } }
            public new bool IsStuck => false;
        }
        private static void Set(Type Type, object Target, string Field, object Value)
            => Type.GetField(Field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Target, Value);
        private static Mob NewMob(bool Attacking)
        {
            var mob = (Mob)FormatterServices.GetUninitializedObject(typeof(Mob));
            mob.Display = (QuadrupedModel)FormatterServices.GetUninitializedObject(typeof(QuadrupedModel));
            Set(typeof(UpdatableModel<AnimatedModel>), mob.Display, "<IsAttacking>k__BackingField", Attacking);
            Set(typeof(Entity), mob, "_components", new List<IComponent<IEntity>>());
            Set(typeof(Entity), mob, "_componentsLock", new object());
            mob.Body = new Mock<IPhysicsComponent>().Object;
            mob.AttackCooldown = 1000;
            return mob;
        }
        private sealed class Scene : IDisposable
        {
            public readonly Mob Parent, Target;
            public readonly AttackBehaviour AI;
            private readonly Array _attacks;
            private readonly Type _type;
            public Scene(bool Previous, int Count, bool Attacking = true)
            {
                Parent = NewMob(Attacking); Target = NewMob(true); Target.Location = new Vector3(3, 0, 0);
                var templates = Enumerable.Range(0, Count).Select(i => new AttackAnimationTemplate {
                    Chance = .1f + i * .03f, Cooldown = .2f + i * .1f, Range = i % 3 == 0 ? 2 : 8
                }).ToArray();
                AI = Previous ? new PreviousAdaptiveAttackBehaviour(Parent, templates) : new AdaptiveAttackBehaviour(Parent, templates);
                _type = AI.GetType(); _attacks = (Array)_type.GetField("_attacks", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(AI);
                AI.SetTarget(Target);
            }
            public float Value(int Index, string Name) => (float)_attacks.GetValue(Index).GetType().GetProperty(Name).GetValue(_attacks.GetValue(Index));
            public void Value(int Index, string Name, float Value) => _attacks.GetValue(Index).GetType().GetProperty(Name).SetValue(_attacks.GetValue(Index), Value);
            public void Ready() => ((Timer)_type.GetField("_cooldownTimer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(AI)).MarkReady();
            public string State() => string.Join(",", Enumerable.Range(0, _attacks.Length).Select(i => BitConverter.SingleToInt32Bits(Value(i, "Cooldown")))) +
                ":timer=" + BitConverter.SingleToInt32Bits(((Timer)_type.GetField("_cooldownTimer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(AI)).Progress);
            public void Dispose() => AI.Dispose();
        }
        private static List<string> Trace(bool Previous, int Count, int Scenario)
        {
            using var scene = new Scene(Previous, Count, Scenario != 1 && Scenario != 4 && Scenario != 5);
            var log = new List<string>(); scene.Parent.Events = log; scene.Target.Events = log;
            var acted = false;
            if (Scenario == 2) scene.Parent.Access = name => { if (name == "position" && !acted) { acted = true; throw new InvalidOperationException("getter"); } };
            if (Scenario == 3 || Scenario == 8) scene.Parent.Access = name => { if (name == "position" && !acted) { acted = true; scene.AI.Update(); } };
            if (Scenario == 4 || Scenario == 7)
            {
                scene.AI.ResetTarget();
                scene.Parent.Access = name => { if (name == "model" && !acted) { acted = true; scene.AI.SetTarget(scene.Target); } };
            }
            if (Scenario == 5) scene.Parent.Access = name => { if (name == "position" && !acted) { acted = true; scene.AI.ResetTarget(); } };
            if (Scenario == 6 || Scenario == 8) scene.Ready(); // Animation dispatch then throws on the constructor-free model, as before.
            if (Scenario == 9)
            {
                typeof(Time.TimeProvider).GetProperty(nameof(Time.Frametime)).SetValue(Time.Current, .02f);
                for (var i = 0; i < Count; i++) scene.Value(i, "Cooldown", .03f + i * .01f);
            }
            Utils.Rng = new Random(479);
            for (var frame = 0; frame < 4; frame++)
            {
                if (Scenario == 9) Time.Set(.04f, false);
                try { scene.AI.Update(); log.Add("ok"); }
                catch (Exception e) { log.Add("throw:" + e.GetType().Name + (e is ArgumentException a ? ":" + a.ParamName : "")); }
                log.Add(scene.State());
            }
            for (var i = 0; i < 8; i++) log.Add("random:" + Utils.Rng.Next());
            return log;
        }
        [TestCase(0, 0)] [TestCase(1, 0)] [TestCase(4, 0)] [TestCase(80, 0)]
        [TestCase(4, 1)] [TestCase(4, 2)] [TestCase(80, 2)] [TestCase(4, 3)] [TestCase(80, 3)]
        [TestCase(4, 4)] [TestCase(4, 5)] [TestCase(4, 6)] [TestCase(80, 6)]
        [TestCase(64, 0)] [TestCase(65, 0)] [TestCase(4, 7)] [TestCase(80, 8)]
        [TestCase(4, 9)]
        public void UpdatePreservesAccessOrderTargetsExceptionsAndCooldownState(int Count, int Scenario)
            => CollectionAssert.AreEqual(Trace(true, Count, Scenario), Trace(false, Count, Scenario));

        private delegate int SelectDelegate(Span<int> Available);
        private static int OriginalSelection(int[] Available, float[] Chances)
        {
            Available.Shuffle(Utils.Rng);
            var rng = Utils.Rng.NextFloat();
            for (var i = 0; i < Available.Length; i++)
            {
                if (rng < Chances[Available[i]]) return Available[i];
                rng -= Chances[Available[i]];
            }
            return -1;
        }
        private sealed class SwapRandom : Random
        {
            private bool _swapped;
            public SwapRandom(int Seed) : base(Seed) { }
            public override int Next(int Maximum)
            {
                if (!_swapped) { _swapped = true; Utils.Rng = new Random(719); }
                return base.Next(Maximum);
            }
        }
        [TestCase(0, false)] [TestCase(1, false)] [TestCase(4, false)] [TestCase(80, false)] [TestCase(4, true)] [TestCase(80, true)]
        public void WeightedChoicesAndShufflePreserveRandomConsumption(int Count, bool SwapGlobalRandom)
        {
            using var scene = new Scene(false, Count);
            var select = (SelectDelegate)typeof(AdaptiveAttackBehaviour).GetMethod("SelectAttack", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(SelectDelegate), scene.AI);
            var chances = Enumerable.Range(0, Count).Select(i => i % 5 == 0 ? 0f : (i % 7 + 1) * .04f).ToArray();
            for (var i = 0; i < Count; i++) scene.Value(i, "Chance", chances[i]);
            for (var seed = 0; seed < 128; seed++)
            {
                var expectedIndices = Enumerable.Range(0, Count).Where(i => i % 3 != 0).ToArray(); var actualIndices = (int[])expectedIndices.Clone();
                Utils.Rng = SwapGlobalRandom ? new SwapRandom(seed) : new Random(seed);
                var expected = OriginalSelection(expectedIndices, chances); var random = Utils.Rng.Next();
                Utils.Rng = SwapGlobalRandom ? new SwapRandom(seed) : new Random(seed);
                var actual = select(actualIndices);
                Assert.That(actual, Is.EqualTo(expected)); Assert.That(Utils.Rng.Next(), Is.EqualTo(random));
                CollectionAssert.AreEqual(expectedIndices, actualIndices);
            }
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)]
        public void WeightedSelectionRetainsNonfiniteAndUnnormalizedChanceBehavior(int Pattern)
        {
            using var scene = new Scene(false, 5);
            var select = (SelectDelegate)typeof(AdaptiveAttackBehaviour).GetMethod("SelectAttack", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(SelectDelegate), scene.AI);
            var chances = Pattern == 0 ? new[] { 0f, -0f, 0f, 0f, 0f } : Pattern == 1 ?
                new[] { float.NaN, .5f, float.PositiveInfinity, -.5f, float.NegativeInfinity } :
                new[] { -.25f, .25f, .5f, .75f, 1.25f };
            for (var i = 0; i < chances.Length; i++) scene.Value(i, "Chance", chances[i]);
            for (var seed = 0; seed < 128; seed++)
            {
                var expected = Enumerable.Range(0, chances.Length).ToArray(); var actual = (int[])expected.Clone();
                Utils.Rng = new Random(seed); var index = OriginalSelection(expected, chances); var random = Utils.Rng.Next();
                Utils.Rng = new Random(seed); Assert.That(select(actual), Is.EqualTo(index));
                Assert.That(Utils.Rng.Next(), Is.EqualTo(random)); CollectionAssert.AreEqual(expected, actual);
            }
        }
        private delegate float MinimumDelegate(ReadOnlySpan<int> Available, bool HasAvailable);
        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)]
        public void MinimumRangeRetainsLinqFloatingPointSemantics(int Pattern)
        {
            var nan = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc12345));
            var ranges = Pattern == 0 ? Array.Empty<float>() : Pattern == 1 ? new[] { -0f, 0f, 2f } :
                Pattern == 2 ? new[] { 0f, -0f, 2f } : Pattern == 3 ? new[] { nan, 1f, 2f } :
                Pattern == 4 ? new[] { 2f, nan, 1f } : new[] { float.PositiveInfinity, float.NegativeInfinity, 1f };
            using var scene = new Scene(false, ranges.Length);
            for (var i = 0; i < ranges.Length; i++) scene.Value(i, "Range", ranges[i]);
            var minimum = (MinimumDelegate)typeof(AdaptiveAttackBehaviour).GetMethod("GetLowestRange", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(MinimumDelegate), scene.AI);
            var expected = ranges.Length == 0 ? 24 : ranges.Select(value => value).Min();
            var actual = minimum(Enumerable.Range(0, ranges.Length).ToArray(), true);
            Assert.That(BitConverter.SingleToInt32Bits(actual), Is.EqualTo(BitConverter.SingleToInt32Bits(expected)));
        }
        [TestCase(1, 0)] [TestCase(4, 0)] [TestCase(16, 0)] [TestCase(80, 0)]
        [TestCase(4, 1)] [TestCase(4, 2)] [TestCase(4, 3)]
        public void MeasureActiveTargetUpdates(int Attacks, int Mode)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_ADAPTIVE_AI_BENCHMARK") != "1") Assert.Ignore("Opt-in adaptive AI CPU benchmark");
            const int actors = 128, frames = 8;
            var scenes = new[] { Enumerable.Range(0, actors).Select(_ => new Scene(true, Attacks, Mode != 1)).ToArray(),
                Enumerable.Range(0, actors).Select(_ => new Scene(false, Attacks, Mode != 1)).ToArray() };
            try
            {
                foreach (var group in scenes)
                foreach (var scene in group)
                {
                    if (Mode == 2) scene.AI.ResetTarget();
                    if (Mode == 3) for (var i = 0; i < Attacks; i++) scene.Value(i, "Cooldown", 1f);
                }
                var times = new[] { new double[21], new double[21] }; var bytes = new[] { new long[21], new long[21] };
                for (var sample = -5; sample < 21; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 5 + order) % 2;
                    var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    for (var frame = 0; frame < frames; frame++) foreach (var scene in scenes[variant]) scene.AI.Update();
                    var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                    var allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                    if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = allocated; }
                }
                var ratios = Enumerable.Range(0, 21).Select(i => times[0][i] / times[1][i]).OrderBy(v => v).ToArray();
                foreach (var values in times) Array.Sort(values); foreach (var values in bytes) Array.Sort(values);
                TestContext.Progress.WriteLine($"ADAPTIVE_AI_BENCH actors={actors} attacks={Attacks} mode={Mode} previous_ms={times[0][10]:F6} current_ms={times[1][10]:F6} paired_speedup={ratios[10]:F4} previous_bytes={bytes[0][10]} current_bytes={bytes[1][10]} runtime={Environment.Version}");
            }
            finally { foreach (var group in scenes) foreach (var scene in group) scene.Dispose(); }
        }
    }
}
