using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Hedra.BiomeSystem;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Windowing;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.IO;
using Hedra.Engine.Management;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine.StructureSystem;
using Hedra.Engine.WorldBuilding;
using Hedra.Numerics;
using Hedra.Game;
using Hedra.Rendering;

namespace Hedra.Engine.Rendering
{
    /* A coarse shape-and-colour terrain drawn beyond the loaded chunks, so the view can reach far further than
     * full chunks allow (a view distance of 256 would be ~51,000 chunks). It is sampled from the world's height
     * function in tiles of 16x16 chunks, one vertex every 64 units, and drawn with the terrain shader so lighting
     * and fog match; fragments inside the area covered by loaded chunks are discarded. It has no trees,
     * structures or collision. */
    public static class FarTerrain
    {
        public const float TileSize = Chunk.Width * 16;
        private const int Quads = 32;
        private const float Step = TileSize / Quads;
        private const int MaxConcurrentBuilds = 2;
        private const int MaxUploadsPerFrame = 4;

        private static readonly Dictionary<(int X, int Z), Tile> Tiles = new Dictionary<(int X, int Z), Tile>();
        private static readonly HashSet<(int X, int Z)> Building = new HashSet<(int X, int Z)>();
        private static readonly ConcurrentQueue<TileData> Ready = new ConcurrentQueue<TileData>();
        private static readonly List<(int X, int Z)> Wanted = new List<(int X, int Z)>();
        private static VBO<uint> _indices;
        private static int _generation;
        private static int _seed;

        /* Distance, in world units, the far terrain reaches; zero when it is off. */
        public static float Radius => GameSettings.FarViewDistance > GeneralSettings.MaxLoadingRadius
            ? GameSettings.FarViewDistance * 0.5f * Chunk.Width
            : 0;

        public static bool Enabled => Radius > 0 && World.IsGenerated && !GameManager.InStartMenu &&
                                      !GameManager.IsLoading;

        public static int TileCount => Tiles.Count;

        /* Loaded chunks cover a circle of this radius around the player; the far terrain is hidden inside it. */
        public static float InnerRadius
        {
            get
            {
                var loader = LocalPlayer.Instance?.Loader;
                return loader == null ? 0 : Math.Max(0, loader.ActiveChunks - 1.5f) * Chunk.Width;
            }
        }

        /* Main thread, once per frame: upload finished tiles, drop far ones and schedule missing ones. */
        public static void Update()
        {
            if (!Enabled || World.Seed != _seed)
            {
                Clear();
                _seed = World.Seed;
                if (!Enabled) return;
            }

            for (var i = 0; i < MaxUploadsPerFrame && Ready.TryDequeue(out var data); ++i)
            {
                Building.Remove(data.Key);
                if (data.Generation != _generation) continue;
                if (Tiles.TryGetValue(data.Key, out var old)) old.Dispose();
                Tiles[data.Key] = new Tile(data);
            }

            CollectWanted(LocalPlayer.Instance.Position);
            var wanted = new HashSet<(int X, int Z)>(Wanted);
            var stale = new List<(int X, int Z)>();
            foreach (var key in Tiles.Keys)
                if (!wanted.Contains(key)) stale.Add(key);
            foreach (var key in stale)
            {
                Tiles[key].Dispose();
                Tiles.Remove(key);
            }

            /* Wanted is sorted nearest first. */
            for (var i = 0; i < Wanted.Count && Building.Count < MaxConcurrentBuilds; ++i)
            {
                var key = Wanted[i];
                if (Tiles.ContainsKey(key) || Building.Contains(key)) continue;
                Building.Add(key);
                var generation = _generation;
                Task.Run(() =>
                {
                    try
                    {
                        Ready.Enqueue(BuildTile(key, generation));
                    }
                    catch (Exception e)
                    {
                        Log.WriteLine($"Far terrain tile {key} failed: {e}");
                        Ready.Enqueue(new TileData { Key = key, Generation = -1 });
                    }
                });
            }
        }

        /* Called with the terrain shader bound and set up for a normal terrain pass. */
        public static void Draw(Shader StaticShader)
        {
            if (!Enabled || Tiles.Count == 0 || WorldRenderer.BakedOffset != Vector3.Zero) return;
            _indices ??= BuildIndices();
            StaticShader.SetUniform("InnerRadius", InnerRadius);
            foreach (var tile in Tiles.Values)
            {
                var min = tile.Min;
                var max = tile.Max;
                if (!Culling.Frustum.Contains(ref min, ref max)) continue;
                tile.Data.Bind();
                _indices.Bind();
                Renderer.DrawElements(PrimitiveType.Triangles, _indices.Count, DrawElementsType.UnsignedInt,
                    IntPtr.Zero);
                _indices.Unbind();
                tile.Data.Unbind();
            }
            StaticShader.SetUniform("InnerRadius", 0f);
        }

        private static void CollectWanted(Vector3 Center)
        {
            Wanted.Clear();
            var radius = Radius;
            var inner = InnerRadius;
            var range = (int)Math.Ceiling(radius / TileSize) + 1;
            var cx = (int)Math.Floor(Center.X / TileSize);
            var cz = (int)Math.Floor(Center.Z / TileSize);
            var center = new Vector2(Center.X, Center.Z);
            for (var x = cx - range; x <= cx + range; ++x)
            for (var z = cz - range; z <= cz + range; ++z)
            {
                var min = new Vector2(x, z) * TileSize;
                var max = min + new Vector2(TileSize);
                var nearest = Vector2.Clamp(center, min, max);
                if ((nearest - center).Length() > radius) continue;
                var farthest = new Vector2(
                    Math.Abs(center.X - min.X) > Math.Abs(center.X - max.X) ? min.X : max.X,
                    Math.Abs(center.Y - min.Y) > Math.Abs(center.Y - max.Y) ? min.Y : max.Y);
                /* Entirely covered by loaded chunks. */
                if ((farthest - center).Length() < inner) continue;
                Wanted.Add((x, z));
            }

            Wanted.Sort((A, B) => Distance(A).CompareTo(Distance(B)));

            float Distance((int X, int Z) Key)
            {
                var tileCenter = (new Vector2(Key.X, Key.Z) + new Vector2(.5f)) * TileSize;
                return (tileCenter - center).LengthSquared();
            }
        }

        private static TileData BuildTile((int X, int Z) Key, int Generation)
        {
            const int size = Quads + 1;
            var origin = new Vector2(Key.X, Key.Z) * TileSize;
            var landforms = LandformsNear(origin);
            /* One sample of border on each side for normals. */
            var heights = new float[size + 2, size + 2];
            var regions = new Region[size + 2, size + 2];
            for (var i = 0; i < size + 2; ++i)
            for (var j = 0; j < size + 2; ++j)
            {
                var x = origin.X + (i - 1) * Step;
                var z = origin.Y + (j - 1) * Step;
                var region = World.GetRegion(new Vector3(x, 0, z));
                regions[i, j] = region;
                heights[i, j] = region.Generation.GetMaxHeight(x, z) +
                                LandscapeGenerator.HandleLandforms(new Vector2(x, z), landforms);
            }

            var vertices = new Vector3[size * size];
            var colors = new Vector4[size * size];
            var normals = new Vector3[size * size];
            float minY = float.MaxValue, maxY = float.MinValue;
            for (var i = 0; i < size; ++i)
            for (var j = 0; j < size; ++j)
            {
                var h = heights[i + 1, j + 1];
                var water = h < BiomePool.SeaLevel;
                var y = water ? BiomePool.SeaLevel : h;
                var dx = Math.Max(heights[i + 2, j + 1], BiomePool.SeaLevel) - Math.Max(heights[i, j + 1], BiomePool.SeaLevel);
                var dz = Math.Max(heights[i + 1, j + 2], BiomePool.SeaLevel) - Math.Max(heights[i + 1, j], BiomePool.SeaLevel);
                var normal = Vector3.Normalize(new Vector3(-dx, 2 * Step, -dz));
                var colours = regions[i + 1, j + 1].Colors;
                var color = water ? colours.WaterColor
                    : h < BiomePool.SeaLevel + 2 ? colours.SandColor
                    : normal.Y < 0.8f ? colours.StoneColor
                    : GrassColor(colours, origin.X + i * Step, origin.Y + j * Step);
                var index = i * size + j;
                vertices[index] = new Vector3(origin.X + i * Step, y, origin.Y + j * Step);
                /* Alpha 0: plain terrain, no wind sway, shadows fade out with distance as usual. */
                colors[index] = new Vector4(color.X, color.Y, color.Z, 0);
                normals[index] = normal;
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            return new TileData
            {
                Key = Key,
                Generation = Generation,
                Vertices = vertices,
                Colors = colors,
                Normals = normals,
                Min = new Vector3(origin.X, minY, origin.Y),
                Max = new Vector3(origin.X + TileSize, maxY, origin.Y + TileSize)
            };
        }

        /* Landforms (mountains and the like) that can reach into a tile. Placement is deterministic per chunk
         * offset, so this mirrors LandformPlacer without registering anything with the world. */
        private static List<Landform> LandformsNear(Vector2 Origin)
        {
            const float margin = 2048;
            var rng = new RandomDistribution(true);
            var landforms = new List<Landform>();
            var start = World.ToChunkSpace(new Vector3(Origin.X - margin, 0, Origin.Y - margin));
            var count = (int)((TileSize + margin * 2) / Chunk.Width);
            for (var i = 0; i <= count; ++i)
            for (var j = 0; j <= count; ++j)
            {
                var landform = LandformPlacer.Create(start + new Vector2(i, j) * Chunk.Width, rng);
                if (landform != null) landforms.Add(landform);
            }
            return landforms;
        }

        /* Same palette blend the chunk mesher uses for grass, so far grass matches near grass. */
        private static Vector4 GrassColor(RegionColor Colors, float X, float Z)
        {
            var palette = Colors.GrassColors;
            /* Same as ChunkTerrainMeshBuilderHelper.DoGetColor's noise, including the small grass tint swirls. */
            var noise = (Math.Clamp(World.GetNoise(X * .00075f, Z * .00075f) + PlantSystem.Ground.GroundPatches.GrassTint(X, Z), -1f, .999f) + 1) * .5f;
            var levelSize = 1.0f / palette.Length;
            var index = (int)Math.Floor(noise / levelSize);
            var next = (int)Math.Ceiling(noise / levelSize);
            if (next >= palette.Length) next = 0;
            if (index >= palette.Length) index = palette.Length - 1;
            return Vector4.Lerp(palette[index], palette[next], noise / levelSize - (float)Math.Floor(noise / levelSize));
        }

        private static VBO<uint> BuildIndices()
        {
            const int size = Quads + 1;
            var indices = new uint[Quads * Quads * 6];
            var k = 0;
            for (var i = 0; i < Quads; ++i)
            for (var j = 0; j < Quads; ++j)
            {
                var a = (uint)(i * size + j);
                var b = (uint)((i + 1) * size + j);
                var c = (uint)((i + 1) * size + j + 1);
                var d = (uint)(i * size + j + 1);
                indices[k++] = a;
                indices[k++] = d;
                indices[k++] = c;
                indices[k++] = a;
                indices[k++] = c;
                indices[k++] = b;
            }

            return new VBO<uint>(indices, indices.Length * sizeof(uint), VertexAttribPointerType.UnsignedInt,
                BufferTarget.ElementArrayBuffer);
        }

        private static void Clear()
        {
            Interlocked.Increment(ref _generation);
            foreach (var tile in Tiles.Values) tile.Dispose();
            Tiles.Clear();
        }

        private sealed class TileData
        {
            public (int X, int Z) Key;
            public int Generation;
            public Vector3[] Vertices;
            public Vector4[] Colors;
            public Vector3[] Normals;
            public Vector3 Min;
            public Vector3 Max;
        }

        private sealed class Tile : IDisposable
        {
            private readonly VBO<Vector3> _vertices;
            private readonly VBO<Vector4> _colors;
            private readonly VBO<Vector3> _normals;

            public Tile(TileData Source)
            {
                _vertices = new VBO<Vector3>(Source.Vertices, Source.Vertices.Length * HedraSize.Vector3,
                    VertexAttribPointerType.Float);
                _colors = new VBO<Vector4>(Source.Colors, Source.Colors.Length * HedraSize.Vector4,
                    VertexAttribPointerType.Float);
                _normals = new VBO<Vector3>(Source.Normals, Source.Normals.Length * HedraSize.Vector3,
                    VertexAttribPointerType.Float);
                Data = new VAO<Vector3, Vector4, Vector3>(_vertices, _colors, _normals);
                Min = Source.Min;
                Max = Source.Max;
            }

            public VAO<Vector3, Vector4, Vector3> Data { get; }
            public Vector3 Min { get; }
            public Vector3 Max { get; }

            public void Dispose()
            {
                Data.Dispose();
                _vertices.Dispose();
                _colors.Dispose();
                _normals.Dispose();
            }
        }
    }
}
