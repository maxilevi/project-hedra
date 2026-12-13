using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using BulletSharp;
using Hedra.Framework;

namespace Hedra.Engine.Bullet
{
    internal static class BulletMeshData
    {
        internal static PhysicsSystem.CollisionShape Combine(PhysicsSystem.CollisionShape[] Shapes)
        {
            var vertices = 0; var indices = 0;
            for (var i = 0; i < Shapes.Length; i++)
            {
                vertices = checked(vertices + Shapes[i].Vertices.Length);
                indices = checked(indices + Shapes[i].Indices.Length);
            }
            var combinedVertices = new Vector3[vertices];
            var combinedIndices = new uint[indices];
            var vertexOffset = 0; var indexOffset = 0;
            for (var i = 0; i < Shapes.Length; i++)
            {
                var shape = Shapes[i];
                shape.Vertices.CopyTo(combinedVertices, vertexOffset);
                for (var k = 0; k < shape.Indices.Length; k++)
                    combinedIndices[indexOffset + k] = unchecked(shape.Indices[k] + (uint)vertexOffset);
                vertexOffset += shape.Vertices.Length; indexOffset += shape.Indices.Length;
            }
            // The previous uncolored VertexData accumulator's UniqueVertices is
            // a no-op. Retain duplicates, unused vertices and original ordering.
            return new PhysicsSystem.CollisionShape(combinedVertices, combinedIndices);
        }

        internal static unsafe IndexedMesh Create(ICollection<uint> Indices, ICollection<Vector3> Vertices)
        {
            var mesh = new IndexedMesh();
            mesh.Allocate(Indices.Count / 3, Vertices.Count);
            // Bullet owns these buffers. Copy only packed, known collection types;
            // arbitrary collections keep the original enumeration/SetData behavior.
            if (Packed(Indices) && Packed(Vertices) &&
                Indices.Count > 0 && Indices.Count % 3 == 0 && Vertices.Count > 0 && sizeof(Vector3) == 12 &&
                mesh.TriangleIndexStride == 12 && mesh.VertexStride == 12 &&
                mesh.IndexType == PhyScalarType.Int32 && mesh.VertexType == PhyScalarType.Single)
            {
                Copy(Indices, mesh.TriangleIndexBase);
                Copy(Vertices, mesh.VertexBase);
            }
            else
                mesh.SetData(Indices.Select(I => (int)I).ToList(),
                    Vertices.SelectMany(V => new[] { V.X, V.Y, V.Z }).ToList());
            return mesh;
        }

        private static bool Packed<T>(ICollection<T> Source) where T : unmanaged =>
            Source.GetType() == typeof(T[]) || Source.GetType() == typeof(List<T>) ||
            Source.GetType() == typeof(NativeList<T>);

        private static unsafe void Copy<T>(ICollection<T> Source, IntPtr Destination) where T : unmanaged
        {
            var destination = new Span<T>((void*)Destination, Source.Count);
            if (Source is T[] array) array.AsSpan().CopyTo(destination);
            else if (Source is List<T> list) CollectionsMarshal.AsSpan(list).CopyTo(destination);
            else new ReadOnlySpan<T>((void*)((NativeList<T>)Source).Pointer, Source.Count).CopyTo(destination);
        }
    }
}
