using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.StructureSystem;
using Hedra.Numerics;
using Hedra.Rendering;
using Hedra.Structures;

namespace Hedra.Engine.Rendering
{
    /// <summary>
    ///     Stand-ins for big structures (towers, fortresses, dungeons, giant trees) on far terrain, so they show on the
    ///     horizon as places to head for. Placement is the one the world map samples, which only depends on the seed
    ///     and the position; the real structure replaces the stand-in once its chunks load.
    /// </summary>
    public static class FarLandmarks
    {
        public struct Mesh
        {
            public Vector3[] Vertices;
            public Vector4[] Colors;
            public Vector3[] Normals;
            public uint[] Indices;
            public float MaxY;
            public int Count;
            public bool IsEmpty => Indices == null || Indices.Length == 0;
        }

        /* Detail below this size (world units) is lost at the distances stand-ins are drawn from. */
        private const float SimplifyCell = 6f;

        /// <summary>The stand-ins of the structures whose chunk lies in the square tile at Origin.</summary>
        public static Mesh Build(Vector2 Origin, float Size)
        {
            VertexData merged = null;
            var count = 0;
            var maxY = float.MinValue;
            var distribution = new RandomDistribution();
            for (var x = Origin.X; x < Origin.X + Size; x += Chunk.Width)
            for (var z = Origin.Y; z < Origin.Y + Size; z += Chunk.Width)
            {
                var offset = new Vector3(x, 0, z);
                var region = World.BiomePool.GetRegion(offset);
                var design = MapBuilder.Sample(offset, region);
                if (design == null || !design.ShowsFromAfar) continue;
                distribution.Seed = StructureDesign.BuildRngSeed(offset.Xz());
                var target = StructureDesign.BuildTargetPosition(offset.Xz(), distribution);
                target.Y = (region.Generation.GetMaxHeight(target.X, target.Z) + 1) * Chunk.BlockSize;
                var model = design.BuildFarModel(target);
                if (model == null || model.IsEmpty) continue;
                if (merged == null) merged = model;
                else
                {
                    merged += model;
                    model.Dispose();
                }
                count++;
            }

            if (merged == null) return default;
            var colors = merged.Colors.ToArray();
            /* Alpha 0: no wind sway, like the far terrain itself. */
            for (var i = 0; i < colors.Length; ++i) colors[i].W = 0;
            foreach (var vertex in merged.Vertices) maxY = System.Math.Max(maxY, vertex.Y);
            var mesh = Simplify(merged.Vertices, colors, merged.Normals, merged.Indices);
            mesh.MaxY = maxY;
            mesh.Count = count;
            merged.Dispose();
            return mesh;
        }

        /* Vertex clustering: vertices in the same grid cell merge into one and triangles that collapse are dropped.
         * The structures' models have tens of thousands of triangles, far more than a few pixels need. */
        private static Mesh Simplify(List<Vector3> Vertices, Vector4[] Colors, List<Vector3> Normals, List<uint> Indices)
        {
            var cells = new Dictionary<(int, int, int), uint>();
            var remap = new uint[Vertices.Count];
            var vertices = new List<Vector3>();
            var colors = new List<Vector4>();
            var normals = new List<Vector3>();
            var counts = new List<int>();
            for (var i = 0; i < Vertices.Count; ++i)
            {
                var v = Vertices[i];
                var key = ((int)MathF.Floor(v.X / SimplifyCell), (int)MathF.Floor(v.Y / SimplifyCell),
                    (int)MathF.Floor(v.Z / SimplifyCell));
                if (!cells.TryGetValue(key, out var index))
                {
                    index = (uint)vertices.Count;
                    cells.Add(key, index);
                    vertices.Add(Vector3.Zero);
                    colors.Add(Vector4.Zero);
                    normals.Add(Vector3.Zero);
                    counts.Add(0);
                }

                vertices[(int)index] += v;
                colors[(int)index] += Colors[i];
                normals[(int)index] += Normals[i];
                counts[(int)index]++;
                remap[i] = index;
            }

            for (var i = 0; i < vertices.Count; ++i)
            {
                vertices[i] /= counts[i];
                colors[i] /= counts[i];
                normals[i] = normals[i].LengthSquared() > 1e-8f ? Vector3.Normalize(normals[i]) : Vector3.UnitY;
            }

            var indices = new List<uint>(Indices.Count / 4);
            for (var i = 0; i + 2 < Indices.Count; i += 3)
            {
                uint a = remap[Indices[i]], b = remap[Indices[i + 1]], c = remap[Indices[i + 2]];
                if (a == b || b == c || a == c) continue;
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }

            return new Mesh
            {
                Vertices = vertices.ToArray(),
                Colors = colors.ToArray(),
                Normals = normals.ToArray(),
                Indices = indices.ToArray()
            };
        }
    }
}
