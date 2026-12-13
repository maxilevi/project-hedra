using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Hedra;
using Hedra.Engine.Generation;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.WorldBuilding;
using NUnit.Framework;

namespace HedraTests.Generation
{
    [NonParallelizable]
    public class LandformSamplingTest
    {
        private IWorldProvider _previousWorld;

        [SetUp]
        public void Setup()
        {
            _previousWorld = World.Provider;
            World.Provider = new SimpleWorldProviderMock();
        }

        [TearDown]
        public void Cleanup() => World.Provider = _previousWorld;

        [Test]
        public void SamplingPreservesTheOriginalSumPrecisionOrderAndEnumeration()
        {
            var shapes = new List<Landform>();
            foreach (var height in new[] { 1e8f, 1f, -1e8f, 1f, -.25f })
            {
                var data = Enumerable.Range(0, 8).Select(_ => Enumerable.Repeat(height, 8).ToArray()).ToArray();
                shapes.Add(new Landform(new Vector2(-4), data));
            }
            foreach (var source in new IEnumerable<Landform>[] { shapes, shapes.ToArray(), shapes.Where(_ => true), Array.Empty<Landform>() })
            foreach (var position in new[] { Vector2.Zero, new Vector2(-.01f), new Vector2(7.99f), new Vector2(8), new Vector2(100) })
            {
                var expected = source.Sum(landform => landform.Apply(position));
                var actual = LandscapeGenerator.HandleLandforms(position, source);
                Assert.AreEqual(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(actual));
            }
        }

        [Test]
        public void RepeatedListSamplingDoesNotAllocatePerColumn()
        {
            var data = Enumerable.Range(0, 8).Select(_ => Enumerable.Repeat(1f, 8).ToArray()).ToArray();
            var shapes = new List<Landform> { new Landform(new Vector2(-4), data) };
            for (var i = 0; i < 100; i++) LandscapeGenerator.HandleLandforms(Vector2.Zero, shapes);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var sum = 0f;
            for (var i = 0; i < 10000; i++) sum += LandscapeGenerator.HandleLandforms(Vector2.Zero, shapes);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Greater(sum, 0);
            Assert.AreEqual(0, allocated);
        }
    }
}
