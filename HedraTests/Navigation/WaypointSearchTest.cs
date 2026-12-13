using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Hedra.Engine.Scenes;
using NUnit.Framework;

namespace HedraTests.Navigation
{
    [NonParallelizable]
    public class WaypointSearchTest
    {
        private sealed class FilterGraph : WaypointGraph
        {
            public Waypoint Nearest(Vector3 Point, Func<Waypoint, bool> Filter, out float Distance) => GetNearestVertex(Point, Filter, out Distance);
        }
        private sealed class LegacyFilterGraph : LegacyWaypointGraph
        {
            public Waypoint Nearest(Vector3 Point, Func<Waypoint, bool> Filter, out float Distance) => GetNearestVertex(Point, Filter, out Distance);
        }
        private sealed class RetainedGrid : WaypointGrid
        {
            public RetainedGrid() : base(2, 2) { }
            public override void Clear() { }
        }
        private sealed class LegacyRetainedGrid : LegacyWaypointGrid
        {
            public LegacyRetainedGrid() : base(2, 2) { }
            public override void Clear() { }
        }
        private static Waypoint W(float X, float Y = 0, float Z = 0) => new Waypoint { Position = new Vector3(X, Y, Z) };
        private static int[] Bits(IEnumerable<Waypoint> Points) => Points.SelectMany(p => new[]
        {
            BitConverter.SingleToInt32Bits(p.Position.X), BitConverter.SingleToInt32Bits(p.Position.Y), BitConverter.SingleToInt32Bits(p.Position.Z)
        }).ToArray();
        private static void SamePath(LegacyWaypointGraph Expected, WaypointGraph Actual, Waypoint Source, Waypoint Target)
        {
            var expected = Expected.GetShortestPath(Source, Target, out var expectedReach);
            var actual = Actual.GetShortestPath(Source, Target, out var actualReach);
            Assert.AreEqual(expectedReach, actualReach);
            CollectionAssert.AreEqual(Bits(expected), Bits(actual));
        }
        private static void SameGraph(LegacyWaypointGraph Expected, WaypointGraph Actual)
        {
            CollectionAssert.AreEqual(Bits(Expected.Vertices), Bits(Actual.Vertices));
            foreach (var vertex in Expected.Vertices)
                CollectionAssert.AreEqual(Bits(Expected.Adjacent(vertex)), Bits(Actual.Adjacent(vertex)));
        }

        private static void SameResultOrFailure<T>(Func<T> Expected, Func<T> Actual, Action<T, T> Compare)
        {
            T expected = default, actual = default; Exception oldError = null, newError = null;
            try { expected = Expected(); } catch (Exception ex) { oldError = ex; }
            try { actual = Actual(); } catch (Exception ex) { newError = ex; }
            Assert.AreEqual(oldError?.GetType(), newError?.GetType());
            if (oldError == null) Compare(expected, actual);
        }

        private static void SameGraphIncludingLookupFailures(LegacyWaypointGraph Expected, WaypointGraph Actual)
        {
            CollectionAssert.AreEqual(Bits(Expected.Vertices), Bits(Actual.Vertices));
            foreach (var vertex in Expected.Vertices)
                SameResultOrFailure(() => Expected.Adjacent(vertex), () => Actual.Adjacent(vertex),
                    (old, current) => CollectionAssert.AreEqual(Bits(old), Bits(current)));
        }

        [Test]
        public void RebuildRetainsCustomClearOverridesAndPreexistingInsertionOrder()
        {
            var actual = new RetainedGrid(); var expected = new LegacyRetainedGrid();
            actual.AddVertex(W(2, 0, 2)); expected.AddVertex(W(2, 0, 2));
            actual.Rebuild(Vector3.Zero, 2); expected.Rebuild(Vector3.Zero, 2);
            SameGraph(expected, actual);
            SamePath(expected, actual, W(0), W(2, 0, 2));
        }

        [TestCase(5, 4)]
        [TestCase(16, 16)]
        public void GridRebuildsBlocksAndRelinksMatchOriginalOrderAndPaths(int Width, int Height)
        {
            var actual = new WaypointGrid(Width, Height); var expected = new LegacyWaypointGrid(Width, Height);
            var scales = new[] { 2f, -2f, 0f, float.Epsilon, 2f, .25f };
            for (var rebuild = 0; rebuild < scales.Length; rebuild++)
            {
                var center = rebuild == 4 ? new Vector3(1e20f) : new Vector3(-30 + rebuild, 7, 20 - rebuild);
                actual.Rebuild(center, scales[rebuild]); expected.Rebuild(center, scales[rebuild]);
                SameGraph(expected, actual);
                for (var y = 0; y < Height; y++)
                {
                    var cell = new Vector2(Width / 2, y);
                    actual.UnlinkVertex(cell); expected.UnlinkVertex(cell);
                }
                SameGraph(expected, actual);
                for (var y = 0; y < Height; y += 2)
                {
                    var cell = new Vector2(Width / 2, y);
                    actual.LinkVertex(cell); expected.LinkVertex(cell);
                }
                SameGraph(expected, actual);
                for (var query = 0; query < 24; query++)
                {
                    var origin = center + new Vector3(query % Width, 0, query % Height);
                    var target = center + new Vector3(Width * 2 - query % Width, 0, Height * 2 - query % Height);
                    var source = expected.GetNearestVertex(origin); var destination = expected.GetNearestVertex(target);
                    CollectionAssert.AreEqual(Bits(new[] { source, destination }), Bits(new[] { actual.GetNearestVertex(origin), actual.GetNearestVertex(target) }));
                    SamePath(expected, actual, source, destination);
                }
            }
        }

        [TestCase(0)]
        [TestCase(8341)]
        public void RandomGraphMutationsPreserveBfsTiesAndAdjacencyHoleReuse(int Seed)
        {
            var actual = new WaypointGraph(); var expected = new LegacyWaypointGraph(); var random = new Random(Seed);
            var vertices = Enumerable.Range(0, 40).Select(i => W(i % 8, i % 3, i / 8)).ToArray();
            foreach (var vertex in vertices) { actual.AddVertex(vertex); expected.AddVertex(vertex); }
            for (var mutation = 0; mutation < 300; mutation++)
            {
                var a = vertices[random.Next(vertices.Length)]; var b = vertices[random.Next(vertices.Length)];
                if (mutation % 3 == 0) { actual.RemoveEdge(a, b); expected.RemoveEdge(a, b); }
                else { actual.AddEdge(a, b); expected.AddEdge(a, b); }
                if (mutation % 17 != 0) continue;
                SameGraph(expected, actual);
                for (var query = 0; query < 20; query++)
                    SamePath(expected, actual, vertices[random.Next(vertices.Length)], vertices[random.Next(vertices.Length)]);
            }
        }

        [Test]
        public void CopyAndCloneRetainTheirDistinctSharingRulesAcrossClearsAndReuse()
        {
            var actual = new WaypointGraph(); var expected = new LegacyWaypointGraph();
            actual.AddEdge(W(0), W(1)); actual.AddEdge(W(1), W(2));
            expected.AddEdge(W(0), W(1)); expected.AddEdge(W(1), W(2));
            var copy = new WaypointGraph(); copy.Copy(actual);
            var expectedCopy = new LegacyWaypointGraph(); expectedCopy.Copy(expected);
            actual.GetNearestVertex(Vector3.Zero); copy.GetNearestVertex(Vector3.Zero);
            var clone = actual.Clone(); var expectedClone = expected.Clone();
            clone.AddEdge(W(0), W(3)); expectedClone.AddEdge(W(0), W(3));
            SameGraph(expected, actual); SameGraph(expectedClone, clone);
            // A clone's new vertex is visible as a shared neighbor but is absent
            // from the original dictionary. The dictionary search must handle it.
            SamePath(expected, actual, W(0), W(3));
            Assert.Throws<KeyNotFoundException>(() => actual.GetShortestPath(W(0), W(99), out _));
            Assert.Throws<KeyNotFoundException>(() => expected.GetShortestPath(W(0), W(99), out _));
            actual.RemoveEdge(W(0), W(1)); expected.RemoveEdge(W(0), W(1));
            SameGraph(expectedClone, clone);
            actual.Clear(); expected.Clear();
            actual.AddEdge(W(20), W(21)); expected.AddEdge(W(20), W(21));
            SameGraph(expectedCopy, copy); SameGraph(expectedClone, clone);
            SamePath(expectedClone, clone, W(3), W(0));
            var secondClone = clone.Clone(); var secondExpectedClone = expectedClone.Clone();
            clone.Clear(); expectedClone.Clear();
            clone.AddEdge(W(30), W(31)); expectedClone.AddEdge(W(30), W(31));
            SameGraph(secondExpectedClone, secondClone);
            SamePath(expectedClone, clone, W(30), W(31));
            SamePath(expectedCopy, copy, W(20), W(21));
        }

        [Test]
        public void NearestFiltersCaptureMembershipAndCopyInvalidatesSharedVertexSnapshots()
        {
            var actual = new FilterGraph(); var expected = new LegacyFilterGraph();
            foreach (var vertex in new[] { W(0), W(1), W(2) }) { actual.AddVertex(vertex); expected.AddVertex(vertex); }
            var actualCopy = new WaypointGraph(); actualCopy.Copy(actual);
            var expectedCopy = new LegacyWaypointGraph(); expectedCopy.Copy(expected);
            actual.GetNearestVertex(Vector3.One); expected.GetNearestVertex(Vector3.One);
            var a = actual.Nearest(new Vector3(2, 0, 0), point => { if (point == W(0)) { actualCopy.Clear(); actualCopy.AddVertex(W(99)); } return false; }, out var ad);
            var e = expected.Nearest(new Vector3(2, 0, 0), point => { if (point == W(0)) { expectedCopy.Clear(); expectedCopy.AddVertex(W(99)); } return false; }, out var ed);
            CollectionAssert.AreEqual(Bits(new[] { e }), Bits(new[] { a })); Assert.AreEqual(ed, ad);
            Assert.AreEqual(W(99), actual.GetNearestVertex(Vector3.Zero));
            SameGraph(expected, actual);
        }

        [Test]
        public void PathAndPublicSnapshotsPreserveFloatBitsAndIndependentOwnership()
        {
            var minusZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
            var actual = new WaypointGraph(); var expected = new LegacyWaypointGraph();
            var source = W(minusZero, minusZero, minusZero); var middle = W(1, minusZero, 0); var target = W(2, minusZero, minusZero);
            foreach (var graph in new[] { actual }) { graph.AddVertex(W(0)); graph.AddVertex(W(1)); graph.AddVertex(W(2)); graph.AddEdge(source, middle); graph.AddEdge(middle, W(2)); }
            expected.AddVertex(W(0)); expected.AddVertex(W(1)); expected.AddVertex(W(2)); expected.AddEdge(source, middle); expected.AddEdge(middle, W(2));
            SamePath(expected, actual, source, target); SamePath(expected, actual, source, W(0));
            actual.Vertices[0] = W(99); actual.Adjacent(W(0))[0] = W(99);
            var path = actual.GetShortestPath(source, target, out _); path[0] = W(99);
            SameGraph(expected, actual); SamePath(expected, actual, source, target);
            SamePath(expected, actual, W(99), W(99));
            Assert.Throws<KeyNotFoundException>(() => actual.GetShortestPath(W(99), W(2), out _));
            SamePath(expected, actual, W(0), W(99));
        }

        [Test]
        public void ParallelReadOnlySearchesUseIndependentWorkspaces()
        {
            var actual = new WaypointGrid(16, 16); var expected = new LegacyWaypointGrid(16, 16);
            actual.Rebuild(Vector3.One, 2); expected.Rebuild(Vector3.One, 2);
            var vertices = expected.Vertices;
            var paths = Enumerable.Range(0, 64).Select(i => expected.GetShortestPath(vertices[i], vertices[vertices.Length - 1 - i], out _)).ToArray();
            Parallel.For(0, 256, i =>
            {
                var index = i % paths.Length;
                var result = actual.GetShortestPath(vertices[index], vertices[vertices.Length - 1 - index], out var canReach);
                Assert.IsTrue(canReach);
                CollectionAssert.AreEqual(Bits(paths[index]), Bits(result));
            });
        }

        [Test]
        public void IndexedSearchGenerationRolloverDoesNotReuseVisitedMarks()
        {
            var actual = new WaypointGraph(); var expected = new LegacyWaypointGraph();
            actual.AddEdge(W(0), W(1)); actual.AddEdge(W(1), W(2));
            expected.AddEdge(W(0), W(1)); expected.AddEdge(W(1), W(2));
            SamePath(expected, actual, W(0), W(2));
            var pool = typeof(WaypointGraph).GetField("_searchPool", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(actual);
            var search = pool.GetType().GetMethod("GetObject").Invoke(pool, null);
            var visited = (uint[])search.GetType().GetField("Visited").GetValue(search);
            Array.Fill(visited, 1u);
            search.GetType().GetField("_generation", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(search, uint.MaxValue);
            pool.GetType().GetMethod("PutObject").Invoke(pool, new[] { search });
            SamePath(expected, actual, W(0), W(2));
        }

        [Test]
        public void NonfiniteWaypointsAndFinitePathsThroughNanPreserveOriginalBits()
        {
            var nanA = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00001));
            var nanB = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00043));
            var actual = new WaypointGraph(); var expected = new LegacyWaypointGraph();
            actual.AddVertex(W(nanA)); expected.AddVertex(W(nanA));
            foreach (var edge in new[] { (W(0), W(nanB)), (W(nanB), W(2)), (W(2), W(float.PositiveInfinity)) })
            {
                SameResultOrFailure(() => { expected.AddEdge(edge.Item1, edge.Item2); return true; },
                    () => { actual.AddEdge(edge.Item1, edge.Item2); return true; }, (old, current) => Assert.AreEqual(old, current));
                SameGraphIncludingLookupFailures(expected, actual);
            }
            foreach (var endpoints in new[] { (W(0), W(2)), (W(0), W(nanA)), (W(nanA), W(nanA)), (W(0), W(float.PositiveInfinity)) })
                SameResultOrFailure(() => (Path: expected.GetShortestPath(endpoints.Item1, endpoints.Item2, out var reach), Reach: reach),
                    () => (Path: actual.GetShortestPath(endpoints.Item1, endpoints.Item2, out var reach), Reach: reach),
                    (old, current) => { Assert.AreEqual(old.Reach, current.Reach); CollectionAssert.AreEqual(Bits(old.Path), Bits(current.Path)); });
            foreach (var point in new[] { Vector3.Zero, new Vector3(float.NaN), new Vector3(float.PositiveInfinity) })
            {
                var e = expected.GetNearestVertex(point, out var ed);
                var a = actual.GetNearestVertex(point, out var ad);
                CollectionAssert.AreEqual(Bits(new[] { e }), Bits(new[] { a }));
                Assert.AreEqual(ed, ad);
            }
        }

        [Test]
        public void NonfiniteGridFailuresRetainPartialStateAndFiniteRebuildRecovers()
        {
            var actual = new WaypointGrid(3, 2); var expected = new LegacyWaypointGrid(3, 2);
            foreach (var center in new[] { new Vector3(float.NaN), new Vector3(float.PositiveInfinity, 0, 0), Vector3.Zero })
            foreach (var scale in new[] { 2f, float.PositiveInfinity })
            {
                SameResultOrFailure(() => { expected.Rebuild(center, scale); return true; },
                    () => { actual.Rebuild(center, scale); return true; }, (old, current) => Assert.AreEqual(old, current));
                SameGraphIncludingLookupFailures(expected, actual);
                expected.Rebuild(Vector3.One, 2); actual.Rebuild(Vector3.One, 2);
                SameGraph(expected, actual); SamePath(expected, actual, W(1, 1, 1), W(5, 1, 3));
            }
        }

        [Test]
        public void MergingAddingAndClearingDenseGraphsRetainOriginalPublicBehavior()
        {
            var actual = new WaypointGraph(); var expected = new LegacyWaypointGraph();
            var other = new WaypointGraph(); var expectedOther = new LegacyWaypointGraph();
            for (var i = 0; i < 80; i++)
            {
                actual.AddEdge(W(0), W(i)); expected.AddEdge(W(0), W(i));
                other.AddEdge(W(i), W(i + 1)); expectedOther.AddEdge(W(i), W(i + 1));
            }
            actual.AddGraph(other); expected.AddGraph(expectedOther);
            SameGraph(expected, actual); SamePath(expected, actual, W(79), W(80));
            actual.Clear(); expected.Clear();
            actual.AddEdge(W(0), W(1)); expected.AddEdge(W(0), W(1));
            actual.MergeGraph(other, 1); expected.MergeGraph(expectedOther, 1);
            SameGraph(expected, actual); SamePath(expected, actual, W(0), W(80));
            actual.Clear(); expected.Clear();
            actual.AddEdge(W(3), W(4)); expected.AddEdge(W(3), W(4));
            SamePath(expected, actual, W(3), W(4));
        }

        [TestCase(16, 0)]
        [TestCase(32, 0)]
        [TestCase(16, 1)]
        [TestCase(32, 1)]
        [TestCase(16, 2)]
        [TestCase(32, 2)]
        [TestCase(16, 3)]
        [TestCase(32, 3)]
        [TestCase(16, 4)]
        [TestCase(32, 4)]
        [TestCase(16, 5)]
        [TestCase(32, 5)]
        public void MeasureNavigationQueries(int Size, int Lifecycle)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_NAVIGATION_BENCHMARK") != "1") Assert.Ignore("Opt-in headless navigation CPU benchmark");
            var actual = new WaypointGrid(Size, Size);
            var legacy = new LegacyWaypointGrid(Size, Size);
            actual.Rebuild(Vector3.One, 2); legacy.Rebuild(Vector3.One, 2);
            if (Lifecycle == 4) { Block(actual, Size); Block(legacy, Size); }
            var times = new[] { new double[15], new double[15] };
            var allocations = new[] { new long[15], new long[15] };
            var checksums = new int[2];
            const int frames = 4, queries = 32;
            var rebuild = Lifecycle == 1 || Lifecycle == 2 || Lifecycle == 5;
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (order + (sample & 1)) & 1;
                checksums[variant] = 0;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                for (var query = 0; query < queries; query++)
                {
                    var center = rebuild ? new Vector3(frame + query * .25f, 0, frame * .5f) : Vector3.One;
                    if (Lifecycle == 2)
                    {
                        if (variant == 0) legacy = new LegacyWaypointGrid(Size, Size); else actual = new WaypointGrid(Size, Size);
                    }
                    if (rebuild)
                    {
                        if (variant == 0) legacy.Rebuild(center, 2); else actual.Rebuild(center, 2);
                        if (Lifecycle == 5) { if (variant == 0) Block(legacy, Size); else Block(actual, Size); }
                    }
                    var origin = center + new Vector3(query % 3, 0, query % 5);
                    var target = center + new Vector3(Size * 2 - 3 - query % 5, 0, Size * 2 - 3 - query % 3);
                    Vector2[] path; bool reachable;
                    if (variant == 0)
                    {
                        var graph = Lifecycle == 3 ? legacy.Clone() : legacy;
                        var source = graph.GetNearestVertex(origin); var destination = graph.GetNearestVertex(target);
                        path = graph.GetShortestPath(source, destination, out reachable).Select(w => new Vector2(w.Position.X, w.Position.Z)).ToArray();
                    }
                    else
                    {
                        var graph = Lifecycle == 3 ? actual.Clone() : actual;
                        var source = graph.GetNearestVertex(origin); var destination = graph.GetNearestVertex(target);
                        path = graph.GetShortestPath(source, destination, out reachable).Select(w => new Vector2(w.Position.X, w.Position.Z)).ToArray();
                    }
                    checksums[variant] += path.Length + (reachable ? 1 : 0);
                }
                if (sample < 0) continue;
                times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            Assert.AreEqual(checksums[0], checksums[1]);
            for (var variant = 0; variant < 2; variant++)
            {
                Array.Sort(times[variant]);
                TestContext.Progress.WriteLine($"NAVIGATION_BENCH size={Size} lifecycle={Lifecycle} legacy={variant == 0} queries_per_frame={queries} median_frame_ms={times[variant][7]:F6} allocated_per_frame={allocations[variant].Average():F0} checksum={checksums[variant]}");
            }
        }

        private static void Block(WaypointGrid Grid, int Size)
        {
            for (var x = 1; x < Size - 1; x++)
            for (var y = 1; y < Size - 1; y++)
                if ((x * 3 + y) % 7 == 0) Grid.UnlinkVertex(new Vector2(x, y));
        }
        private static void Block(LegacyWaypointGrid Grid, int Size)
        {
            for (var x = 1; x < Size - 1; x++)
            for (var y = 1; y < Size - 1; y++)
                if ((x * 3 + y) % 7 == 0) Grid.UnlinkVertex(new Vector2(x, y));
        }
    }
}
