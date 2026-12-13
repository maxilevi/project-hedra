using System;
using System.Buffers;
using System.Numerics;
using Hedra.Engine.Rendering;
using Hedra.Numerics;

namespace Hedra.Engine.Generation.ChunkSystem
{
    // Collision triangles retain the original flat vertex order and attributes.
    // Managed staging stays valid when any native append grows the shared arena.
    internal sealed class CollisionTriangleBatch : IDisposable
    {
        private const int Capacity = 1024;
        private readonly Vector3[] _vertices = ArrayPool<Vector3>.Shared.Rent(Capacity);
        private readonly Vector3[] _normals = ArrayPool<Vector3>.Shared.Rent(Capacity);
        private readonly Vector4[] _colors = ArrayPool<Vector4>.Shared.Rent(Capacity);
        private readonly uint[] _indices = ArrayPool<uint>.Shared.Rent(Capacity);
        private int _count;

        internal void Append(NativeVertexData Data, Vector3 A, Vector3 B, Vector3 C, Vector4 Color)
        {
            if (_count + 3 > Capacity) Flush(Data);
            var first = (uint)Data.Vertices.Count + (uint)_count;
            var normal = Vector3.Cross(B - A, C - A).Normalized();
            _vertices[_count] = A; _vertices[_count + 1] = B; _vertices[_count + 2] = C;
            for (var corner = 0; corner < 3; corner++)
            {
                _indices[_count] = first + (uint)corner;
                _normals[_count] = normal;
                _colors[_count] = Color;
                _count++;
            }
        }

        internal void Flush(NativeVertexData Data)
        {
            if (_count == 0) return;
            Data.Indices.AddRange(_indices, _count);
            Data.Vertices.AddRange(_vertices, _count);
            Data.Normals.AddRange(_normals, _count);
            Data.Colors.AddRange(_colors, _count);
            _count = 0;
        }

        public void Dispose()
        {
            ArrayPool<Vector3>.Shared.Return(_vertices);
            ArrayPool<Vector3>.Shared.Return(_normals);
            ArrayPool<Vector4>.Shared.Return(_colors);
            ArrayPool<uint>.Shared.Return(_indices);
        }
    }
}
