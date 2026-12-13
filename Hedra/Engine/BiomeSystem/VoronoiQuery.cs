using System;
using System.Numerics;

namespace Hedra.Engine.BiomeSystem
{
    // A caller-owned lookup cache; BiomePool holds its region lock during use.
    // Reuse exact repeated queries and candidate coordinates. New positions still
    // use the original double-precision distance calculation and tie order.
    internal sealed class VoronoiQuery
    {
        private const int ValueCapacity = 1024;
        private readonly Voronoi _source;
        private readonly double[] _pointsX = new double[25];
        private readonly double[] _pointsZ = new double[25];
        private readonly Entry[] _values = new Entry[ValueCapacity];
        private bool _valid, _observed;
        private int _x, _z, _seed, _seenX, _seenZ, _seenSeed;
        private int _revision = 1, _sourceSeed;
        private long _frequency, _displacement;
        private bool _distance;

        private struct Entry
        {
            public long X, Z;
            public double Value;
            public int Revision;
        }

        internal VoronoiQuery(Voronoi Source) => _source = Source;

        internal double GetValue(double X, double Z)
        {
            var frequency = BitConverter.DoubleToInt64Bits(_source.Frequency);
            var displacement = BitConverter.DoubleToInt64Bits(_source.Displacement);
            var seed = _source.Seed; var distance = _source.DistanceEnabled;
            if (frequency != _frequency || displacement != _displacement || seed != _sourceSeed || distance != _distance)
            {
                _frequency = frequency; _displacement = displacement; _sourceSeed = seed; _distance = distance;
                _revision = unchecked(_revision + 1);
                if (_revision == 0) { Array.Clear(_values, 0, _values.Length); _revision = 1; }
            }
            var bitsX = BitConverter.DoubleToInt64Bits(X); var bitsZ = BitConverter.DoubleToInt64Bits(Z);
            var hash = unchecked((ulong)bitsX + BitOperations.RotateLeft((ulong)bitsZ, 21));
            hash ^= hash >> 33; hash = unchecked(hash * 0xff51afd7ed558ccdUL); hash ^= hash >> 33;
            ref var entry = ref _values[(int)(hash & (ValueCapacity - 1))];
            if (entry.Revision == _revision && entry.X == bitsX && entry.Z == bitsZ) return entry.Value;
            var value = Evaluate(X, Z);
            entry.X = bitsX; entry.Z = bitsZ; entry.Value = value; entry.Revision = _revision;
            return value;
        }

        private double Evaluate(double X, double Z)
        {
            var x = X * _source.Frequency;
            var z = Z * _source.Frequency;
            // Retain the original conversion/loop behavior for nonfinite and
            // extreme inputs. Ordinary neighborhoods always have 25 candidates.
            if (!double.IsFinite(x) || !double.IsFinite(z) ||
                x < int.MinValue + 4.0 || x > int.MaxValue - 4.0 ||
                z < int.MinValue + 4.0 || z > int.MaxValue - 4.0)
                return _source.GetValue(X, Z);
            var cellX = x > 0.0 ? (int)x : (int)x - 1;
            var cellZ = z > 0.0 ? (int)z : (int)z - 1;
            var seed = _source.Seed;
            if (!_valid || cellX != _x || cellZ != _z || seed != _seed)
            {
                // A single scattered query does not build a neighborhood. The
                // second query in the same cell admits it, without allocation.
                if (!_observed || cellX != _seenX || cellZ != _seenZ || seed != _seenSeed)
                {
                    _observed = true; _seenX = cellX; _seenZ = cellZ; _seenSeed = seed;
                    return _source.GetValue(X, Z);
                }
                var index = 0;
                for (var cz = cellZ - 2; cz <= cellZ + 2; cz++)
                for (var cx = cellX - 2; cx <= cellX + 2; cx++)
                {
                    _pointsX[index] = cx + _source.ValueNoise(cx, cz, seed);
                    _pointsZ[index] = cz + _source.ValueNoise(cx, cz, unchecked(seed + 2));
                    index++;
                }
                _x = cellX; _z = cellZ; _seed = seed; _valid = true;
            }
            double distance = int.MaxValue, nearestX = 0.0, nearestZ = 0.0;
            for (var i = 0; i < 25; i++)
            {
                var pointX = _pointsX[i]; var pointZ = _pointsZ[i];
                var dx = pointX - x; var dz = pointZ - z;
                var candidate = dx * dx + dz * dz;
                if (candidate < distance)
                {
                    distance = candidate; nearestX = pointX; nearestZ = pointZ;
                }
            }
            double value;
            if (_source.DistanceEnabled)
            {
                var dx = nearestX - x; var dz = nearestZ - z;
                value = Math.Sqrt(dx * dx + dz * dz) * 1.73205080756888 - 1.0;
            }
            else value = 0.0;
            var ix = nearestX > 0.0 ? (int)nearestX : (int)nearestX - 1;
            var iz = nearestZ > 0.0 ? (int)nearestZ : (int)nearestZ - 1;
            return value + _source.Displacement * _source.ValueNoise(ix, iz);
        }
    }
}
