using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.BiomeSystem;
using Hedra.Core;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;
using Hedra.Engine.TreeSystem;
using Hedra.Rendering;
using Hedra.Numerics;

namespace Hedra.Engine.Rendering
{
    /* Low-poly stand-ins for the trees of the far terrain. Placement follows the real tree generator wherever it
     * does not need block data: the same forest mask, spacing noise, per-region design and size formula, and the
     * region's wood and leaf palettes. Every tree is one instance of a small shared mesh (FarTrees.vert scales,
     * turns and colours it), sitting on the far tile's surface: a forest reads as a forest at a few pixels per tree
     * for 48 bytes a tree. */
    public static class FarTrees
    {
        /* One candidate per far terrain sample; denser forests only add triangles that cover a pixel or two. */
        public const float Cell = 64;

        /* Per tree: base and height; leaf colour and rotation; wood colour and crown radius + 10 * shape. */
        public struct Instances
        {
            public Vector4[] Ground;
            public Vector4[] Leaf;
            public Vector4[] Wood;
            public int Count => Ground.Length;
            public float MaxY;
        }

        /* Shape ids, as the far tree shader reads them; they match the mesh's part ids. */
        private enum Shape
        {
            Bare = 0,
            Conifer = 1,
            Broadleaf = 2
        }

        /* Heights are the tile's displayed vertex heights (water already clamped to sea level) on a Size x Size
         * grid spaced Step apart from Origin; Grass marks the vertices coloured as grass; Regions are per vertex. */
        public static Instances Build(Vector2 Origin, int Size, float Step, float[] Heights, bool[] Grass, Region[] Regions)
        {
            var keys = new List<int>();
            var ground = new List<Vector4>();
            var leaves = new List<Vector4>();
            var woods = new List<Vector4>();
            var generator = World.TreeGenerator;
            var maxY = float.MinValue;
            if (generator == null) return Pack();
            var extraScale = new Random(World.Seed + 1111).NextFloat() * 5 + 4;
            var cells = (int)((Size - 1) * Step / Cell);
            for (var cx = 0; cx < cells; ++cx)
            for (var cz = 0; cz < cells; ++cz)
            {
                var cellOrigin = Origin + new Vector2(cx, cz) * Cell;
                var rng = new Random(Unique.GenerateSeed(cellOrigin));
                var position = cellOrigin + new Vector2(rng.NextFloat(), rng.NextFloat()) * Cell;
                var local = (position - Origin) / Step;
                var i = Math.Min((int)local.X, Size - 2);
                var j = Math.Min((int)local.Y, Size - 2);
                /* Only on grass: all four corners of the quad, so trees stay off beaches, rock and water. */
                if (!Grass[i * Size + j] || !Grass[(i + 1) * Size + j] || !Grass[i * Size + j + 1] ||
                    !Grass[(i + 1) * Size + j + 1]) continue;

                var world = new Vector3(position.X, 0, position.Y);
                if (generator.PlacementNoise(world) < 0) continue;
                var region = Regions[(int)Math.Round(local.X) * Size + (int)Math.Round(local.Y)];
                var spaceBetween = generator.SpaceNoise(position.X, position.Y);
                var noiseValue = Math.Min(Math.Max(0, Math.Abs(spaceBetween / 40f) * 1.05f) + .3f, 1.0f);
                if (spaceBetween < 0) spaceBetween = -spaceBetween * 16f;
                var spacing = spaceBetween + region.Trees.PrimaryDesign.Spacing;
                /* The real generator keeps trees at least `spacing` apart; thin the grid to about that density. */
                var keep = Math.Min(1f, Cell * Cell / (spacing * spacing));
                if (rng.NextFloat() >= keep) continue;

                var design = region.Trees.GetDesign((int)(World.GetNoise(position.X * .005f, position.Y * .005f) * 10000));
                var treeRng = new Random(Unique.GenerateSeed(position));
                var scale = (10 + treeRng.NextFloat() * 3.5f) * extraScale * .5f + 8 + treeRng.NextFloat() * 4f;
                scale *= noiseValue * 1.5f;
                var woodColor = region.Colors.WoodColors[treeRng.Next(0, region.Colors.WoodColors.Length)];
                var leafColor = region.Colors.LeavesColors[treeRng.Next(0, region.Colors.LeavesColors.Length)];
                var angle = treeRng.NextFloat() * MathF.PI * 2;
                Profile(design, out var shape, out var radius, out var woodTint, out var leafTint);

                /* The tree models are about 2.5 units tall before GenerateTree's scale * 1.5. */
                var height = scale * 1.5f * 2.5f;
                var y = HeightAt(Heights, Size, local, i, j);
                keys.Add(treeRng.Next());
                ground.Add(new Vector4(position.X, y, position.Y, height));
                leaves.Add(new Vector4(leafColor.Xyz() * leafTint, angle));
                woods.Add(new Vector4(woodColor.Xyz() * woodTint, radius + 10 * (int)shape));
                maxY = Math.Max(maxY, y + height);
            }

            return Pack();

            /* In random order, so the first N of a tile are an even sample of it at any N (see InstancesToDraw). */
            Instances Pack()
            {
                var order = new int[keys.Count];
                for (var k = 0; k < order.Length; ++k) order[k] = k;
                var sortKeys = keys.ToArray();
                Array.Sort(sortKeys, order);
                var result = new Instances
                {
                    Ground = new Vector4[order.Length], Leaf = new Vector4[order.Length], Wood = new Vector4[order.Length],
                    MaxY = maxY
                };
                for (var k = 0; k < order.Length; ++k)
                {
                    result.Ground[k] = ground[order[k]];
                    result.Leaf[k] = leaves[order[k]];
                    result.Wood[k] = woods[order[k]];
                }
                return result;
            }
        }

        /* Height of the far tile's own surface, following its triangulation (a,d,c) and (a,c,b), so trunks meet
         * the drawn ground instead of the true terrain, which can be metres away between samples. */
        private static float HeightAt(float[] Heights, int Size, Vector2 Local, int I, int J)
        {
            var u = Math.Clamp(Local.X - I, 0, 1);
            var v = Math.Clamp(Local.Y - J, 0, 1);
            var a = Heights[I * Size + J];
            var b = Heights[(I + 1) * Size + J];
            var c = Heights[(I + 1) * Size + J + 1];
            var d = Heights[I * Size + J + 1];
            return v >= u ? a + u * (c - d) + v * (d - a) : a + u * (b - a) + v * (c - b);
        }

        private static VBO<Vector3> _meshVertices;
        private static VBO<Vector4> _meshColors;
        private static VBO<Vector3> _meshNormals;

        private static readonly int[] LodFirst = new int[3];
        private static readonly int[] LodCount = new int[3];
        /* Share of a tile's trees drawn at each level and how much they grow to keep the forest's cover. */
        private static readonly float[] LodFraction = { 1f, .55f, .3f };

        public static int MeshFirst(int Lod) => LodFirst[Lod];
        public static int MeshCount(int Lod) => LodCount[Lod];
        public static float LodScale(int Lod) => MathF.Pow(LodFraction[Lod], -.25f);
        public static int InstancesToDraw(int Trees, int Lod) => Math.Max(1, (int)(Trees * LodFraction[Lod]));

        /* The unit tree every instance is drawn from, built once on the main thread. Units: y is a fraction of
         * the tree height (of the trunk height for the trunk), x and z of the crown or trunk radius. */
        public static VAO<Vector3, Vector4, Vector3> CreateVAO(VBO<Vector4> Ground, VBO<Vector4> Leaf, VBO<Vector4> Wood)
        {
            if (_meshVertices == null) BuildMesh();
            return new InstancedVAO(_meshVertices, _meshColors, _meshNormals, Ground, Leaf, Wood);
        }

        private static void BuildMesh()
        {
            var vertices = new List<Vector3>();
            var colors = new List<Vector4>();
            var normals = new List<Vector3>();
            const float shade = .75f;
            /* Three levels of detail one after another in the same buffer, each with all three parts. */
            for (var lod = 0; lod < 3; ++lod)
            {
                LodFirst[lod] = vertices.Count;
                var sides = lod == 0 ? 6 : lod == 1 ? 4 : 3;
                /* Trunk: a prism slightly sunk into the ground. */
                Lathe(0, new[] { (-.05f, 1f), (1f, 1f) }, lod == 0 ? 5 : 3, shade, shade, 0, 0);
                /* Conifer: a cone from just above the trunk base to the tip, closed underneath. */
                Lathe(1, new[] { (.18f, 1f) }, sides, shade, 1, lod == 0 ? .15f : 0, 1f);
                /* Broadleaf: a rounded crown, wider than tall and darker underneath; far away, two pyramids. */
                if (lod == 0) Lathe(2, new[] { (.5f, .75f), (.68f, 1f), (.86f, .75f) }, sides, shade, 1, .38f, 1f);
                /* Two rings keep the flat-topped silhouette; a single ring reads as a diamond. */
                else if (lod == 1) Lathe(2, new[] { (.55f, .9f), (.8f, .85f) }, 5, shade, 1, .4f, .97f);
                else Lathe(2, new[] { (.62f, 1f) }, sides, shade, 1, .4f, 1f);
                LodCount[lod] = vertices.Count - LodFirst[lod];
            }

            _meshVertices = new VBO<Vector3>(vertices.ToArray(), vertices.Count * HedraSize.Vector3, VertexAttribPointerType.Float);
            _meshColors = new VBO<Vector4>(colors.ToArray(), colors.Count * HedraSize.Vector4, VertexAttribPointerType.Float);
            _meshNormals = new VBO<Vector3>(normals.ToArray(), normals.Count * HedraSize.Vector3, VertexAttribPointerType.Float);

            /* Rings at (height, radius), joined by bands; Bottom and Top close the ends with a point (0 = open). */
            void Lathe(int Part, (float Y, float R)[] Rings, int Sides, float BottomShade, float TopShade, float Bottom,
                float Top)
            {
                Vector3 At(int Ring, int Side)
                {
                    var a = Side * MathF.PI * 2 / Sides;
                    return new Vector3(MathF.Cos(a) * Rings[Ring].R, Rings[Ring].Y, MathF.Sin(a) * Rings[Ring].R);
                }

                for (var k = 0; k < Sides; ++k)
                {
                    var n = (k + 1) % Sides;
                    if (Bottom > 0) Triangle(At(0, k), new Vector3(0, Bottom, 0), At(0, n), BottomShade);
                    for (var r = 0; r + 1 < Rings.Length; ++r)
                    {
                        var shadeBand = r == 0 && Rings.Length > 2 ? (BottomShade + TopShade) * .5f : TopShade;
                        Triangle(At(r, k), At(r, n), At(r + 1, n), shadeBand);
                        Triangle(At(r, k), At(r + 1, n), At(r + 1, k), shadeBand);
                    }
                    if (Top > 0) Triangle(At(Rings.Length - 1, k), At(Rings.Length - 1, n), new Vector3(0, Top, 0), TopShade);
                }

                void Triangle(Vector3 A, Vector3 B, Vector3 C, float Shade)
                {
                    var normal = Vector3.Cross(B - A, C - A);
                    var center = (A + B + C) / 3;
                    /* Face outwards (counter-clockwise from outside), whichever order the corners came in. */
                    var outward = new Vector3(center.X, 0, center.Z);
                    if (Vector3.Dot(normal, outward) < 0) (B, C) = (C, B);
                    normal = Vector3.Normalize(Vector3.Cross(B - A, C - A));
                    foreach (var v in new[] { A, B, C })
                    {
                        vertices.Add(v);
                        colors.Add(new Vector4(0, Shade, Part, 0));
                        normals.Add(normal);
                    }
                }
            }
        }

        /* The shared mesh on attributes 0-2 and three per-instance buffers on 3-5. */
        private sealed class InstancedVAO : VAO<Vector3, Vector4, Vector3>
        {
            public InstancedVAO(VBO<Vector3> Vertices, VBO<Vector4> Colors, VBO<Vector3> Normals, VBO<Vector4> Ground,
                VBO<Vector4> Leaf, VBO<Vector4> Wood) : base(Vertices, Colors, Normals)
            {
                AddInstanced(3, Ground);
                AddInstanced(4, Leaf);
                AddInstanced(5, Wood);
            }

            private void AddInstanced(int Position, VBO Buffer)
            {
                void Rebind()
                {
                    if (IsDisposed) return;
                    var previous = BeginRebind();
                    Buffer.Bind();
                    Renderer.VertexAttribPointer(Position, Buffer.Stride, Buffer.PointerType, false, 0);
                    Renderer.VertexAttribDivisor(Position, 1);
                    Buffer.Unbind();
                    EndRebind(previous);
                }

                Rebind();
                Add(Buffer);
                TrackRebind(Buffer, Rebind);
            }

            public override void Bind(bool EnableAttributes = true)
            {
                base.Bind(EnableAttributes);
                if (!EnableAttributes) return;
                Renderer.EnableVertexAttribArray(3);
                Renderer.EnableVertexAttribArray(4);
                Renderer.EnableVertexAttribArray(5);
            }

            public override void Unbind(bool DisableAttributes = true)
            {
                if (DisableAttributes)
                {
                    Renderer.DisableVertexAttribArray(3);
                    Renderer.DisableVertexAttribArray(4);
                    Renderer.DisableVertexAttribArray(5);
                }
                base.Unbind(DisableAttributes);
            }
        }

        /* Crown radius as a fraction of height and the leaf/wood tints each design paints with. */
        private static void Profile(TreeDesign Design, out Shape Shape, out float Radius, out float WoodTint,
            out float LeafTint)
        {
            WoodTint = 1;
            switch (Design)
            {
                case PineDesign:
                    Shape = Shape.Conifer; Radius = .24f; LeafTint = .6f; break;
                case CypressDesign:
                    Shape = Shape.Conifer; Radius = .13f; LeafTint = .95f; break;
                case TallDesign:
                    Shape = Shape.Conifer; Radius = .25f; LeafTint = .8f; break;
                case OakDesign:
                    Shape = Shape.Broadleaf; Radius = .35f; LeafTint = .8f; break;
                case AppleDesign:
                    Shape = Shape.Broadleaf; Radius = .4f; LeafTint = .95f; break;
                case WillowDesign:
                    Shape = Shape.Broadleaf; Radius = .4f; LeafTint = .45f; WoodTint = .75f; break;
                case DeadTreeDesign:
                    Shape = Shape.Bare; Radius = .1f; LeafTint = 1; break;
                default:
                    Shape = Shape.Broadleaf; Radius = .32f; LeafTint = 1; break;
            }
        }
    }
}
