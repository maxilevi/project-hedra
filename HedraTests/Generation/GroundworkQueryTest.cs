using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Hedra;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.WorldBuilding;
using NUnit.Framework;
using TerrainWorldBuilding = Hedra.Engine.WorldBuilding.WorldBuilding;

namespace HedraTests.Generation
{
    [NonParallelizable]
    public class GroundworkQueryTest
    {
        private IWorldProvider _previousWorld;
        private TerrainWorldBuilding _building;
        private Action<IGroundwork> _add;
        private Action<IGroundwork> _remove;

        private sealed class MovingGroundwork : BaseGroundwork
        {
            public Vector2 Position;
            public float Width;
            public override bool Affects(Vector2 Sample) => ToBoundingBox().Collides(Sample);
            public override float Density(Vector2 Sample) => Affects(Sample) ? 1 : 0;
            public override BoundingBox ToBoundingBox() => new BoundingBox(Position, Width);
        }

        private sealed class CoarseWorldProvider : SimpleWorldProviderMock
        {
            public override Vector2 ToChunkSpace(Vector3 Position) => new Vector2(
                MathF.Floor(Position.X / 1024) * 1024, MathF.Floor(Position.Z / 1024) * 1024);
        }

        [SetUp]
        public void Setup()
        {
            _previousWorld = World.Provider;
            World.Provider = new WorldProvider();
            _building = new TerrainWorldBuilding();
            _add = (Action<IGroundwork>)typeof(TerrainWorldBuilding).GetMethod("AddGroundwork", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Action<IGroundwork>), _building);
            _remove = (Action<IGroundwork>)typeof(TerrainWorldBuilding).GetMethod("RemoveGroundwork", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Action<IGroundwork>), _building);
        }

        [TearDown]
        public void Cleanup() => World.Provider = _previousWorld;

        [Test]
        public void ChunkQueriesMatchTheOriginalPredicateAndRegistrationOrder()
        {
            var shapes = CreateShapes(1024);
            shapes.Add(new MovingGroundwork { Position = new Vector2(-.1f, -128.1f), Width = .25f });
            shapes.Add(new RoundedGroundwork(Vector3.Zero, 1000000, BlockType.Grass));
            foreach (var shape in shapes) _add(shape);
            var rng = new Random(43);
            var positions = Enumerable.Range(0, 512).Select(_ => new Vector2(rng.Next(-8192, 8192), rng.Next(-8192, 8192))).ToList();
            foreach (var boundary in new[] { -256f, -128f, 0f, 128f, 256f })
            foreach (var delta in new[] { -.9f, -.01f, 0, .01f, .9f })
                positions.Add(new Vector2(boundary + delta, -128f + delta));
            foreach (var position in positions)
                CollectionAssert.AreEqual(Scan(shapes, position), _building.GetGroundworksFor(position), $"query {position}");
            CollectionAssert.AreEqual(shapes, _building.Groundworks);
        }

        [Test]
        public void RemovalDuplicatesChangingCustomBoundsAndReturnedArrayMutationRemainVisible()
        {
            var first = new RoundedGroundwork(Vector3.Zero, 96, BlockType.Grass);
            var moving = new MovingGroundwork { Position = new Vector2(5000), Width = 32 };
            var last = new SquaredGroundwork(Vector3.Zero, 256, BlockType.Stone);
            var shapes = new List<IGroundwork> { first, moving, first, last };
            foreach (var shape in shapes) _add(shape);
            CollectionAssert.AreEqual(Scan(shapes, Vector2.Zero), _building.GetGroundworksFor(Vector2.Zero));
            moving.Position = Vector2.Zero;
            moving.Width = 128;
            first.Type = BlockType.FarmDirt;
            var output = _building.GetGroundworksFor(Vector2.Zero);
            CollectionAssert.AreEqual(shapes, output);
            output[0] = null;
            CollectionAssert.AreEqual(shapes, _building.GetGroundworksFor(Vector2.Zero));
            foreach (var shape in new IGroundwork[] { first, moving, first, first, last })
            {
                _remove(shape); shapes.Remove(shape);
                CollectionAssert.AreEqual(Scan(shapes, Vector2.Zero), _building.GetGroundworksFor(Vector2.Zero));
                CollectionAssert.AreEqual(shapes, _building.Groundworks);
            }
        }

        [Test]
        public void TinyNegativeBoundsLargeBoundsAndNonfiniteBoundsMatchTheScan()
        {
            var shapes = new List<IGroundwork>();
            foreach (var coordinate in new[] { -2147483520f, -1000000000f, -256.1f, -128.1f, -.1f, 0f, .1f, 127.9f, 128f, 128.1f, 1000000000f, 2147483520f })
            foreach (var width in new[] { 0f, -.5f, 1e-5f, .1f, .5f, 128f, 10000000f, float.NaN, float.PositiveInfinity })
            {
                var shape = new SquaredGroundwork(new Vector3(coordinate, 0, coordinate), width, BlockType.Dirt);
                shapes.Add(shape); _add(shape);
            }
            foreach (var x in new[] { -2147483520f, -1000000000f, -256f, -128f, -.1f, 0, 128f, 1000000000f, 2147483520f, float.NaN, float.PositiveInfinity })
            foreach (var z in new[] { -2147483520f, -1000000000f, -256f, -128f, 0, 128f, 1000000000f, 2147483520f })
            {
                var position = new Vector2(x, z);
                CollectionAssert.AreEqual(Scan(shapes, position), _building.GetGroundworksFor(position), $"query {position}");
            }
        }

        [Test]
        public void CustomWorldChunkCoordinatesRetainTheOriginalScan()
        {
            var shapes = CreateShapes(64);
            shapes.Add(new SquaredGroundwork(new Vector3(900, 0, 900), 32, BlockType.Stone));
            foreach (var shape in shapes) _add(shape);
            World.Provider = new CoarseWorldProvider();
            foreach (var position in new[] { Vector2.Zero, new Vector2(-1000), new Vector2(1024), new Vector2(8000) })
                CollectionAssert.AreEqual(Scan(shapes, position), _building.GetGroundworksFor(position));
        }

        [Test]
        public void ConcurrentRegistrationAndQueriesReturnWholeOrderedSnapshots()
        {
            var stable = new RoundedGroundwork(Vector3.Zero, 32, BlockType.Grass);
            var temporary = new SquaredGroundwork(Vector3.Zero, 64, BlockType.Stone);
            _add(stable);
            Parallel.Invoke(() =>
            {
                for (var i = 0; i < 1000; i++) { _add(temporary); _remove(temporary); }
            }, () =>
            {
                for (var i = 0; i < 1000; i++)
                {
                    var result = _building.GetGroundworksFor(Vector2.Zero);
                    Assert.That(result.Length, Is.InRange(1, 2));
                    Assert.AreSame(stable, result[0]);
                    if (result.Length == 2) Assert.AreSame(temporary, result[1]);
                }
            });
        }

        [TestCase(32, 8192)]
        [TestCase(512, 8192)]
        [TestCase(4096, 8192)]
        [TestCase(4096, 512)]
        public void MeasureChunkGroundworkQueries(int Count, int Spread)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GROUNDWORK_BENCHMARK") != "1") Assert.Ignore("Opt-in CPU query benchmark");
            var shapes = CreateShapes(Count, Spread);
            var registrationAllocated = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            foreach (var shape in shapes) _add(shape);
            var buildMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            registrationAllocated = GC.GetAllocatedBytesForCurrentThread() - registrationAllocated;
            var rng = new Random(23);
            var positions = Enumerable.Range(0, 128).Select(_ => new Vector2(rng.Next(-Spread, Spread), rng.Next(-Spread, Spread))).ToArray();
            var matches = 0;
            foreach (var position in positions)
            {
                var expected = Scan(shapes, position);
                matches += expected.Length;
                CollectionAssert.AreEqual(expected, _building.GetGroundworksFor(position));
            }
            var queries = new Func<Vector2, IGroundwork[]>[] { position => Scan(shapes, position), _building.GetGroundworksFor };
            var times = new[] { new double[15], new double[15] };
            var allocations = new[] { new long[15], new long[15] };
            var totals = new int[2];
            for (var iteration = -4; iteration < 15; iteration++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (iteration & 1) == 0 ? order : 1 - order;
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                start = Stopwatch.GetTimestamp();
                foreach (var position in positions) totals[variant] += queries[variant](position).Length;
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                if (iteration < 0) continue;
                times[variant][iteration] = elapsed;
                allocations[variant][iteration] = GC.GetAllocatedBytesForCurrentThread() - allocated;
            }
            Assert.AreEqual(totals[0], totals[1]);
            Array.Sort(times[0]); Array.Sort(times[1]);
            TestContext.Progress.WriteLine($"GROUNDWORK_QUERY_BENCH shapes={Count} spread={Spread} queries={positions.Length} matches={matches} scan_ms={times[0][7]:F4} production_ms={times[1][7]:F4} scan_allocated={allocations[0].Average():F0} production_allocated={allocations[1].Average():F0} registration_ms={buildMs:F4} registration_allocated={registrationAllocated}");
        }

        private static List<IGroundwork> CreateShapes(int Count, int Spread = 8192)
        {
            var rng = new Random(43);
            var shapes = new List<IGroundwork>();
            for (var i = 0; i < Count; i++)
            {
                var position = new Vector3(rng.Next(-Spread, Spread) + .25f, 0, rng.Next(-Spread, Spread) - .25f);
                var size = rng.Next(8, 256) + .5f;
                shapes.Add((i & 1) == 0 ? new RoundedGroundwork(position, size, BlockType.Grass)
                    : new SquaredGroundwork(position, size, BlockType.Dirt));
            }
            return shapes;
        }

        private static IGroundwork[] Scan(List<IGroundwork> Shapes, Vector2 Position)
        {
            var chunk = World.ToChunkSpace(Position);
            var result = new List<IGroundwork>();
            foreach (var shape in Shapes)
            {
                var bounds = shape.ToBoundingBox();
                if (bounds.Collides(chunk) || bounds.Collides(chunk + new Vector2(Chunk.Width, 0))
                    || bounds.Collides(chunk + new Vector2(0, Chunk.Width)) || bounds.Collides(chunk + new Vector2(Chunk.Width))
                    || World.ToChunkSpace(bounds.BackCorner) == chunk || World.ToChunkSpace(bounds.FrontCorner) == chunk
                    || World.ToChunkSpace(bounds.RightCorner) == chunk || World.ToChunkSpace(bounds.LeftCorner) == chunk)
                    result.Add(shape);
            }
            return result.ToArray();
        }
    }
}
