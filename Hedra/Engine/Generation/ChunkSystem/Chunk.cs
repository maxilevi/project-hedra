/*
 * Author: Zaphyk
 * Date: 31/01/2016
 * Time: 07:37 p.m.
 *
 */

using System;
using System.Runtime.InteropServices;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading;
using Hedra.BiomeSystem;
using Hedra.Core;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Bullet;
using Hedra.Engine.Core;
using Hedra.Engine.IO;
using Hedra.Engine.Management;
using Hedra.Engine.PhysicsSystem;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Geometry;
using Hedra.Framework;
using Hedra.Numerics;
using Hedra.Rendering;

namespace Hedra.Engine.Generation.ChunkSystem
{
    public class Chunk : IDisposable, IPositionable
    {
        public const float BlockSize = 8.0f;
        public const int Height = 256;
        public const int Width = 256;
        public const int WidthShift = 8;
        public const int BoundsX = (int)(Width / BlockSize);
        public const int BoundsY = Height;
        public const int BoundsZ = (int)(Width / BlockSize);
        private static readonly Block _defaultBlock;
        private readonly object _blocksLock;
        private readonly RegionCache _regionCache;
        private readonly ChunkStructuresMeshBuilder _structuresBuilder;
        private readonly ChunkTerrainMeshBuilder _terrainBuilder;
        private readonly object _waterLock = new ();
        /* Blocks up to the chunk's highest non-sky block; read through the indexer, which keeps the full-height layout. */
        private BlockStorage _storage = BlockStorage.Empty;
        [ThreadStatic] private static Block[] _generationBlocks;
        private int _currentNeedsRebuildCount;
        private byte[] _heightCache;
        private ChunkColumnExtents? _columnExtents;
        private int _needsRebuildCount;
        private int _pendingUploads;
        private int _disposed;
        private int _isBuilding;
        private int _isGenerating;

        private List<CoordinateHash3D> _waterPositions;

        public Chunk(int OffsetX, int OffsetZ)
        {
            this.OffsetX = OffsetX;
            this.OffsetZ = OffsetZ;
            Position = new Vector3(OffsetX, 0, OffsetZ);
            Mesh = new ChunkMesh(Position, null);
            if (World.GetChunkByOffset(this.OffsetX, this.OffsetZ) != null)
                throw new ArgumentNullException($"A chunk with the coodinates ({OffsetX}, {OffsetZ}) already exists.");
            _terrainBuilder = new ChunkTerrainMeshBuilder(this);
            _structuresBuilder = new ChunkStructuresMeshBuilder(this);
            _blocksLock = new object();
            _regionCache = new RegionCache(Position, Position + new Vector3(Width, 0, Width));
            Biome = World.BiomePool.GetPredominantBiome(this);
            Landscape = World.BiomePool.GetGenerator(this);
            Automatons = new ChunkAutomatons(this);
        }

        public Region Biome { get; }
        public bool BuildedCompletely { get; set; }
        public int BuildedLod { get; private set; }
        public int UploadedLod { get; private set; }
        public bool BuildedWithStructures { get; private set; }
        public bool Disposed
        {
            get => Volatile.Read(ref _disposed) != 0;
            private set => Volatile.Write(ref _disposed, value ? 1 : 0);
        }
        public bool IsRiverConstant { get; private set; }
        public bool IsGenerated { get; private set; }
        public BiomeGenerator Landscape { get; }
        public int Lod { get; set; } = 1;
        public ChunkMesh Mesh { get; }
        public bool NeedsRebuilding => Volatile.Read(ref _needsRebuildCount) > 0;
        public bool NeverBuilded { get; private set; } = true;
        public int OffsetX { get; }
        public int OffsetZ { get; }
        public bool IsBuilding
        {
            get => Volatile.Read(ref _isBuilding) != 0;
            private set => Volatile.Write(ref _isBuilding, value ? 1 : 0);
        }

        public bool IsGenerating
        {
            get => Volatile.Read(ref _isGenerating) != 0;
            private set => Volatile.Write(ref _isGenerating, value ? 1 : 0);
        }
        public ChunkAutomatons Automatons { get; }

        public bool NeighboursExist
        {
            get
            {
                var n1 = World.GetChunkByOffset(OffsetX + Width, OffsetZ);
                var n2 = World.GetChunkByOffset(OffsetX, OffsetZ + Width);
                var n3 = World.GetChunkByOffset(OffsetX + Width, OffsetZ + Width);
                var n4 = World.GetChunkByOffset(OffsetX - Width, OffsetZ);
                var n5 = World.GetChunkByOffset(OffsetX, OffsetZ - Width);
                var n6 = World.GetChunkByOffset(OffsetX - Width, OffsetZ - Width);
                var n7 = World.GetChunkByOffset(OffsetX + Width, OffsetZ - Width);
                var n8 = World.GetChunkByOffset(OffsetX - Width, OffsetZ + Width);

                return n1 != null && n2 != null && n3 != null && n4 != null
                       && n5 != null && n6 != null && n7 != null && n8 != null
                       && n1.IsGenerated && n1.Landscape.StructuresPlaced
                       && n2.IsGenerated && n2.Landscape.StructuresPlaced
                       && n3.IsGenerated && n3.Landscape.StructuresPlaced
                       && n4.IsGenerated && n4.Landscape.StructuresPlaced
                       && n5.IsGenerated && n5.Landscape.StructuresPlaced
                       && n6.IsGenerated && n6.Landscape.StructuresPlaced
                       && n7.IsGenerated && n7.Landscape.StructuresPlaced
                       && n8.IsGenerated && n8.Landscape.StructuresPlaced;
            }
        }

        public ChunkMesh StaticBuffer => Mesh;

        public IReadOnlyList<VertexData> StaticElements
        {
            get
            {
                lock (Mesh.Elements)
                {
                    return Mesh.Elements.ToArray();
                }
            }
        }

        /* Null until blocks are generated */
        public ChunkColumnExtents? ColumnExtents => Disposed ? null : _columnExtents;

        public int MaximumHeight => _terrainBuilder.Sparsity?.MaximumHeight ?? BoundsY - 1;
        public int MinimumHeight => _terrainBuilder.Sparsity?.MinimumHeight ?? 0;

        /* Index uses the full-height layout X * BoundsY * BoundsZ + Y * BoundsZ + Z. Blocks above the stored top
         * are all the same open-sky block, so only the part of the chunk up to the terrain is kept in memory. */
        public Block this[int Index]
        {
            get
            {
                /* Published with Volatile.Write; the reads below depend on this reference. */
                var storage = _storage;
                var inColumn = (uint)Index & (BlockStorage.ColumnSize - 1);
                if (inColumn >> BlockStorage.RowShift >= storage.Top) return storage.Above;
                return storage.Blocks[((uint)Index >> BlockStorage.ColumnShift) * storage.RowsSize + inColumn];
            }
        }

        /* Test fixtures: use a full-height block array as is (later writes to it stay visible), or read one back. */
        private void UseFullBlocks(Block[] Blocks) => Volatile.Write(ref _storage, BlockStorage.Wrap(Blocks));
        private Block[] GetFullBlocks() => _storage.Top == BoundsY ? _storage.Blocks : _storage.Expand();

        /* Highest stored block layer plus one; every block at or above it is the open-sky block. */
        public int StoredTop => (int)_storage.Top;

        public int MemoryUsed => _storage.Blocks.Length * sizeof(ushort);

        public bool IsCompressed => false;

        public bool HasWater
        {
            get
            {
                lock (_waterLock)
                {
                    return _waterPositions != null;
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            RoutineManager.StartRoutine(DisposeCoroutine);
        }

        public Vector3 Position { get; private set; }

        public void GenerateBlocks()
        {
            using var profile = GenerationMetrics.Measure("blocks");
            /* Publish the flag before checking Disposed so the dispose routine cannot miss running work. */
            if (Interlocked.Exchange(ref _isGenerating, 1) != 0)
                throw new ArgumentException("Cannot generate a chunk that is already generating.");
            try
            {
                if (Disposed) throw new ArgumentException("Cannot build a disposed chunk.");
                lock (_blocksLock)
                {
                    /* Generate into a reused full-height array, then keep only the part below the open sky. */
                    var blocks = _generationBlocks ??= new Block[BoundsX * BoundsY * BoundsZ];
                    Array.Clear(blocks);
                    var details = Landscape.GenerateBlocks(blocks);
                    IsRiverConstant = details.IsRiverConstant;
                    FillHeightCache(blocks);
                    _columnExtents = ChunkColumnExtents.Build(blocks);
                    Volatile.Write(ref _storage, BlockStorage.Compact(blocks));
                }
            }
            finally
            {
                Interlocked.Exchange(ref _isGenerating, 0);
            }
        }

        private void FillHeightCache(Block[] Blocks)
        {
            FillHeightCache(Blocks, true);
        }

        private void FillHeightCache(Block[] Blocks, bool UseRows)
        {
            if (UseRows && Vector.IsHardwareAccelerated && BoundsZ % Vector<ushort>.Count == 0 &&
                Blocks?.Length == BoundsX * BoundsY * BoundsZ)
            {
                var minimum = MinimumHeight;
                var maximum = MaximumHeight;
                if (minimum >= -1 && maximum >= 0 && maximum < BoundsY)
                {
                    var result = ChunkColumnHeights.Build(Blocks, minimum, maximum);
                    Volatile.Write(ref _heightCache, result);
                    return;
                }
            }
            // Retain the column scan for unsupported widths and unusual bounds/inputs.
            int GetHighestY(int X, int Z)
            {
                for (var y = MaximumHeight; y > MinimumHeight; y--)
                {
                    var type = Blocks[X * BoundsZ * BoundsY + y * BoundsZ + Z].Type;
                    if (type != BlockType.Air && type != BlockType.Water)
                        return y;
                }

                return 0;
            }

            var heights = new byte[BoundsX * BoundsZ];
            for (var x = 0; x < BoundsX; x++)
            for (var z = 0; z < BoundsZ; z++)
                heights[x * BoundsZ + z] = (byte)GetHighestY(x, z);
            Volatile.Write(ref _heightCache, heights);
        }

        public void GenerateStructures()
        {
            using var profile = GenerationMetrics.Measure("environment");
            if (Interlocked.Exchange(ref _isGenerating, 1) != 0) return;
            try
            {
                if (Disposed) return;
                lock (_blocksLock)
                {
                    Landscape.GenerateEnvironment(_regionCache);
                }

                IsGenerated = true;
            }
            finally
            {
                Interlocked.Exchange(ref _isGenerating, 0);
            }
        }

        public void BuildMesh()
        {
            using var profile = GenerationMetrics.Measure("mesh_total");
            /* Publish the flag before checking Disposed so the dispose routine cannot miss running work. */
            if (Interlocked.Exchange(ref _isBuilding, 1) != 0) return;
            ResizableHeapAllocator allocator = null;
            var uploadQueued = false;
            try
            {
                if (Disposed || !IsGenerated || !Landscape.BlocksSetted || !Landscape.StructuresPlaced) return;
                if (_terrainBuilder.Sparsity == null || !_terrainBuilder.Sparsity.IsComplete) BuildSparsity();
                var buildingLod = Lod;
                if (buildingLod <= BiomeGenerator.MaxLodForPlants && !Landscape.LodPlantsPlaced)
                    /* Before PrepareForBuilding, so the rebuild requests these plants raise are consumed by this build */
                    lock (_blocksLock) Landscape.PlaceLodPlants(_regionCache);
                PrepareForBuilding();
                using var lodProfile = GenerationMetrics.Measure(MeshLodPhase(buildingLod));
                allocator = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 16);
                SetupCollider(allocator, buildingLod);
                if (!allocator.IsEmpty) throw new ArgumentOutOfRangeException("Detected memory leak");

                var output = CreateTerrainMesh(allocator, buildingLod);
                if (output == null) return;
                SetChunkStatus(output);
                output = AddStructuresMeshes(allocator, output, buildingLod);
                if (output == null) return;

                /* On success the allocator is released by the queued upload */
                uploadQueued = UploadMesh(allocator, output, buildingLod);
                if (uploadQueued) FinishUpload(buildingLod);
            }
            catch
            {
                BuildedCompletely = false;
                throw;
            }
            finally
            {
                if (!uploadQueued) allocator?.Dispose();
                Interlocked.Exchange(ref _isBuilding, 0);
            }
        }

        private static string MeshLodPhase(int Lod) => Lod switch
        {
            1 => "mesh_lod1", 2 => "mesh_lod2", 4 => "mesh_lod4", 8 => "mesh_lod8", _ => "mesh_lod_other"
        };

        private void SetupCollider(IAllocator Allocator, int BuildingLod)
        {
            using var profile = GenerationMetrics.Measure("collision");
            if (BuildingLod == 1 || BuildingLod == 2)
            {
                var mesh = CreateCollisionTerrainMesh(Allocator);
                if (!mesh.IsEmpty && !Disposed)
                    BulletPhysics.AddChunk(Position.Xz(), mesh, Mesh.CollisionShapes, Mesh.Offsets);
                mesh.Dispose();
            }
            else
            {
                BulletPhysics.RemoveChunk(Position.Xz());
            }
        }

        private void BuildSparsity()
        {
            using var profile = GenerationMetrics.Measure("sparsity");
            /* We should build the sparsity data when all the neighbours exist */
            _terrainBuilder.Sparsity = ChunkSparsity.From(this);
        }

        private NativeVertexData CreateCollisionTerrainMesh(IAllocator Allocator)
        {
            lock (_blocksLock)
            {
                return _terrainBuilder.CreateTerrainCollisionMesh(_regionCache, Allocator);
            }
        }

        private ChunkMeshBuildOutput CreateTerrainMesh(IAllocator Allocator, int LevelOfDetail)
        {
            using var profile = GenerationMetrics.Measure("terrain_mesh");
            lock (_blocksLock)
            {
                return _terrainBuilder.CreateTerrainMesh(Allocator, LevelOfDetail, _regionCache);
            }
        }

        private ChunkMeshBuildOutput AddStructuresMeshes(IAllocator Allocator, ChunkMeshBuildOutput Input,
            int LevelOfDetail)
        {
            using var profile = GenerationMetrics.Measure("structure_mesh");
            return _structuresBuilder.AddStructuresMeshes(Allocator, Input, LevelOfDetail);
        }

        private void SetChunkStatus(ChunkMeshBuildOutput Input)
        {
            BuildedCompletely = !Input.Failed;
            Position = new Vector3(OffsetX, 0, OffsetZ);
            Mesh.IsGenerated = true;
            NeverBuilded = false;
        }

        private void PrepareForBuilding()
        {
            BuildedCompletely = false;
            _currentNeedsRebuildCount = Volatile.Read(ref _needsRebuildCount);
        }

        private void FinishUpload(int BuildedLod)
        {
            this.BuildedLod = BuildedLod;
            BuildedWithStructures = true;
            Interlocked.Add(ref _needsRebuildCount, -_currentNeedsRebuildCount);
        }

        /* Returns true when the upload was queued and now owns the allocator. */
        private bool UploadMesh(IAllocator InputAllocator, ChunkMeshBuildOutput Input, int BuildingLod)
        {
            using var profile = GenerationMetrics.Measure("prepare_upload");
            var meshInvalid = Input.StaticData.Colors.Count != Input.StaticData.Vertices.Count ||
                              Input.InstanceData.Colors.Count != Input.InstanceData.Vertices.Count ||
                              Input.InstanceData.Extradata.Count != Input.InstanceData.Vertices.Count ||
                              Input.StaticData.Extradata.Count != Input.StaticData.Vertices.Count;
            if (meshInvalid)
            {
                /* Leave BuildedCompletely false so the watcher schedules another build. */
                Log.WriteLine("Chunk index mismatch, skipping...");
                BuildedCompletely = false;
                Input.StaticData.Dispose();
                Input.InstanceData.Dispose();
                Input.WaterData.Dispose();
                return false;
            }

            NativeMeshBounds.Compute(Input.StaticData, out var staticMin, out var staticMax);
            staticMin.X -= OffsetX; staticMin.Z -= OffsetZ;
            staticMax.X -= OffsetX; staticMax.Z -= OffsetZ;

            Mesh.SetBounds(
                new Vector3(staticMin.X, staticMin.Y, staticMin.Z),
                new Vector3(staticMax.X, Math.Max(staticMax.Y, NativeMeshBounds.MaximumY(Input.WaterData)),
                    staticMax.Z)
            );
            using (var allocator = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 8))
            {
                Input.StaticData.Optimize(allocator);
                Input.InstanceData.Optimize(allocator);
                Input.WaterData.Optimize(allocator);
                //Input.StaticData.UniqueVertices();
            }

            Interlocked.Increment(ref _pendingUploads);
            DistributedExecuter.Execute(delegate
            {
                /* Uploads and World.RemoveChunk both run on the main thread, so a disposed chunk is never re-added. */
                if (Disposed)
                {
                    Input.StaticData.Dispose();
                    Input.InstanceData.Dispose();
                    Input.WaterData.Dispose();
                    InputAllocator.Dispose();
                    Interlocked.Decrement(ref _pendingUploads);
                    return;
                }

                using var uploadProfile = GenerationMetrics.Measure("gpu_upload");
                bool staticResult, instanceResult, waterResult;
                using (GenerationMetrics.Measure("gpu_upload_static"))
                    staticResult = WorldRenderer.UpdateStatic(new Vector2(OffsetX, OffsetZ), Input.StaticData);
                using (GenerationMetrics.Measure("gpu_upload_instance"))
                    instanceResult = WorldRenderer.UpdateInstance(new Vector2(OffsetX, OffsetZ), Input.InstanceData);
                using (GenerationMetrics.Measure("gpu_upload_water"))
                    waterResult = WorldRenderer.UpdateWater(new Vector2(OffsetX, OffsetZ), Input.WaterData);

                BuildedCompletely = BuildedCompletely && instanceResult && staticResult && waterResult;
                if (instanceResult && staticResult && waterResult) UploadedLod = BuildingLod;

                if (Mesh != null)
                {
                    Mesh.IsBuilded = true;
                    Mesh.Enabled = true;
                    Mesh.BuildedOnce = true;
                }

                Input.StaticData.Dispose();
                Input.InstanceData.Dispose();
                Input.WaterData.Dispose();
                InputAllocator.Dispose();
                Interlocked.Decrement(ref _pendingUploads);
            });
            return true;
        }

        public Block GetBlockAt(int X, int Y, int Z)
        {
            if (Disposed || !Landscape.BlocksSetted || Y >= BoundsY || Y < 0) return _defaultBlock;
            return this[X * BoundsZ * BoundsY + Y * BoundsZ + Z];
        }

        public void SetBlockAt(int X, int Y, int Z, BlockType Type)
        {
            lock (_blocksLock)
            {
                var blocks = _storage.Expand();
                blocks[X * BoundsZ * BoundsY + Y * BoundsZ + Z] =
                    new Block(Type, blocks[X * BoundsZ * BoundsY + Y * BoundsZ + Z].Density);
                /* Height and sparsity derive from the blocks; refresh them so queries and meshing see the edit. */
                _terrainBuilder.Sparsity = null;
                FillHeightCache(blocks, false);
                _columnExtents = ChunkColumnExtents.Build(blocks);
                Volatile.Write(ref _storage, BlockStorage.Compact(blocks));
            }

            Interlocked.Increment(ref _needsRebuildCount);
        }

        public int GetHighestY(int X, int Z)
        {
            return Volatile.Read(ref _heightCache)?[X * BoundsZ + Z] ?? 0;
        }

        public float GetHighest(int X, int Z)
        {
            if (Disposed || !Landscape.BlocksSetted) return 0;
            var y = GetHighestY(X, Z);
            var b1 = GetBlockAt(X, y, Z);
            return y + Mathf.Clamp(b1.Density, -0.0f, 0.65f);
        }

        public Block GetHighestBlockAt(int X, int Z)
        {
            if (Disposed || !Landscape.BlocksSetted) return new Block();
            return GetBlockAt(X, GetHighestY(X, Z), Z);
        }

        public void AddStaticElement(params VertexData[] Data)
        {
            if (Mesh == null) throw new ArgumentException("Failed to add static element");

            lock (Mesh.Elements)
            {
                for (var i = 0; i < Data.Length; i++)
                    Mesh.Elements.Add(Data[i]);
            }

            Interlocked.Increment(ref _needsRebuildCount);
        }

        public void RemoveStaticElement(params VertexData[] Data)
        {
            if (Mesh == null) throw new ArgumentException("Failed to remove static element");

            lock (Mesh.Elements)
            {
                for (var i = 0; i < Data.Length; i++)
                    Mesh.Elements.Remove(Data[i]);
            }

            Interlocked.Increment(ref _needsRebuildCount);
        }

        public void AddInstance(InstanceData Data, bool AffectedByLod = false)
        {
            if (Mesh == null) throw new ArgumentException("Failed to add instance data ");

            StaticBuffer.AddInstance(Data, AffectedByLod);
            Interlocked.Increment(ref _needsRebuildCount);
        }

        public void RemoveInstance(InstanceData Data)
        {
            if (Mesh == null) throw new ArgumentException("Failed to remove instance data ");

            StaticBuffer.RemoveInstance(Data);
            Interlocked.Increment(ref _needsRebuildCount);
        }

        public void AddCollisionShape(params CollisionShape[] Data)
        {
            if (Mesh == null) throw new ArgumentException("Failed to add collision shape");

            for (var i = 0; i < Data.Length; i++)
                Mesh.Add(Data[i]);
        }

        public void AnalyzeCompression()
        {
            /*
            if (_activityTimer.Tick() && !IsCompressed && BuildedCompletely)
            {
                _rleBlocks = CompressRLE(_blocks);
                _blocks = null;
            }*/
        }

        public void ForceDispose()
        {
            BulletPhysics.RemoveChunk(Position.Xz());
            Mesh?.Dispose();
            Landscape?.Dispose();
            ChunkTerrainMeshBuilder.ClearMapping(Position);
        }

        private sealed class BlockStorage
        {
            static BlockStorage()
            {
                if (1 << RowShift != BoundsZ || 1 << ColumnShift != ColumnSize)
                    throw new InvalidOperationException("Block storage shifts do not match the chunk bounds.");
            }

            public const int ColumnSize = BoundsY * BoundsZ;
            public const int RowShift = 5;
            public const int ColumnShift = 13;
            public static readonly BlockStorage Empty = new(Array.Empty<Block>(), 0, default);

            public readonly Block[] Blocks;
            public readonly uint Top;
            public readonly uint RowsSize;
            public readonly Block Above;

            private BlockStorage(Block[] Blocks, int Top, Block Above)
            {
                this.Blocks = Blocks;
                this.Top = (uint)Top;
                RowsSize = (uint)(Top * BoundsZ);
                this.Above = Above;
            }

            public static BlockStorage Wrap(Block[] Full) => new(Full, BoundsY, default);

            /* Keeps the layers below the highest one that differs from the topmost block. */
            public static BlockStorage Compact(Block[] Full)
            {
                var bits = MemoryMarshal.Cast<Block, ushort>(Full.AsSpan());
                var above = Full[ColumnSize - 1];
                Span<ushort> sky = stackalloc ushort[BoundsZ];
                sky.Fill(above._bits);
                var top = 0;
                for (var x = 0; x < BoundsX; ++x)
                for (var y = BoundsY - 1; y >= top; --y)
                {
                    if (bits.Slice(x * ColumnSize + y * BoundsZ, BoundsZ).SequenceEqual(sky)) continue;
                    top = y + 1;
                    break;
                }
                var blocks = new Block[BoundsX * top * BoundsZ];
                for (var x = 0; x < BoundsX; ++x)
                    Array.Copy(Full, x * ColumnSize, blocks, x * top * BoundsZ, top * BoundsZ);
                return new BlockStorage(blocks, top, above);
            }

            public Block[] Expand()
            {
                var full = new Block[BoundsX * ColumnSize];
                for (var x = 0; x < BoundsX; ++x)
                {
                    Array.Copy(Blocks, x * (int)RowsSize, full, x * ColumnSize, (int)RowsSize);
                    Array.Fill(full, Above, x * ColumnSize + (int)RowsSize, ColumnSize - (int)RowsSize);
                }
                return full;
            }
        }

        private static byte[] CompressRLE(Block[] Blocks)
        {
            ushort lastBits = 0;
            ushort count = 0;

            void Add(BinaryWriter Writer)
            {
                Writer.Write(lastBits);
                Writer.Write(count > 1);
                if (count > 1)
                    Writer.Write(count);
            }

            using (var ms = new MemoryStream())
            {
                using (var bw = new BinaryWriter(ms))
                {
                    for (var x = 0; x < BoundsX; ++x)
                    for (var y = 0; y < BoundsY; ++y)
                    for (var z = 0; z < BoundsZ; ++z)
                    {
                        var block = Blocks[x * BoundsY * BoundsZ + y * BoundsZ + z];
                        if (lastBits == block._bits)
                        {
                            count++;
                        }
                        else if (count != 0)
                        {
                            Add(bw);
                            lastBits = block._bits;
                            count = 1;
                        }
                        else
                        {
                            lastBits = block._bits;
                            count = 1;
                        }
                    }

                    Add(bw);
                }

                return ms.ToArray();
            }
        }

        private static Block[] DecompressRLE(byte[] RLE)
        {
            var blocks = new Block[BoundsX * BoundsZ * BoundsY];
            var index = 0;
            using (var ms = new MemoryStream(RLE))
            {
                using (var br = new BinaryReader(ms))
                {
                    while (ms.Position < ms.Length)
                    {
                        var bits = br.ReadUInt16();
                        var isMoreThanOne = br.ReadBoolean();
                        var count = 1;
                        if (isMoreThanOne)
                            count = br.ReadUInt16();

                        for (var i = 0; i < count; ++i) blocks[index++]._bits = bits;
                    }
                }
            }

            return blocks;
        }

        public void AddWaterDensity(int X, int Y, int Z)
        {
            lock (_waterLock)
            {
                if (_waterPositions == null) _waterPositions = new List<CoordinateHash3D>();
                var hash = new CoordinateHash3D(X, Y, Z);
                _waterPositions.Add(hash);
            }
        }

        internal void AddWaterDensities(List<CoordinateHash3D> Positions)
        {
            if (Positions.Count == 0) return;
            lock (_waterLock)
            {
                _waterPositions ??= new List<CoordinateHash3D>(Positions.Count);
                _waterPositions.AddRange(Positions);
            }
        }

        public NativeArray<CoordinateHash3D> GetWaterPositions(IAllocator Allocator)
        {
            lock (_waterLock)
            {
                return _waterPositions.ToNativeArray(Allocator);
            }
        }

        public void Test()
        {
            var sw = new Stopwatch();
            sw.Start();
            var bytes = CompressRLE(_storage.Expand());
            sw.Stop();
            Chat.Log($"RLE took '{sw.ElapsedMilliseconds}' MS and compressed 512KB into '{bytes.Length / 1024}'KB");
        }

        public int GetHighestWaterY(int X, int Z)
        {
            var nearestWaterBlockY = 0;
            for (var y = MaximumHeight; y > MinimumHeight; y--)
            {
                var block = GetBlockAt(X, y, Z);
                if (block.Type == BlockType.Water)
                {
                    nearestWaterBlockY = y;
                    break;
                }
            }

            return nearestWaterBlockY;
        }

        private IEnumerator DisposeCoroutine()
        {
            var time = 0f;
            /* Workers always clear these flags in finally blocks, so this only waits on work that is actually running.
             * Disposing early frees native noise and buffers that a worker may still be using. */
            while (IsBuilding || IsGenerating || Volatile.Read(ref _pendingUploads) > 0)
            {
                time += Time.DeltaTime;
                if (time > 30f)
                {
                    Log.WriteLine($"Chunk ({OffsetX}, {OffsetZ}) is still busy 30s after being disposed, forcing disposal.");
                    break;
                }
                yield return null;
            }

            ForceDispose();
        }
    }
}
