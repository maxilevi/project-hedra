using System;
using System.IO;
using Hedra.Engine.Generation;
using NUnit.Framework;

namespace HedraTests.Generation
{
    public class HeightmapDataTest
    {
        // Written by .NET 6 BinaryFormatter with a serializable historical shape,
        // assembly name Hedra, and the original fully qualified field/enum names.
        private const string Legacy = "AAEAAAD/////AQAAAAAAAAAMAgAAADxIZWRyYSwgVmVyc2lvbj0xLjAuMC4wLCBDdWx0dXJlPW5ldXRyYWwsIFB1YmxpY0tleVRva2VuPW51bGwFAQAAACVIZWRyYS5FbmdpbmUuR2VuZXJhdGlvbi5IZWlnaHRtYXBEYXRhAgAAAAlIZWlnaHRtYXANSGVpZ2h0bWFwVHlwZQMEEVN5c3RlbS5TaW5nbGVbXVtdJUhlZHJhLkVuZ2luZS5HZW5lcmF0aW9uLkJsb2NrVHlwZVtdW10CAAAAAgAAAAkDAAAACQQAAAAHAwAAAAEBAAAABAAAAAcLCQUAAAAJBQAAAAoJBgAAAAcEAAAAAQEAAAAEAAAABCNIZWRyYS5FbmdpbmUuR2VuZXJhdGlvbi5CbG9ja1R5cGVbXQIAAAAJBwAAAAkHAAAACgkIAAAADwUAAAAEAAAACwAAoD8AAACAAADA/wAAgH8PBgAAAAAAAAALBwcAAAAAAQAAAAQAAAAEIUhlZHJhLkVuZ2luZS5HZW5lcmF0aW9uLkJsb2NrVHlwZQIAAAAF9////yFIZWRyYS5FbmdpbmUuR2VuZXJhdGlvbi5CbG9ja1R5cGUBAAAAB3ZhbHVlX18AAgIAAAAAAfb////3////BAH1////9////wsB9P////f/////BwgAAAAAAQAAAAAAAAAEIUhlZHJhLkVuZ2luZS5HZW5lcmF0aW9uLkJsb2NrVHlwZQIAAAAL";
        private const string WrongRoot = "AAEAAAD/////AQAAAAAAAAAGAQAAAAp3cm9uZyByb290Cw==";

        [Test]
        public void ModernFormatRetainsFloatBitsAndBlockValues()
        {
            var original = new HeightmapData
            {
                Heightmap = new[] { new[] { 1.25f, -0.0f, float.NaN, float.PositiveInfinity } },
                HeightmapType = new[] { new[] { BlockType.Air, BlockType.Water, BlockType.None, (BlockType)255 } }
            };
            var bytes = original.ToByteArray();
            var actual = new HeightmapData().FromByteArray(bytes);
            Assert.That(actual.ToByteArray(), Is.EqualTo(bytes));
        }

        [Test]
        public void NullHeightmapRetainsExistingEmptySerialization()
        {
            var actual = new HeightmapData().FromByteArray(new HeightmapData().ToByteArray());
            Assert.That(actual.Heightmap.Length, Is.EqualTo(1));
            Assert.That(actual.Heightmap[0], Is.Empty);
            Assert.That(actual.HeightmapType[0], Is.Empty);
        }

        [Test]
        public void LegacyFormatRetainsJaggedSharedAndNullRowsAndExactValues()
        {
            var actual = new HeightmapData().FromByteArray(Convert.FromBase64String(Legacy));
            var expected = new[] { 1.25f, -0.0f, float.NaN, float.PositiveInfinity };
            for (var i = 0; i < expected.Length; i++)
                Assert.That(BitConverter.SingleToInt32Bits(actual.Heightmap[0][i]),
                    Is.EqualTo(BitConverter.SingleToInt32Bits(expected[i])));
            Assert.That(actual.HeightmapType[0], Is.EqualTo(new[] { BlockType.Air, BlockType.Water, BlockType.None, (BlockType)255 }));
            Assert.That(actual.Heightmap[1], Is.SameAs(actual.Heightmap[0]));
            Assert.That(actual.HeightmapType[1], Is.SameAs(actual.HeightmapType[0]));
            Assert.That(actual.Heightmap[2], Is.Null);
            Assert.That(actual.HeightmapType[2], Is.Null);
            Assert.That(actual.Heightmap[3], Is.Empty);
            Assert.That(actual.HeightmapType[3], Is.Empty);
        }

        [Test]
        public void LegacyUnexpectedRootIsRejected()
        {
            Assert.Throws<InvalidDataException>(() => new HeightmapData().FromByteArray(Convert.FromBase64String(WrongRoot)));
        }

        [Test]
        public void LegacyTruncatedDataIsRejected()
        {
            var bytes = Convert.FromBase64String(Legacy);
            Array.Resize(ref bytes, bytes.Length - 4);
            Assert.Catch(() => new HeightmapData().FromByteArray(bytes));
        }

        [Test]
        public void ModernTruncatedDataIsRejected()
        {
            var bytes = new HeightmapData().ToByteArray();
            Array.Resize(ref bytes, bytes.Length - 1);
            Assert.Throws<EndOfStreamException>(() => new HeightmapData().FromByteArray(bytes));
        }
    }
}
