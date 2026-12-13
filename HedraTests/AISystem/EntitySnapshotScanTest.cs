using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using Hedra;
using Hedra.AISystem.Humanoid;
using Hedra.Engine.Core;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.Player;
using Hedra.EntitySystem;
using Hedra.Game;
using Hedra.Numerics;
using Moq;
using NUnit.Framework;
using GameHumanoid = Hedra.Engine.Player.Humanoid;

namespace HedraTests.AISystem
{
    [NonParallelizable]
    public class EntitySnapshotScanTest
    {
        private sealed class Mob : Entity, IEntity
        {
            public Vector3 Location;
            public bool Static, Immune, Invisible;
            public bool InRange = true;
            public Action ReadPosition, Inspect, OnUpdate, OnDraw;
            public int Updates, CriticalUpdates, Draws;
            public new Vector3 Position { get { ReadPosition?.Invoke(); return Location; } set => Location = value; }
            public new bool IsStatic { get { Inspect?.Invoke(); return Static; } }
            public new bool IsImmune => Immune;
            public new bool IsInvisible => Invisible;
            public new bool InUpdateRange => InRange;
            public override void Update() { Updates++; OnUpdate?.Invoke(); }
            public new void UpdateCriticalComponents() { CriticalUpdates++; }
            public override void Draw() { Draws++; OnDraw?.Invoke(); }
        }
        private sealed class ParentHumanoid : GameHumanoid, IHumanoid
        {
            public Vector3 Location;
            public new Vector3 Position { get => Location; set => Location = value; }
        }
        private sealed class ProbeBandit : BanditAIBehaviour
        {
            public ProbeBandit(IHumanoid Parent) : base(Parent) { }
            public IEntity Search(float Radius, IEntity[] Ignore) => FindMobTarget(Radius, Ignore);
            public IEntity LegacySearch(float SearchRadius, IEntity[] Ignore)
            {
                var entities = World.Entities.ToArray();
                for (var i = entities.Length - 1; i > -1; i--)
                {
                    if (entities[i] == Parent || !((entities[i].Position.Xz() - Parent.Position.Xz()).LengthSquared() < SearchRadius * SearchRadius)) continue;
                    if (entities[i].IsStatic || Array.IndexOf(Ignore, entities[i]) != -1 || entities[i] is IPlayer
                        || entities[i] == LocalPlayer.Instance.Companion.Entity || entities[i].IsImmune || entities[i].IsInvisible) continue;
                    return entities[i];
                }
                return null;
            }
        }
        private IWorldProvider _oldWorld;
        private IGameProvider _oldGame;
        private bool _oldPaused, _oldDebugNavMesh;
        private LocalPlayer _player;
        private Dictionary<string, object> _companionState;

        [SetUp]
        public void Setup()
        {
            _oldWorld = World.Provider; _oldGame = GameManager.Provider;
            _oldPaused = GameSettings.Paused; _oldDebugNavMesh = GameSettings.DebugNavMesh;
            _player = (LocalPlayer)FormatterServices.GetUninitializedObject(typeof(LocalPlayer));
            var companion = (CompanionHandler)FormatterServices.GetUninitializedObject(typeof(CompanionHandler));
            _companionState = new Dictionary<string, object> { ["pet"] = null };
            Set(typeof(CompanionHandler), companion, "_state", _companionState);
            Set(typeof(LocalPlayer), _player, "<Companion>k__BackingField", companion);
            Set(typeof(Entity), _player, "<Physics>k__BackingField", new Mock<IPhysicsComponent>().Object);
            Set(typeof(Entity), _player, "_components", new List<IComponent<IEntity>>());
            Set(typeof(LocalPlayer), _player, "<Map>k__BackingField", FormatterServices.GetUninitializedObject(typeof(Hedra.Engine.Player.MapSystem.Map)));
            GameManager.Provider = new SimpleGameProviderMock { Player = _player };
            GameSettings.Paused = false; GameSettings.DebugNavMesh = false;
            World.Provider = new WorldProvider();
        }
        [TearDown]
        public void Teardown()
        {
            World.Provider = _oldWorld; GameManager.Provider = _oldGame;
            GameSettings.Paused = _oldPaused; GameSettings.DebugNavMesh = _oldDebugNavMesh;
        }
        private static void Set(Type Type, object Target, string Field, object Value) => Type.GetField(Field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Target, Value);
        private static Mob NewMob(Vector3 Position)
        {
            var mob = (Mob)FormatterServices.GetUninitializedObject(typeof(Mob));
            mob.Location = Position; mob.InRange = true;
            return mob;
        }
        private static ParentHumanoid NewParent() => (ParentHumanoid)FormatterServices.GetUninitializedObject(typeof(ParentHumanoid));
        private static void LegacyUpdateEntities()
        {
            var entities = World.Entities.ToArray();
            for (var i = entities.Length - 1; i > -1; i--)
            {
                if (entities[i] == GameManager.Player) continue;
                if (GameManager.Player.Companion.Entity == entities[i]) continue;
                var canUpdate = entities[i].InUpdateRange || entities[i].UpdateWhenOutOfRange;
                if (canUpdate && !GameSettings.Paused && !GameManager.IsLoading) entities[i].Update();
                else if (canUpdate && GameSettings.Paused) (entities[i].Model as Hedra.Engine.Sound.IAudible)?.StopSound();
                entities[i].UpdateCriticalComponents();
            }
        }

        [Test]
        public void PublicMobSearchReturnsAndPreservesReverseSelectionAndExclusions()
        {
            var parent = NewParent(); var probe = new ProbeBandit(parent);
            Assert.IsNull(probe.FindMobTarget(64));
            var first = NewMob(Vector3.Zero);
            var last = NewMob(new Vector3(0, 1000, 0));
            var immune = NewMob(Vector3.Zero); immune.Immune = true;
            var invisible = NewMob(Vector3.Zero); invisible.Invisible = true;
            var stationary = NewMob(Vector3.Zero); stationary.Static = true;
            var companion = NewMob(Vector3.Zero); _companionState["pet"] = companion;
            Set(typeof(Entity), _player, "_model", new Mock<BaseUpdatableModel>().Object);
            foreach (var entity in new IEntity[] { parent, first, last, immune, invisible, stationary, companion, _player }) World.AddEntity(entity);
            Assert.AreSame(last, probe.FindMobTarget(64));
            Assert.AreSame(first, probe.Search(64, new[] { last }));
            Assert.IsNull(probe.Search(64, new[] { first, last }));
            Assert.IsNull(probe.FindMobTarget(0));
            foreach (var radius in new[] { 1f, -1f, 64f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                Assert.AreSame(probe.LegacySearch(radius, Array.Empty<IEntity>()), probe.FindMobTarget(radius));
            World.RemoveEntity(last);
            Assert.AreSame(first, probe.FindMobTarget(64));
        }

        [Test]
        public void TargetPredicatesRetainTheirEvaluationOrderAndStrictPlanarRadius()
        {
            var parent = NewParent(); var probe = new ProbeBandit(parent);
            var outside = NewMob(new Vector3(64, 0, 0));
            outside.Inspect = () => Assert.Fail("Flags must not be inspected for an out-of-radius candidate");
            World.AddEntity(outside);
            Assert.IsNull(probe.FindMobTarget(64));
            outside.Location = new Vector3(float.NaN, 0, 0);
            Assert.IsNull(probe.FindMobTarget(64));
            outside.Location = new Vector3(float.PositiveInfinity, 0, 0);
            Assert.IsNull(probe.FindMobTarget(float.PositiveInfinity));
            outside.Location = new Vector3(63, float.PositiveInfinity, 0);
            outside.Inspect = null;
            Assert.AreSame(outside, probe.FindMobTarget(64));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void TargetSearchRetainsCapturedMembershipWhenPositionGettersMutateIt(bool Legacy, bool CustomProvider)
        {
            var first = NewMob(Vector3.Zero); var trigger = NewMob(new Vector3(1000)); var added = NewMob(Vector3.Zero);
            var list = new List<IEntity> { first, trigger };
            if (CustomProvider)
            {
                var provider = new Mock<IWorldProvider>();
                provider.SetupGet(p => p.Entities).Returns(list.AsReadOnly());
                World.Provider = provider.Object;
            }
            else foreach (var entity in list) World.AddEntity(entity);
            trigger.ReadPosition = () =>
            {
                trigger.ReadPosition = null;
                if (CustomProvider) { list.Remove(first); list.Add(added); }
                else { World.RemoveEntity(first); World.AddEntity(added); }
            };
            var probe = new ProbeBandit(NewParent());
            Assert.AreSame(first, Legacy ? probe.LegacySearch(64, Array.Empty<IEntity>()) : probe.FindMobTarget(64));
            Assert.AreSame(added, probe.FindMobTarget(64));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EntityUpdatesKeepReverseOrderAndCurrentSnapshotAcrossNestedUpdates(bool Legacy)
        {
            var first = NewMob(Vector3.Zero); var trigger = NewMob(Vector3.Zero); var added = NewMob(Vector3.Zero);
            var companion = NewMob(Vector3.Zero); _companionState["pet"] = companion;
            World.AddEntity(_player); World.AddEntity(companion); World.AddEntity(first); World.AddEntity(trigger);
            var events = new List<string>();
            first.OnUpdate = () => events.Add("first");
            added.OnUpdate = () => events.Add("added");
            trigger.OnUpdate = () =>
            {
                events.Add("trigger");
                trigger.OnUpdate = () => events.Add("nested-trigger");
                World.RemoveEntity(first); World.AddEntity(added);
                if (Legacy) LegacyUpdateEntities(); else BackgroundUpdater.UpdateEntities();
            };
            if (Legacy) LegacyUpdateEntities(); else BackgroundUpdater.UpdateEntities();
            CollectionAssert.AreEqual(new[] { "trigger", "nested-trigger", "added", "first" }, events);
            Assert.AreEqual(1, first.Updates); Assert.AreEqual(1, first.CriticalUpdates);
            Assert.AreEqual(2, trigger.Updates); Assert.AreEqual(2, trigger.CriticalUpdates);
            Assert.AreEqual(1, added.Updates); Assert.AreEqual(1, added.CriticalUpdates);
            Assert.AreEqual(0, companion.Updates); Assert.AreEqual(0, companion.CriticalUpdates);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void EntityUpdatesRetainPauseLoadingAndOutOfRangeRules(bool Paused, bool Loading)
        {
            var inRange = NewMob(Vector3.Zero);
            var outOfRange = NewMob(Vector3.Zero); outOfRange.InRange = false;
            var forced = NewMob(Vector3.Zero); forced.InRange = false; forced.UpdateWhenOutOfRange = true;
            foreach (var entity in new[] { inRange, outOfRange, forced }) World.AddEntity(entity);
            var provider = new Mock<IGameProvider>();
            provider.SetupProperty(p => p.Player, _player);
            provider.SetupGet(p => p.IsLoading).Returns(Loading);
            GameManager.Provider = provider.Object;
            GameSettings.Paused = Paused;
            BackgroundUpdater.UpdateEntities();
            Assert.AreEqual(!Paused && !Loading ? 1 : 0, inRange.Updates);
            Assert.AreEqual(!Paused && !Loading ? 1 : 0, forced.Updates);
            Assert.AreEqual(0, outOfRange.Updates);
            Assert.AreEqual(1, inRange.CriticalUpdates);
            Assert.AreEqual(1, outOfRange.CriticalUpdates);
            Assert.AreEqual(1, forced.CriticalUpdates);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LocalPlayerDrawKeepsItsSnapshotAndDrawsTheCompanionOutsideTheRadius(bool CustomProvider)
        {
            var first = NewMob(Vector3.Zero); var trigger = NewMob(Vector3.Zero); var added = NewMob(Vector3.Zero);
            var far = NewMob(new Vector3(1000)); var companion = NewMob(new Vector3(1000));
            _companionState["pet"] = companion;
            var list = new List<IEntity> { _player, first, trigger, far, companion };
            if (CustomProvider)
            {
                var provider = new Mock<IWorldProvider>();
                provider.SetupGet(p => p.Entities).Returns(list.AsReadOnly());
                World.Provider = provider.Object;
            }
            else foreach (var entity in list) World.AddEntity(entity);
            trigger.OnDraw = () =>
            {
                trigger.OnDraw = null;
                if (CustomProvider) { list.Remove(first); list.Add(added); }
                else { World.RemoveEntity(first); World.AddEntity(added); }
            };
            _player.Draw();
            Assert.AreEqual(1, first.Draws); Assert.AreEqual(1, trigger.Draws);
            Assert.AreEqual(1, companion.Draws); Assert.AreEqual(0, far.Draws); Assert.AreEqual(0, added.Draws);
            _player.Draw();
            Assert.AreEqual(1, first.Draws); Assert.AreEqual(2, trigger.Draws);
            Assert.AreEqual(2, companion.Draws); Assert.AreEqual(0, far.Draws); Assert.AreEqual(1, added.Draws);
        }

        [TestCase(128, 0, false)]
        [TestCase(512, 0, false)]
        [TestCase(2048, 0, false)]
        [TestCase(512, 1, false)]
        [TestCase(2048, 1, false)]
        [TestCase(2048, 2, false)]
        [TestCase(512, 0, true)]
        [TestCase(2048, 0, true)]
        public void MeasureTargetSearch(int Entities, int Scenario, bool Churn)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_ENTITY_SCAN_BENCHMARK") != "1") Assert.Ignore("Opt-in target-selection CPU benchmark");
            for (var i = 0; i < Entities; i++)
            {
                var mob = NewMob(Scenario == 1 ? new Vector3(1000) : Vector3.Zero);
                mob.Static = Scenario == 2 || (Scenario == 0 && i != Entities - 1);
                World.AddEntity(mob);
            }
            var probes = Enumerable.Range(0, 64).Select(_ => new ProbeBandit(NewParent())).ToArray();
            var ignore = Array.Empty<IEntity>();
            var temporary = NewMob(Vector3.Zero);
            var found = new int[2];
            Measure("ENTITY_TARGET_BENCH", $"entities={Entities} scenario={Scenario} churn={Churn} searches_per_frame=64", variant =>
            {
                if (Churn) { World.AddEntity(temporary); World.RemoveEntity(temporary); }
                for (var i = 0; i < probes.Length; i++)
                    if ((variant == 0 ? probes[i].LegacySearch(64, ignore) : probes[i].Search(64, ignore)) != null) found[variant]++;
            });
            Assert.AreEqual(found[0], found[1]);
        }

        [TestCase(128)]
        [TestCase(512)]
        [TestCase(2048)]
        public void MeasureEntityUpdates(int Entities)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_ENTITY_SCAN_BENCHMARK") != "1") Assert.Ignore("Opt-in update-dispatch CPU benchmark");
            for (var i = 0; i < Entities; i++) World.AddEntity(NewMob(Vector3.Zero));
            Measure("ENTITY_UPDATE_SCAN_BENCH", $"entities={Entities}", variant =>
            {
                if (variant == 0) LegacyUpdateEntities(); else BackgroundUpdater.UpdateEntities();
            });
            foreach (var mob in World.Entities.Cast<Mob>())
            {
                Assert.Greater(mob.Updates, 0);
                Assert.AreEqual(mob.Updates, mob.CriticalUpdates);
            }
        }
        private static void Measure(string Name, string Details, Action<int> Frame)
        {
            const int frames = 64;
            var times = new[] { new double[15], new double[15] };
            var allocations = new[] { new long[15], new long[15] };
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (order + (sample & 1)) & 1;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++) Frame(variant);
                if (sample < 0) continue;
                times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            for (var variant = 0; variant < 2; variant++)
            {
                Array.Sort(times[variant]);
                TestContext.Progress.WriteLine($"{Name} {Details} legacy={variant == 0} median_frame_ms={times[variant][7]:F6} allocated_per_frame={allocations[variant].Average():F0}");
            }
        }
    }
}
