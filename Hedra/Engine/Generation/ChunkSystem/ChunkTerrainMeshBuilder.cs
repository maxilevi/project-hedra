using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Native;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Geometry;
using Hedra.Framework;
using Hedra.Numerics;

namespace Hedra.Engine.Generation.ChunkSystem
{
    public class ChunkTerrainMeshBuilder
    {
        private const int CollisionMeshLod = 2;
        private static readonly object WaterLock;
        private static readonly Dictionary<Vector3, HashSet<Vector3>> ChunkWaterMap;
        private static readonly Dictionary<Vector3, Vector3> WaterMappings;

        private static readonly Dictionary<int, float> LODMap = new Dictionary<int, float>
        {
            { 1, 0.4f },
            { 2, 0.2f },
            { 4, 0.125f },
            { 8, 0.075f }
        };

        private static readonly Dictionary<int, float> WaterLODMap = new Dictionary<int, float>
        {
            { 1, 0.4f },
            { 2, 0.2f },
            { 4, 0.125f },
            { 8, 0.075f }
        };

        private readonly Chunk _parent;
        private readonly bool _useOptimizedTraversal;
        private readonly bool _useTopology;
        private readonly bool _batchCollisionTriangles;
        private readonly bool _bulkSampleRows;

        static ChunkTerrainMeshBuilder()
        {
            WaterLock = new object();
            ChunkWaterMap = new Dictionary<Vector3, HashSet<Vector3>>();
            WaterMappings = new Dictionary<Vector3, Vector3>();
        }

        public ChunkTerrainMeshBuilder(Chunk Parent) : this(Parent, true, true)
        {
        }

        private ChunkTerrainMeshBuilder(Chunk Parent, bool UseOptimizedTraversal) : this(Parent, UseOptimizedTraversal, false)
        {
        }

        private ChunkTerrainMeshBuilder(Chunk Parent, bool UseOptimizedTraversal, bool UseTopology)
            : this(Parent, UseOptimizedTraversal, UseTopology, true)
        {
        }

        private ChunkTerrainMeshBuilder(Chunk Parent, bool UseOptimizedTraversal, bool UseTopology, bool BatchCollisionTriangles)
            : this(Parent, UseOptimizedTraversal, UseTopology, BatchCollisionTriangles, true)
        {
        }

        private ChunkTerrainMeshBuilder(Chunk Parent, bool UseOptimizedTraversal, bool UseTopology, bool BatchCollisionTriangles, bool BulkSampleRows)
        {
            _parent = Parent;
            _useOptimizedTraversal = UseOptimizedTraversal;
            _useTopology = UseTopology;
            _batchCollisionTriangles = BatchCollisionTriangles;
            _bulkSampleRows = BulkSampleRows;
        }

        public ChunkSparsity Sparsity { get; set; }

        private int OffsetX => _parent.OffsetX;
        private int OffsetZ => _parent.OffsetZ;
        private static int BoundsX => Chunk.BoundsX;
        private static int BoundsY => Chunk.BoundsY;
        private static int BoundsZ => Chunk.BoundsZ;
        private static float BlockSize => Chunk.BlockSize;

        public static int WaterMappingsCount
        {
            get
            {
                lock (WaterLock)
                {
                    return WaterMappings.Count;
                }
            }
        }

        public static int ChunkWaterMapCount
        {
            get
            {
                lock (WaterLock)
                {
                    return ChunkWaterMap.Count;
                }
            }
        }

        /* Marching cubes step per LOD. Far chunks used to run full resolution marching cubes and then decimate,
         * so LOD 8 cost more than LOD 4 (14 ms vs 10 ms per mesh). A step of Lod / 2 already lands near the
         * decimation targets (1/4 and 1/16 of the cells for 0.125 and 0.075 of the triangles). */
        public static int MeshStep(int Lod) => Lod >= 4 ? Lod / 2 : 1;

        public ChunkMeshBuildOutput CreateTerrainMesh(IAllocator Allocator, int Lod, RegionCache Cache)
        {
            var step = MeshStep(Lod);
            var output = step == 1
                ? CreateTerrain(Allocator, Lod, Cache, true, true, BuildIndexed: _useOptimizedTraversal)
                : CreateTerrain(Allocator, Lod, Cache, true, true, step, 1, BuildIndexed: false);
            output.StaticData.Extradata.Set(0f, output.StaticData.Vertices.Count);

            if (step == 1)
                Simplify(Allocator, output.StaticData, LODMap[Lod], _useOptimizedTraversal);
            else
            {
                /* Decimate only what the coarser step has not already removed */
                var ratio = LODMap[Lod] * step * step;
                if (ratio < 1f) Simplify(Allocator, output.StaticData, ratio, false);
                /* Coarse borders do not match finer neighbours; hang skirts below them to hide the cracks */
                AddSkirts(output.StaticData, step * BlockSize * 2f);
            }

            output.StaticData.Translate(new Vector3(OffsetX, 0, OffsetZ));
            output.WaterData.Translate(new Vector3(OffsetX, 0, OffsetZ));
            return output;
        }

        /* For every triangle edge lying on a chunk border, adds a vertical quad (both windings) hanging below it. */
        internal static void AddSkirts(NativeVertexData Data, float Depth)
        {
            using var profile = GenerationMetrics.Measure("terrain_skirts");
            const float epsilon = 0.01f;
            var max = (float)Chunk.Width;

            static int Border(Vector3 V, float Max)
            {
                if (Math.Abs(V.X) < epsilon) return 1;
                if (Math.Abs(V.X - Max) < epsilon) return 2;
                if (Math.Abs(V.Z) < epsilon) return 3;
                if (Math.Abs(V.Z - Max) < epsilon) return 4;
                return 0;
            }

            static Vector3 Outward(int Side) => Side switch
            {
                1 => -Vector3.UnitX, 2 => Vector3.UnitX, 3 => -Vector3.UnitZ, _ => Vector3.UnitZ
            };

            var triangleIndices = Data.Indices.Count;
            for (var t = 0; t + 2 < triangleIndices; t += 3)
            for (var e = 0; e < 3; e++)
            {
                var ia = (int)Data.Indices[t + e];
                var ib = (int)Data.Indices[t + (e + 1) % 3];
                var a = Data.Vertices[ia];
                var b = Data.Vertices[ib];
                var side = Border(a, max);
                if (side == 0 || side != Border(b, max) || a == b) continue;
                /* An edge on a corner can match two sides; requiring the same first match is enough here */
                var colorA = Data.Colors[ia];
                var colorB = Data.Colors[ib];
                var normal = Outward(side);
                var start = (uint)Data.Vertices.Count;
                var down = new Vector3(0, Depth, 0);
                Data.Vertices.Add(a);
                Data.Vertices.Add(b);
                Data.Vertices.Add(b - down);
                Data.Vertices.Add(a - down);
                for (var i = 0; i < 4; i++)
                {
                    Data.Normals.Add(normal);
                    Data.Extradata.Add(0f);
                }
                Data.Colors.Add(colorA);
                Data.Colors.Add(colorB);
                Data.Colors.Add(colorB);
                Data.Colors.Add(colorA);
                /* Both windings, so the skirt shows from either side regardless of the edge direction */
                Data.Indices.Add(start); Data.Indices.Add(start + 1); Data.Indices.Add(start + 2);
                Data.Indices.Add(start); Data.Indices.Add(start + 2); Data.Indices.Add(start + 3);
                Data.Indices.Add(start); Data.Indices.Add(start + 2); Data.Indices.Add(start + 1);
                Data.Indices.Add(start); Data.Indices.Add(start + 3); Data.Indices.Add(start + 2);
            }
        }

        private static void Simplify(IAllocator Allocator, NativeVertexData Data, float Ratio, bool AlreadyIndexed)
        {
            using var profile = GenerationMetrics.Measure("terrain_simplify");
            if (!AlreadyIndexed)
                using (GenerationMetrics.Measure("terrain_weld")) Data.UniqueVertices();
            var detector = new ChunkMeshBorderDetector();
            uint[] border;
            using (GenerationMetrics.Measure("terrain_border"))
                border = detector.ProcessEntireBorder(Data, Vector3.Zero, new Vector3(Chunk.Width, 0, Chunk.Width));
            using (GenerationMetrics.Measure("terrain_decimate")) MeshOptimizer.Simplify(Allocator, Data, border, Ratio);
            using (GenerationMetrics.Measure("terrain_flatten")) Data.Flat(Allocator);
            using (GenerationMetrics.Measure("terrain_slivers")) BlendSlivers(Data);
        }

        /* Triangles thinner than this, in world units, take their normal from the surface around them. */
        private const float SliverWidth = .4f;

        /* Decimation leaves some triangles that are long but only a hair wide. Their own normal can point anywhere,
         * which draws them as black scratches over the ground. Expects flat data: no triangle shares its vertices. */
        public static unsafe void BlendSlivers(NativeVertexData Data)
        {
            /* Nothing grows below, so the pointers stay valid. */
            var indices = (uint*)Data.Indices.Pointer;
            var vertices = (Vector3*)Data.Vertices.Pointer;
            var normals = (Vector3*)Data.Normals.Pointer;
            var count = Data.Indices.Count - 2;
            List<int> slivers = null;
            for (var i = 0; i < count; i += 3)
                if (IsSliver(indices + i, vertices, out _)) (slivers ??= new List<int>()).Add(i);
            if (slivers == null) return;

            /* Most vertices touch no sliver; the filter rules them out without a dictionary lookup. */
            const int filterBits = 1 << 14;
            var filter = stackalloc ulong[filterBits / 64];
            new Span<ulong>(filter, filterBits / 64).Clear();
            var surroundings = new Dictionary<Vector3, Vector3>(slivers.Count * 3);
            foreach (var i in slivers)
                for (var k = 0; k < 3; k++)
                {
                    var vertex = vertices[indices[i + k]];
                    var bit = FilterBit(vertex);
                    filter[bit >> 6] |= 1UL << (bit & 63);
                    surroundings[vertex] = Vector3.Zero;
                }

            for (var i = 0; i < count; i += 3)
            {
                var known = false;
                var sliver = false;
                var cross = Vector3.Zero;
                for (var k = 0; k < 3 && !sliver; k++)
                {
                    var vertex = vertices[indices[i + k]];
                    var bit = FilterBit(vertex);
                    if ((filter[bit >> 6] & (1UL << (bit & 63))) == 0) continue;
                    if (!known) sliver = IsSliver(indices + i, vertices, out cross);
                    known = true;
                    /* The cross product weights every neighbour by its area. */
                    if (!sliver && surroundings.TryGetValue(vertex, out var sum)) surroundings[vertex] = sum + cross;
                }
            }

            foreach (var i in slivers)
            {
                var sum = Vector3.Zero;
                for (var k = 0; k < 3; k++) sum += surroundings[vertices[indices[i + k]]];
                if (sum.LengthSquared() < .0001f) continue;
                var normal = Vector3.Normalize(sum);
                for (var k = 0; k < 3; k++) normals[indices[i + k]] = normal;
            }
        }

        private static int FilterBit(Vector3 Vertex)
        {
            var hash = (uint)BitConverter.SingleToInt32Bits(Vertex.X) * 73856093u ^
                       (uint)BitConverter.SingleToInt32Bits(Vertex.Y) * 19349663u ^
                       (uint)BitConverter.SingleToInt32Bits(Vertex.Z) * 83492791u;
            return (int)(hash * 2654435769u >> 18);
        }

        private static unsafe bool IsSliver(uint* Triangle, Vector3* Vertices, out Vector3 Cross)
        {
            var a = Vertices[Triangle[0]];
            var b = Vertices[Triangle[1]];
            var c = Vertices[Triangle[2]];
            Cross = Vector3.Cross(b - a, c - a);
            var longest = Math.Max((b - a).LengthSquared(), Math.Max((c - a).LengthSquared(), (c - b).LengthSquared()));
            /* Twice the area over the longest side is the width. */
            return Cross.LengthSquared() < SliverWidth * SliverWidth * longest;
        }

        public NativeVertexData CreateTerrainCollisionMesh(RegionCache Cache, IAllocator Allocator)
        {
            var output = CreateTerrain(Allocator, 1, Cache, false, false, CollisionMeshLod);
            var staticData = output.StaticData;
            output.StaticData = null;
            output.Dispose();
            return staticData;
        }

        private void PostProcessWater(IAllocator Allocator, NativeVertexData waterData, int Lod, bool AlreadyIndexed)
        {
            if (waterData.IsEmpty) return;
            if (!AlreadyIndexed) waterData.UniqueVertices();
            var detector = new ChunkMeshBorderDetector();
            var border =
                detector.ProcessEntireBorder(waterData, Vector3.Zero, new Vector3(Chunk.Width, 0, Chunk.Width));
            var originalBorder = BuildOriginalBorder(Allocator, waterData, border);
            try
            {
                MeshAnalyzer.ApplySmoothing(waterData, null, 6, SmoothNormals: false,
                    UniqueTriangles: AlreadyIndexed && _useTopology);
                //MeshOptimizer.Simplify(Allocator, waterData, border, WaterLODMap[Lod]);
                if (border.Length > 0)
                    SnapOrAddVertices(waterData, originalBorder, border, new Vector3(OffsetX, 0, OffsetZ));
            }
            finally
            {
                if (border.Length > 0) originalBorder.Dispose();
            }
            waterData.Flat(Allocator);
        }

        private static NativeArray<Vector3> BuildOriginalBorder(IAllocator Allocator, NativeVertexData Water,
            uint[] Border)
        {
            if (Border.Length == 0) return default;
            var array = new NativeArray<Vector3>(Allocator, Border.Length);
            for (var i = 0; i < Border.Length; ++i) array[i] = Water.Vertices[(int)Border[i]];
            return array;
        }

        private static void SnapOrAddVertices(NativeVertexData Water, NativeArray<Vector3> BorderVertices,
            uint[] Border, Vector3 Offset)
        {
            lock (WaterLock)
            {
                for (var i = 0; i < BorderVertices.Length; ++i)
                {
                    var vertex = BorderVertices[i] + Offset;
                    if (WaterMappings.ContainsKey(vertex))
                    {
                        Water.Vertices[(int)Border[i]] = WaterMappings[vertex] - Offset;
                    }
                    else
                    {
                        if (!ChunkWaterMap.ContainsKey(Offset))
                            ChunkWaterMap[Offset] = new HashSet<Vector3>();
                        ChunkWaterMap[Offset].Add(vertex);
                        WaterMappings.Add(vertex, Water.Vertices[(int)Border[i]] + Offset);
                    }
                }
            }
        }

        [SkipLocalsInit]
        private unsafe ChunkMeshBuildOutput CreateTerrain(IAllocator Allocator, int Lod, RegionCache Cache,
            bool ProcessWater, bool ProcessColors, int HorizontalIncrement = 1, int VerticalIncrement = 1, bool BuildIndexed = false)
        {
            using var profile = GenerationMetrics.Measure("marching_cubes");
            var failed = false;
            var blockData = new NativeVertexData(Allocator);
            var waterData = new NativeVertexData(Allocator);
            var grid = stackalloc SampledBlock[Lod == 1 ? 0 : ChunkTerrainMeshBuilderHelper.CalculateGridSize(Lod)];
            using var helper = new ChunkTerrainMeshBuilderHelper(_parent, Lod, grid, _bulkSampleRows);
            GetVerticalRange(VerticalIncrement, out var firstY, out var lastY);
            var sampleHeight = Math.Max(0, lastY - firstY + VerticalIncrement + 1);
            // Tall/cavernous chunks can need over 2 MB here, exceeding a worker's stack.
            var samples = ArrayPool<SampledBlock>.Shared.Rent(Math.Max(1, (BoundsX + 1) * sampleHeight * (BoundsZ + 1)));
            try
            {
                fixed (SampledBlock* cellSamples = samples)
                {
                    if (lastY >= firstY)
                        using (GenerationMetrics.Measure("mesh_sample_cache"))
                            helper.CacheCellSamples(cellSamples, firstY, lastY, HorizontalIncrement, VerticalIncrement, _useOptimizedTraversal);
                    IterateAndBuild(helper, ref failed, ProcessWater, ProcessColors, Cache, blockData, waterData,
                        HorizontalIncrement, VerticalIncrement, BuildIndexed);
                    PostProcessWater(Allocator, waterData, Lod, BuildIndexed);
                }
            }
            finally { ArrayPool<SampledBlock>.Shared.Return(samples); }

            return new ChunkMeshBuildOutput(blockData, waterData, new NativeVertexData(Allocator), failed);
        }

        private unsafe void IterateAndBuild(ChunkTerrainMeshBuilderHelper Helper, ref bool failed, bool ProcessWater,
            bool ProcessColors, RegionCache Cache, NativeVertexData blockData, NativeVertexData waterData,
            int HorizontalIncrement, int VerticalIncrement, bool BuildIndexed)
        {
            Loop(Helper, HorizontalIncrement, VerticalIncrement, ProcessColors, false, ref blockData, ref failed, ref Cache, BuildIndexed);
            //MarchingCubes.LoopSIMD(ref blockData, Helper._grid);
            if (ProcessWater && _parent.HasWater)
                Loop(Helper, 1, 1, ProcessColors, true, ref waterData, ref failed, ref Cache, BuildIndexed);
        }

        private void Loop(ChunkTerrainMeshBuilderHelper Helper, int HorizontalSkip, int VerticalSkip,
            bool ProcessColors, bool isWater, ref NativeVertexData blockData, ref bool failed, ref RegionCache Cache, bool BuildIndexed)
        {
            using var profile = GenerationMetrics.Measure("mesh_surface_loop");
            GetVerticalRange(VerticalSkip, out var firstY, out var lastY);
            if (failed || lastY < firstY) return;
            var vertexBuffer = MarchingCubes.NewVertexBuffer();
            using var collisionBatch = _batchCollisionTriangles && _useOptimizedTraversal && !BuildIndexed && !ProcessColors && !isWater
                ? new CollisionTriangleBatch() : null;
            var triangleBuffer = BuildIndexed || collisionBatch != null ? null : MarchingCubes.NewTriangleBuffer();
            using var indexedBuffer = BuildIndexed ? new MarchingCubes.IndexedCellBuffer(firstY, lastY, _useTopology, BatchEmission: _useTopology) : null;
            var vertexMap = BuildIndexed && !_useTopology ? new Dictionary<Vector3, int>() : null;
            var isRiverConstant = _parent.IsRiverConstant;
            var cell = new GridCell
            {
                P = new Vector3[8],
                Type = new BlockType[8],
                Density = new float[8]
            };
            var width = BoundsX;
            var height = BoundsY;
            var depth = BoundsZ;
            if (isWater && _useOptimizedTraversal)
                using (GenerationMetrics.Measure("mesh_water_sample_cache")) Helper.CacheWaterSamples(firstY, lastY);
            for (var x = 0; x < width && !failed; x += HorizontalSkip)
            for (var y = firstY; y <= lastY && !failed; y += VerticalSkip)
            {
                var active = _useOptimizedTraversal ? (isWater ? Helper.GetWaterSurfaceMask(x, y)
                    : Helper.GetSurfaceMask(x, y, HorizontalSkip, VerticalSkip)) : 0;
                for (var z = 0; z < depth && !failed; z += HorizontalSkip)
                {
                    if (_useOptimizedTraversal)
                    {
                        if (active == 0) break;
                        z = BitOperations.TrailingZeroCount(active);
                        active &= active - 1;
                    }

                    if (!Helper.TryCreateCell(ref cell, x, y, z, isWater, HorizontalSkip, VerticalSkip, out var success)) continue;
                    if (!success && y < BoundsY - 2) failed = true;

                    var color = Vector4.One * 0.5f;
                    if (isWater)
                    {
                        var regionPosition = new Vector3(cell.P[0].X + OffsetX, 0, cell.P[0].Z + OffsetZ);
                        var region = Cache.GetAverageRegionColor(regionPosition);
                        color = new Vector4(region.WaterColor.Xyz(), 1);
                    }
                    else
                    {
                        color = GetCellColor(Helper, ref cell, ref ProcessColors, ref Cache, false, x, y, z);
                    }

                    indexedBuffer?.PrepareCell(x, y, z);
                    if (collisionBatch != null)
                    {
                        MarchingCubes.PolygoniseCollision(ref cell, vertexBuffer, blockData, color, collisionBatch);
                    }
                    else
                        PolygoniseCell(ref cell, ref blockData, ref vertexBuffer, ref triangleBuffer, color, ref isWater,
                            ref isRiverConstant, vertexMap, indexedBuffer);
                }
            }
            indexedBuffer?.Flush(blockData);
            collisionBatch?.Flush(blockData);
        }

        private void GetVerticalRange(int VerticalStep, out int First, out int Last)
        {
            First = Math.Max(VerticalStep, ((Sparsity.MinimumHeight + VerticalStep - 1) / VerticalStep) * VerticalStep);
            Last = Math.Min(BoundsY - VerticalStep - 1, Sparsity.MaximumHeight);
        }
        
        private static void PolygoniseCell(ref GridCell Cell, ref NativeVertexData BlockData,
            ref Vector3[] VertexBuffer, ref Triangle[] TriangleBuffer, Vector4 Color, ref bool IsWater,
            ref bool IsRiverConstant, Dictionary<Vector3, int> VertexMap, MarchingCubes.IndexedCellBuffer IndexedBuffer)
        {
            if (IndexedBuffer != null)
            {
                MarchingCubes.PolygoniseIndexedForRendering(ref Cell, VertexBuffer, BlockData, Color, IsWater, IsRiverConstant, VertexMap, IndexedBuffer);
                return;
            }
            MarchingCubes.PolygoniseAndBuild(ref Cell, BlockData, Color, IsWater, IsRiverConstant);
        }

        private Vector4 GetCellColor(ChunkTerrainMeshBuilderHelper Helper, ref GridCell Cell, ref bool ProcessColors,
            ref RegionCache Cache, bool isWaterCell, int X, int Y, int Z)
        {
            var color = Vector4.Zero;
            if (ProcessColors)
            {
                if (_useOptimizedTraversal)
                {
                    /* Region colors depend only on the column; resolving one costs five Voronoi lookups and, near
                     * region borders, an interpolated RegionColor allocation. */
                    color = !isWaterCell
                        ? Helper.GetColor(ref Cell, Helper.GetColumnRegionColor(Cache, X, Z, false, Cell.P[0], OffsetX, OffsetZ), X, Y, Z)
                        : Helper.GetColumnRegionColor(Cache, X, Z, true, Cell.P[0], OffsetX, OffsetZ).WaterColor;
                    return color;
                }
                var regionPosition = new Vector3(Cell.P[0].X + OffsetX, 0, Cell.P[0].Z + OffsetZ);
                var region = Cache.GetAverageRegionColor(regionPosition);
                color = !isWaterCell
                    ? Helper.GetColor(ref Cell, region)
                    : Cache.GetAverageRegionColor(Cell.P[0]).WaterColor;
            }

            return color;
        }

        public static void ClearMapping(Vector3 Offset)
        {
            lock (WaterLock)
            {
                if (!ChunkWaterMap.ContainsKey(Offset)) return;
                var mappings = ChunkWaterMap[Offset];
                foreach (var point in mappings) WaterMappings.Remove(point);
                ChunkWaterMap.Remove(Offset);
            }
        }
    }
}
