using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using BulletSharp;
using Hedra;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Management;
using Hedra.Engine.Player;
using Hedra.Game;
using HedraTests.Player;
using NUnit.Framework;
using Chunk = Hedra.Engine.Generation.ChunkSystem.Chunk;
using Watcher = Hedra.Engine.Generation.ChunkSystem.ChunkWatcher;

namespace HedraTests.Generation
{
    [NonParallelizable]
    public class ChunkWatcherSnapshotTest
    {
        private sealed class PositionPlayer : PlayerMock, IPlayer
        {
            public int Reads;
            public Vector3 Value;
            public RigidBody Body;
            public new Vector3 Position
            {
                get { Reads++; if (Body == null) return Value; var p = Body.WorldTransform.Origin; return new Vector3(p.X, p.Y, p.Z); }
                set => Value = value;
            }
        }
        private sealed class Provider : SimpleWorldProviderMock, IWorldProvider
        {
            public readonly List<string> Events = new List<string>();
            public bool Record = true, Neighbours;
            public Vector2 Shift;
            private WorldBuilder _builder;
            private Chunk _neighbour;
            WorldBuilder IWorldProvider.Builder => _builder ??= new WorldBuilder();
            void IWorldProvider.AddChunkToQueue(Chunk Chunk, ChunkQueueType Type)
            { if (Record) Events.Add($"queue:{Chunk.Position}:{Type}"); }
            public override void RemoveChunk(Chunk Chunk)
            { if (Record) Events.Add("remove:" + Chunk.Position); Set(Chunk, "Disposed", true); }
            public override Chunk GetChunkByOffset(int X, int Z) => Neighbours ? _neighbour ??= Empty(Vector3.Zero, 3) : null;
            public override Vector2 ToChunkSpace(Vector3 Position) => new Vector2(((int)Position.X >> 7) << 7, ((int)Position.Z >> 7) << 7) + Shift;
        }
        private IWorldProvider _world;
        private IGameProvider _game;
        private bool _testing;
        private int _radius;
        private Provider _provider;
        private SimpleGameProviderMock _gameProvider;
        private PositionPlayer _player;
        private static readonly Action<ChunkLoader> UpdateLoader = (Action<ChunkLoader>)typeof(ChunkLoader)
            .GetMethod("UpdateWatchers", BindingFlags.NonPublic | BindingFlags.Instance).CreateDelegate(typeof(Action<ChunkLoader>));
        private static PositionPlayer Player(Vector3 Position)
        {
            var player = (PositionPlayer)FormatterServices.GetUninitializedObject(typeof(PositionPlayer)); player.Value = Position; return player;
        }
        private static void Set(object Target, string Property, object Value)
        {
            var property = Target.GetType().GetProperty(Property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (property.GetSetMethod(true) != null) property.SetValue(Target, Value);
            else property.DeclaringType.GetField("<" + Property + ">k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Target, Value);
        }
        private static Chunk Empty(Vector3 Position, int Mode)
        {
            var chunk = (Chunk)FormatterServices.GetUninitializedObject(typeof(Chunk)); Set(chunk, "Position", Position);
            if (Mode == 2 || Mode == 3) Set(chunk, "BuildedWithStructures", true);
            if (Mode == 3)
            {
                Set(chunk, "IsGenerated", true);
                var landscape = (LandscapeGenerator)FormatterServices.GetUninitializedObject(typeof(LandscapeGenerator));
                typeof(BiomeGenerator).GetProperty("StructuresPlaced").SetValue(landscape, true);
                Set(chunk, "Landscape", landscape);
            }
            if (Mode == 4) Set(chunk, "Disposed", true);
            return chunk;
        }
        private static Watcher Current(Chunk Chunk, int Mode)
        {
            var watcher = new Watcher(Chunk);
            if (Mode != 0) typeof(Watcher).GetField("_generated", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(watcher, true);
            if (Mode == 5) watcher.Dispose(); return watcher;
        }
        private static PreviousChunkWatcher Previous(Chunk Chunk, int Mode)
        {
            var watcher = new PreviousChunkWatcher(Chunk);
            if (Mode != 0) typeof(PreviousChunkWatcher).GetField("_generated", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(watcher, true);
            if (Mode == 5) watcher.Dispose(); return watcher;
        }
        private static ChunkLoader Loader(List<Watcher> Watchers)
        {
            var loader = (ChunkLoader)FormatterServices.GetUninitializedObject(typeof(ChunkLoader));
            typeof(ChunkLoader).GetField("Lock", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(loader, new object());
            typeof(ChunkLoader).GetField("_chunkWatchers", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(loader, Watchers); return loader;
        }
        [SetUp]
        public void Setup()
        {
            _testing = GameSettings.TestingMode; GameSettings.TestingMode = true;
            _world = World.Provider; _game = GameManager.Provider; _radius = GameSettings.ChunkLoaderRadius;
            GameSettings.ChunkLoaderRadius = 32;
            _provider = new Provider(); _player = Player(Vector3.Zero); _gameProvider = new SimpleGameProviderMock { Player = _player };
            World.Provider = _provider; GameManager.Provider = _gameProvider; Executer.Clear();
        }
        [TearDown]
        public void Teardown()
        {
            Executer.Clear(); World.Provider = _world; GameManager.Provider = _game;
            GameSettings.TestingMode = _testing; GameSettings.ChunkLoaderRadius = _radius;
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
        [TestCase(4)] [TestCase(5)] [TestCase(6)] [TestCase(7)]
        public void StationaryAndMovingPassesPreserveOriginalTransitions(int Mode)
        {
            string[] Run(bool Packed)
            {
                var provider = new Provider { Neighbours = Mode == 3 }; World.Provider = provider;
                var chunks = Enumerable.Range(0, 32).Select(i => Empty(new Vector3((i % 8 - 4) * 128, 0, (i / 8 - 2) * 128), Mode)).ToArray();
                if (Mode == 6) foreach (var chunk in chunks) Set(chunk, "Position", new Vector3(12800, 0, -12800));
                if (Mode == 7) foreach (var chunk in chunks) Set(chunk, "Position", new Vector3(float.NaN, 0, 0));
                var previous = Packed ? null : chunks.Select(c => Previous(c, Mode)).ToList();
                var current = Packed ? chunks.Select(c => Current(c, Mode)).ToList() : null;
                for (var i = 0; i < chunks.Length; i++)
                {
                    var id = i;
                    if (Packed) current[i].OnChunkReady += _ => provider.Events.Add("ready:" + id);
                    else previous[i].OnChunkReady += _ => provider.Events.Add("ready:" + id);
                }
                var loader = Packed ? Loader(current) : null;
                for (var pass = 0; pass < 3; pass++)
                {
                    _player.Value = new Vector3(pass * 128 - .5f, 0, -pass * 128 - .5f);
                    try
                    {
                        if (Packed) UpdateLoader(loader);
                        else for (var i = previous.Count - 1; i >= 0; i--)
                        { previous[i]?.Update(); if (previous[i]?.Disposed == true) previous.Remove(previous[i]); }
                    }
                    catch (ArgumentOutOfRangeException e) { provider.Events.Add("throw:" + e.ParamName); }
                    Executer.Update();
                    provider.Events.Add("lod:" + string.Join(",", chunks.Select(c => c.Lod)));
                    provider.Events.Add("disposed:" + string.Join(",", chunks.Select(c => c.Disposed)));
                    provider.Events.Add("healthy:" + string.Join(",", Packed ? current.Select(w => w.IsHealthy) : previous.Select(w => w.IsHealthy)));
                }
                return provider.Events.ToArray();
            }
            CollectionAssert.AreEqual(Run(false), Run(true));
        }

        [Test]
        public void PositionIsReadOncePerActivePassAndFreshOnNextPass()
        {
            var chunks = Enumerable.Range(0, 128).Select(i => Empty(new Vector3(i % 8 * 128, 0, i / 8 * 128), 1)).ToArray();
            var loader = Loader(chunks.Select(c => Current(c, 1)).ToList());
            UpdateLoader(loader); Assert.AreEqual(1, _player.Reads);
            _player.Value = new Vector3(128, 0, -128); UpdateLoader(loader); Assert.AreEqual(2, _player.Reads);
            var direct = Current(chunks[0], 1); direct.Update(); direct.Update(); Assert.AreEqual(4, _player.Reads);
        }
        [Test]
        public void EmptyDisposedNullAndMissingPlayerPassesDoNotReadPosition()
        {
            UpdateLoader(Loader(new List<Watcher>()));
            UpdateLoader(Loader(new List<Watcher> { null, Current(Empty(Vector3.Zero, 4), 4), Current(Empty(Vector3.Zero, 5), 5) }));
            _gameProvider.Player = null; UpdateLoader(Loader(new List<Watcher> { Current(Empty(Vector3.Zero, 1), 1) }));
            Assert.AreEqual(0, _player.Reads);
        }
        [Test]
        public void CallbackMovementAppliesCoherentlyOnTheNextPass()
        {
            var chunks = Enumerable.Range(0, 3).Select(_ => Empty(Vector3.Zero, 2)).ToArray();
            var watchers = chunks.Select(c => Current(c, 2)).ToList();
            watchers[2].OnChunkReady += _ => _player.Value = new Vector3(12800, 0, 0);
            var loader = Loader(watchers); UpdateLoader(loader);
            Assert.AreEqual(1, _player.Reads); Assert.IsFalse(chunks.Any(c => c.Disposed));
            UpdateLoader(loader); Executer.Update(); Assert.IsTrue(chunks.All(c => c.Disposed));
        }
        [Test]
        public void PlayerReplacementInvalidatesThePassSnapshot()
        {
            var replacement = Player(new Vector3(12800, 0, 0));
            var chunks = Enumerable.Range(0, 3).Select(_ => Empty(Vector3.Zero, 2)).ToArray(); var watchers = chunks.Select(c => Current(c, 2)).ToList();
            watchers[2].OnChunkReady += _ => _gameProvider.Player = replacement;
            UpdateLoader(Loader(watchers)); Executer.Update();
            Assert.AreEqual(1, _player.Reads); Assert.AreEqual(1, replacement.Reads);
            Assert.IsFalse(chunks[2].Disposed); Assert.IsTrue(chunks[0].Disposed && chunks[1].Disposed);
        }
        [Test]
        public void WorldReplacementInvalidatesThePassSnapshot()
        {
            var replacement = new Provider { Shift = new Vector2(12800, 0) };
            var chunks = Enumerable.Range(0, 3).Select(_ => Empty(Vector3.Zero, 2)).ToArray(); var watchers = chunks.Select(c => Current(c, 2)).ToList();
            watchers[2].OnChunkReady += _ => World.Provider = replacement;
            UpdateLoader(Loader(watchers)); Executer.Update(); Assert.AreEqual(2, _player.Reads);
            Assert.IsFalse(chunks[2].Disposed); Assert.IsTrue(chunks[0].Disposed && chunks[1].Disposed);
        }

        [TestCase(128, false)] [TestCase(512, false)] [TestCase(1024, false)]
        [TestCase(128, true)] [TestCase(512, true)] [TestCase(1024, true)]
        public void MeasureNativeWatcherPass(int Count, bool Ready)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_WATCHER_BENCHMARK") != "1") Assert.Ignore("Opt-in native Bullet watcher benchmark");
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var shape = new SphereShape(1); using var motion = new DefaultMotionState();
            using var info = new RigidBodyConstructionInfo(0, motion, shape); using var body = new RigidBody(info);
            _player.Body = body; _provider.Record = false;
            var chunks = Enumerable.Range(0, Count).Select(i => Empty(new Vector3((i % 16 - 8) * 128, 0, (i / 16 % 16 - 8) * 128), Ready ? 3 : 1)).ToArray();
            var current = Loader(chunks.Select(c => Current(c, Ready ? 3 : 1)).ToList()); var previous = chunks.Select(c => Previous(c, Ready ? 3 : 1)).ToList();
            if (Ready)
            {
                UpdateLoader(current);
                foreach (var chunk in chunks) { chunk.BuildedCompletely = true; Set(chunk, "BuildedLod", chunk.Lod); }
            }
            const int repeats = 16; var cpu = new[] { new double[21], new double[21] }; var allocated = new[] { new long[21], new long[21] }; var reads = new[] { new int[21], new int[21] };
            for (var sample = -8; sample < 21; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 8 + order) % 2; _player.Reads = 0;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var repeat = 0; repeat < repeats; repeat++)
                    if (variant == 0) for (var i = previous.Count - 1; i >= 0; i--) previous[i].Update(); else UpdateLoader(current);
                var end = Stopwatch.GetTimestamp(); var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (sample >= 0) { cpu[variant][sample] = (end - start) * 1000.0 / Stopwatch.Frequency / repeats; allocated[variant][sample] = bytes / repeats; reads[variant][sample] = _player.Reads / repeats; }
            }
            Assert.IsTrue(reads[0].All(r => r == Count * 2) && reads[1].All(r => r == 1));
            Assert.IsTrue(allocated[0].All(n => n == 0) && allocated[1].All(n => n == 0));
            Array.Sort(cpu[0]); Array.Sort(cpu[1]);
            TestContext.Progress.WriteLine($"WATCHER_BENCH runtime={Environment.Version} count={Count} ready={Ready} previous_ms={cpu[0][10]:R} current_ms={cpu[1][10]:R} previous_reads={reads[0][10]} current_reads={reads[1][10]} allocated=0");
        }
    }
}
