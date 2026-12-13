using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using BulletSharp;
using Hedra;
using Hedra.Engine.Bullet;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.Rendering;
using Hedra.Framework;
using NUnit.Framework;
using BulletVector = BulletSharp.Math.Vector3;
using GameShape = Hedra.Engine.PhysicsSystem.CollisionShape;

namespace HedraTests.PhysicsSystem
{
    [NonParallelizable]
    public class ChunkCollisionPublicationTest
    {
        private Dictionary<FieldInfo, object> _previous;
        private IWorldProvider _world;
        private static FieldInfo Field(string Name) => typeof(BulletPhysics).GetField(Name,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static T State<T>(string Name) => (T)Field(Name).GetValue(null);
        private static object Sync => State<object>("_bulletLock");
        private static Dictionary<Vector2, RigidBody[]> Chunks => State<Dictionary<Vector2, RigidBody[]>>("_chunkBodies");
        private static Dictionary<Vector2, object> Pending => State<Dictionary<Vector2, object>>("_pendingChunkBuilds");

        [SetUp]
        public void Setup()
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            _previous = typeof(BulletPhysics).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(f => !f.IsLiteral && !f.IsInitOnly).ToDictionary(f => f, f => f.GetValue(null));
            foreach (var field in _previous.Keys)
                if (typeof(Delegate).IsAssignableFrom(field.FieldType)) field.SetValue(null, null);
            _world = World.Provider; World.Provider = new SimpleWorldProviderMock();
            BulletPhysics.Load(); BulletPhysics.UsedBytes = 0;
            Field("<ObjectsInSimulation>k__BackingField").SetValue(null, 0);
        }

        [TearDown]
        public void Cleanup()
        {
            foreach (var offset in Chunks.Keys.ToArray()) BulletPhysics.RemoveChunk(offset);
            foreach (var body in State<List<RigidBody>>("_bodies").ToArray()) BulletPhysics.RemoveAndDispose(body);
            var world = State<DiscreteDynamicsWorld>("_dynamicsWorld");
            world.DebugDrawer.Dispose(); world.Dispose();
            State<CollisionDispatcher>("_dispatcher").Dispose(); State<DbvtBroadphase>("_broadphase").Dispose();
            foreach (var pair in _previous) pair.Key.SetValue(null, pair.Value);
            World.Provider = _world;
        }

        private sealed class Input : IDisposable
        {
            public readonly ResizableHeapAllocator Arena = new ResizableHeapAllocator(Allocator.Megabyte * 32, 128);
            public readonly NativeVertexData Mesh;
            public Input(int Side = 16, float Height = 2)
            {
                Mesh = new NativeVertexData(Arena);
                for (var z = 0; z <= Side; z++)
                for (var x = 0; x <= Side; x++) Mesh.Vertices.Add(new Vector3(x - Side * .5f, Height, z - Side * .5f));
                for (var z = 0; z < Side; z++)
                for (var x = 0; x < Side; x++)
                {
                    var a = (uint)(z * (Side + 1) + x); var b = a + (uint)Side + 1;
                    Mesh.Indices.Add(a); Mesh.Indices.Add(b); Mesh.Indices.Add(a + 1);
                    Mesh.Indices.Add(a + 1); Mesh.Indices.Add(b); Mesh.Indices.Add(b + 1);
                }
            }
            public void InterceptCount(Action Probe)
            {
                var indices = new ProbedIndices(Arena, Mesh.Indices.ToArray()) { Probe = Probe };
                Mesh.Indices.Dispose();
                typeof(NativeVertexData).GetField("<Indices>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(Mesh, indices);
            }
            public void Dispose() { Mesh.Dispose(); Assert.IsTrue(Arena.IsEmpty); Arena.Dispose(); }
        }

        // A custom collection intercepts the existing public native submission
        // boundary. No test hooks or artificial waits exist in production code.
        private sealed class ProbedIndices : NativeList<uint>, ICollection<uint>
        {
            public Action Probe;
            public ProbedIndices(IAllocator Arena, uint[] Values) : base(Arena, Values) { }
            int ICollection<uint>.Count { get { Interlocked.Exchange(ref Probe, null)?.Invoke(); return Count; } }
        }

        private static void Add(Input Input, Vector2 Offset = default, GameShape[] Props = null) =>
            BulletPhysics.AddChunk(Offset, Input.Mesh, Props ?? Array.Empty<GameShape>(), new[] { Offset });

        private static GameShape[] Props(bool Include) => Include ? new[] {
            new Hedra.Engine.PhysicsSystem.BoneBox(0, new[] {
                new Vector3(-1, 4, -1), new Vector3(1, 4, -1), new Vector3(-1, 4, 1), new Vector3(1, 4, 1),
                new Vector3(-1, 6, -1), new Vector3(1, 6, -1), new Vector3(-1, 6, 1), new Vector3(1, 6, 1)
            }).ToShape()
        } : Array.Empty<GameShape>();

        private static void Ray()
        {
            var from = new BulletVector(0, 20, 0); var to = new BulletVector(0, -20, 0);
            using var callback = new ClosestRayResultCallback(ref from, ref to);
            BulletPhysics.Raycast(ref from, ref to, callback);
        }

        private static float Height(RigidBody Body)
        {
            var shape = (BvhTriangleMeshShape)Body.CollisionShape;
            var mesh = ((TriangleIndexVertexArray)shape.MeshInterface).IndexedMeshArray[0];
            var value = new float[3]; Marshal.Copy(mesh.VertexBase, value, 0, 3); return value[1];
        }

        [Test]
        public void NativePreparationDoesNotHoldTheWorldLock()
        {
            using var input = new Input(); var inspected = false;
            input.InterceptCount(() => { inspected = true; Assert.IsFalse(Monitor.IsEntered(Sync)); });
            Add(input); Assert.IsTrue(inspected);
            Assert.AreEqual(1, Chunks.Count); Assert.AreEqual(1, BulletPhysics.RigidbodyCount); Assert.Zero(Pending.Count);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void QueriesAndRemovalProceedWhilePreparationIsPaused(bool ExistingChunk, bool IncludeProps)
        {
            var props = Props(IncludeProps);
            using var old = new Input(8, 7); if (ExistingChunk) Add(old, default, props);
            using var input = new Input();
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            input.InterceptCount(() => { entered.Set(); if (!release.Wait(10000)) throw new TimeoutException(); });
            var build = Task.Run(() => Add(input, default, props));
            Task query = null, removal = null;
            try
            {
                Assert.IsTrue(entered.Wait(5000), "preparation reached the native boundary");
                query = Task.Run(Ray); Assert.IsTrue(query.Wait(1000), "query completed before preparation resumed");
                removal = Task.Run(() => BulletPhysics.RemoveChunk(Vector2.Zero));
                Assert.IsTrue(removal.Wait(1000), "removal completed before preparation resumed");
            }
            finally { release.Set(); Assert.IsTrue(build.Wait(10000)); query?.Wait(); removal?.Wait(); }
            Assert.Zero(Chunks.Count); Assert.Zero(Pending.Count); Assert.Zero(BulletPhysics.RigidbodyCount);
            Assert.Zero(BulletPhysics.UsedBytes);
        }

        [Test]
        public void NewerBuildWinsEvenWhenTheOlderBuildFinishesLast()
        {
            using var input = new Input(16, 2); using var newer = new Input(16, 8);
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            input.InterceptCount(() => { entered.Set(); if (!release.Wait(10000)) throw new TimeoutException(); });
            var old = Task.Run(() => Add(input)); Task next = null;
            try
            {
                Assert.IsTrue(entered.Wait(5000)); next = Task.Run(() => Add(newer));
                Assert.IsTrue(next.Wait(5000)); Assert.AreEqual(8, Height(Chunks[Vector2.Zero][0]));
            }
            finally { release.Set(); Assert.IsTrue(old.Wait(10000)); next?.Wait(); }
            Assert.AreEqual(8, Height(Chunks[Vector2.Zero][0]));
            Assert.AreEqual(1, BulletPhysics.RigidbodyCount); Assert.Zero(Pending.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedPreparationKeepsExistingCollisionAndAllowsRetry(bool AfterTerrainBody)
        {
            using var old = new Input(8, 7); Add(old);
            using var input = new Input(8, 2);
            if (AfterTerrainBody)
                Assert.Throws<NullReferenceException>(() => BulletPhysics.AddChunk(Vector2.Zero, input.Mesh, null, new[] { Vector2.Zero }));
            else
            {
                input.InterceptCount(() => throw new InvalidOperationException("submission failed"));
                Assert.Throws<InvalidOperationException>(() => Add(input));
            }
            Assert.AreEqual(7, Height(Chunks[Vector2.Zero][0])); Assert.Zero(Pending.Count);
            Assert.AreEqual(1, BulletPhysics.RigidbodyCount);
            Add(input); Assert.AreEqual(2, Height(Chunks[Vector2.Zero][0])); Assert.Zero(Pending.Count);
        }

        [TestCase(2)]
        [TestCase(4)]
        public void IndependentChunksBuildAndReplaceConcurrently(int Workers)
        {
            Parallel.For(0, Workers, worker => {
                using var input = new Input(32, worker + 2);
                for (var iteration = 0; iteration < 16; iteration++) Add(input, new Vector2(worker * 128, 0));
            });
            Assert.AreEqual(Workers, Chunks.Count); Assert.AreEqual(Workers, BulletPhysics.RigidbodyCount);
            Assert.Zero(Pending.Count);
            for (var worker = 0; worker < Workers; worker++)
                Assert.AreEqual(worker + 2, Height(Chunks[new Vector2(worker * 128, 0)][0]));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PublishedTerrainRetainsRayHitsAndSimulationRegistration(bool IncludeProps)
        {
            var props = Props(IncludeProps);
            using var input = new Input(16, 2); Add(input, default, props);
            Assert.AreEqual(IncludeProps ? 2 : 1, BulletPhysics.RigidbodyCount);
            Assert.AreEqual(input.Mesh.Vertices.Count * 12 + input.Mesh.Indices.Count * 4 + props.Sum(s => s.SizeInBytes),
                BulletPhysics.UsedBytes);
            var collision = new BoxShape(1);
            using var construction = new RigidBodyConstructionInfo(1, new DefaultMotionState(), collision);
            var actor = new RigidBody(construction);
            actor.Translate(new BulletVector(0, 20, 0));
            BulletPhysics.Add(actor, new PhysicsObjectInformation {
                Group = CollisionFilterGroups.CharacterFilter, Mask = CollisionFilterGroups.AllFilter
            });
            BulletPhysics.Update(0);
            Assert.IsTrue(((PhysicsObjectInformation)Chunks[Vector2.Zero][0].UserObject).IsInSimulation);
            var from = new BulletVector(0, 10, 0); var to = new BulletVector(0, -10, 0);
            using var callback = new ClosestRayResultCallback(ref from, ref to) {
                CollisionFilterMask = (int)BulletPhysics.TerrainFilter
            };
            BulletPhysics.Raycast(ref from, ref to, callback);
            Assert.IsTrue(callback.HasHit); Assert.AreEqual(2, callback.HitPointWorld.Y, .00001);
            if (IncludeProps)
            {
                using var propHit = new ClosestRayResultCallback(ref from, ref to) {
                    CollisionFilterMask = (int)CollisionFilterGroups.StaticFilter
                };
                BulletPhysics.Raycast(ref from, ref to, propHit);
                Assert.IsTrue(propHit.HasHit); Assert.AreEqual(6, propHit.HitPointWorld.Y, .00001);
            }
            BulletPhysics.RemoveChunk(Vector2.Zero); Assert.Zero(Chunks.Count);
            BulletPhysics.RemoveAndDispose(actor); collision.Dispose(); Assert.Zero(BulletPhysics.ObjectsInSimulation);
        }

        [Test]
        public void ParallelReplacementCoexistsWithActiveSimulationAndRayQueries()
        {
            using var initial = new Input(32, 2); Add(initial);
            var collision = new BoxShape(1);
            using var construction = new RigidBodyConstructionInfo(1, new DefaultMotionState(), collision);
            var actor = new RigidBody(construction) {
                CollisionFlags = CollisionFlags.KinematicObject,
                ActivationState = ActivationState.DisableDeactivation
            };
            actor.Translate(new BulletVector(0, 20, 0));
            BulletPhysics.Add(actor, new PhysicsObjectInformation {
                Group = CollisionFilterGroups.CharacterFilter, Mask = CollisionFilterGroups.AllFilter
            });
            BulletPhysics.Update(1f / 90);
            var builds = Task.Run(() => Parallel.For(0, 4, worker => {
                using var input = new Input(32, worker + 2);
                for (var i = 0; i < 32; i++) Add(input, new Vector2(worker * 128, 0));
            }));
            var ticks = 0; var hits = 0;
            try
            {
                do
                {
                    BulletPhysics.Update(1f / 90);
                    var hit = BulletPhysics.Raycast(new BulletVector(0, 10, 0), new BulletVector(0, -10, 0),
                        BulletPhysics.TerrainFilter);
                    if (hit.HasHit) { hits++; Assert.AreEqual(2, hit.HitPointWorld.Y, .00001); }
                    ticks++; Thread.Sleep(1);
                } while (!builds.IsCompleted && ticks < 10000);
                Assert.IsTrue(builds.Wait(10000)); Assert.Greater(hits, 0);
                Assert.AreEqual(4, Chunks.Count); Assert.Zero(Pending.Count);
                TestContext.Progress.WriteLine($"CHUNK_COLLISION_ACTIVE_CHECK builds=128 simulation_ticks={ticks} terrain_hits={hits}");
            }
            finally
            {
                Assert.IsTrue(builds.Wait(10000));
                BulletPhysics.RemoveAndDispose(actor); collision.Dispose();
            }
        }

        private static (double Milliseconds, double[] Probes) BuildBatch(int Workers, bool Serialized)
        {
            const int jobs = 12;
            var inputs = Enumerable.Range(0, Workers).Select(i => new Input(64, i + 2)).ToArray();
            var threads = new Thread[Workers]; var errors = new Exception[Workers]; var ends = new long[Workers];
            using var ready = new CountdownEvent(Workers); using var done = new CountdownEvent(Workers);
            using var go = new ManualResetEventSlim();
            var sync = Sync;
            for (var worker = 0; worker < Workers; worker++)
            {
                var index = worker;
                BulletPhysics.RemoveChunk(new Vector2(index * 128, 0));
                threads[index] = new Thread(() => {
                    ready.Signal(); go.Wait();
                    try
                    {
                        for (var job = 0; job < jobs; job++)
                        {
                            if (Serialized)
                            {
                                // Recreate the previous AddChunk lock scope around
                                // the same current construction/publication code.
                                lock (sync) Add(inputs[index], new Vector2(index * 128, 0));
                            }
                            else Add(inputs[index], new Vector2(index * 128, 0));
                        }
                    }
                    catch (Exception error) { errors[index] = error; }
                    finally { ends[index] = Stopwatch.GetTimestamp(); done.Signal(); }
                }) { IsBackground = true };
                threads[index].Start();
            }
            Assert.IsTrue(ready.Wait(10000));
            var from = new BulletVector(0, 20, 0); var to = new BulletVector(0, -20, 0);
            using var callback = new ClosestRayResultCallback(ref from, ref to);
            var probes = new List<double>();
            var start = Stopwatch.GetTimestamp(); go.Set();
            while (!done.IsSet)
            {
                var query = Stopwatch.GetTimestamp(); BulletPhysics.Raycast(ref from, ref to, callback);
                probes.Add((Stopwatch.GetTimestamp() - query) * 1000.0 / Stopwatch.Frequency);
                Thread.Sleep(1); // A periodic query, rather than saturating the world lock.
            }
            foreach (var thread in threads) Assert.IsTrue(thread.Join(10000));
            var elapsed = (ends.Max() - start) * 1000.0 / Stopwatch.Frequency;
            try
            {
                foreach (var error in errors) if (error != null) throw new AggregateException(error);
                Assert.AreEqual(Workers, Chunks.Count); Assert.Zero(Pending.Count);
                Assert.Zero(BulletPhysics.ObjectsInSimulation); Assert.IsFalse(callback.HasHit);
                return (elapsed, probes.ToArray());
            }
            finally { foreach (var input in inputs) input.Dispose(); }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        public void MeasureParallelChunkBuildsAndQueryBlocking(int Workers)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_CHUNK_COLLISION_BENCHMARK") != "1")
                Assert.Ignore("Opt-in native chunk build/periodic world-query contention benchmark; no game/window");
            var times = new[] { new double[15], new double[15] };
            var probes = new[] { new List<double>(), new List<double>() };
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2;
                var result = BuildBatch(Workers, variant == 0);
                if (sample >= 0) { times[variant][sample] = result.Milliseconds; probes[variant].AddRange(result.Probes); }
            }
            var ratios = new double[15];
            for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
            Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]);
            foreach (var probe in probes) probe.Sort();
            double P95(List<double> Values) => Values[(int)Math.Ceiling(Values.Count * .95) - 1];
            TestContext.Progress.WriteLine($"CHUNK_COLLISION_BENCH workers={Workers} jobs_per_worker=12 triangles_per_chunk=8192 previous_batch_ms={times[0][7]:F6} current_batch_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_query_p95_ms={P95(probes[0]):F6} current_query_p95_ms={P95(probes[1]):F6} previous_probes={probes[0].Count} current_probes={probes[1].Count}");
        }
    }
}
