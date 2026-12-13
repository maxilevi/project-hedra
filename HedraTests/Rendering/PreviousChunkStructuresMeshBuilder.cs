using System;
using Hedra;
using Hedra.Engine;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.CacheSystem;
using Hedra.Engine.IO;
using Hedra.Engine.Native;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Geometry;
using Hedra.Framework;
using Hedra.Game;
using Hedra.Numerics;
using Hedra.Rendering;
using Microsoft.Scripting.Utils;

namespace HedraTests.Rendering
{
    public class PreviousChunkStructuresMeshBuilder
    {
        private static readonly Dictionary<int, float> LODMap = new Dictionary<int, float>
        {
            { 1, 0.9f },
            { 2, 0.7f },
            { 4, 0.4f },
            { 8, 0.25f }
        };

        private readonly Chunk _parent;

        public PreviousChunkStructuresMeshBuilder(Chunk Parent)
        {
            _parent = Parent;
        }

        public bool HasLodedElements { get; set; }

        private int OffsetX => _parent.OffsetX;
        private int OffsetZ => _parent.OffsetZ;
        private int BuildedLod => _parent.BuildedLod;
        private bool Disposed => _parent.Disposed;
        private ChunkMesh Mesh => _parent.Mesh;

        public ChunkMeshBuildOutput AddStructuresMeshes(IAllocator Allocator, ChunkMeshBuildOutput Input, int Lod)
        {
            List<VertexData> staticElements;
            try
            {
                staticElements = _parent.StaticElements.ToList();
            }
            catch (ArgumentOutOfRangeException e)
            {
                Log.WriteLine(e.Message);
                return null;
            }

            for (var i = 0; i < staticElements.Count; i++)
            {
                var clone = staticElements[i].NativeClone(Allocator);
                if (Lod > 1)
                {
                    clone.UniqueVertices();
                    MeshOptimizer.SimplifySloppy(Allocator, clone, LODMap[Lod]);
                    clone.Flat(Allocator);
                }
                else
                {
                   // clone.UniqueVertices();
                   // MeshOptimizer.Simplify(Allocator, clone, Array.Empty<uint>(), 0.85f);
                   // clone.Flat(Allocator);
                }

                if (clone.Extradata.Count != clone.Vertices.Count)
                {
                    float extraDataCount = clone.Vertices.Count - clone.Extradata.Count;
                    for (var k = 0; k < extraDataCount; k++) clone.Extradata.Add(0);
                }

                AddManually(
                    Input.StaticData.Vertices, Input.StaticData.Normals, Input.StaticData.Colors,
                    Input.StaticData.Extradata, Input.StaticData.Indices,
                    clone.Vertices, clone.Normals, clone.Colors, clone.Extradata, clone.Indices
                );
                clone.Dispose();
            }

            var nativeStatic = new NativeVertexData(Allocator);
            var nativeInstance = new NativeVertexData(Allocator);
            var distribution = new RandomDistribution();
            var instanceElements = Mesh.InstanceElements;
            for (var i = 0; i < instanceElements.Length; i++)
            {
                if (instanceElements[i].SkipOnLod && Lod != 1) continue;
                ProcessInstanceData(Allocator, instanceElements[i], nativeStatic, i, Lod, distribution,
                    instanceElements[i].CanSimplifyProgramatically ? LODMap[Lod] : -1);
            }

            var addGrass = GameSettings.Quality && Lod <= 2 || Lod == 1 && !GameSettings.Quality;
            if (addGrass)
            {
                var lodedInstanceElements = Mesh.LodAffectedInstanceElements;
                for (var i = 0; i < lodedInstanceElements.Length; i++)
                    ProcessInstanceData(Allocator, lodedInstanceElements[i], nativeInstance, i, Lod, distribution,
                        1f / Lod);
            }
            
            //Simplify(Allocator, nativeStatic);
            //Simplify(Allocator, nativeInstance);

            AddManually(
                Input.StaticData.Vertices, Input.StaticData.Normals, Input.StaticData.Colors,
                Input.StaticData.Extradata, Input.StaticData.Indices,
                nativeStatic.Vertices, nativeStatic.Normals, nativeStatic.Colors, nativeStatic.Extradata,
                nativeStatic.Indices
            );
            AddManually(
                Input.InstanceData.Vertices, Input.InstanceData.Normals, Input.InstanceData.Colors,
                Input.InstanceData.Extradata, Input.InstanceData.Indices,
                nativeInstance.Vertices, nativeInstance.Normals, nativeInstance.Colors, nativeInstance.Extradata,
                nativeInstance.Indices
            );
            nativeStatic.Dispose();
            nativeInstance.Dispose();
            return new ChunkMeshBuildOutput(Input.StaticData, Input.WaterData, Input.InstanceData, Input.Failed);
        }

        private static void Simplify(IAllocator Allocator, NativeVertexData Data)
        {
            Data.UniqueVertices();
            MeshOptimizer.Simplify(Allocator, Data, Array.Empty<uint>(), 0.5f);
            Data.Flat(Allocator);
        }
        
        private void ProcessInstanceData(IAllocator Allocator, InstanceData Instance, NativeVertexData Model, int Index,
            int Lod, RandomDistribution Distribution, float SimplificationThreshold = -1)
        {
            var element = Instance.Get(Lod);
            if (!(SimplificationThreshold > 0 && SimplificationThreshold < 1f) &&
                TryAppendInstance(element, Model, Index, Distribution)) return;
            var model = element.OriginalMesh.NativeClone(Allocator);
            model.Transform(element.TransMatrix);

            SetColor(model, element, Index, Distribution);
            SetExtraData(model, element, Distribution);
            if (SimplificationThreshold > 0 && SimplificationThreshold < 1f)
            {
                model.UniqueVertices();
                MeshOptimizer.SimplifySloppy(Allocator, model, SimplificationThreshold);
                model.Flat(Allocator);
            }

            AssertValidModel(model);
            PackAndAddModel(model, Model);
            model.Dispose();
        }

        private unsafe bool TryAppendInstance(InstanceData Element, NativeVertexData Target, int Index, RandomDistribution Distribution)
        {
            var source = Element.OriginalMesh;
            // Keep custom collections, callback-capable cache providers, graduated
            // colors, and malformed streams on the original preparation path.
            if (source == null || source.GetType() != typeof(VertexData) || Element.GraduateColor ||
                !SimpleCacheKey(Element.ColorCache) || !SimpleCacheKey(Element.ExtraDataCache)) return false;
            if ((Element.ColorCache != null || Element.ExtraDataCache != null) &&
                CacheManager.Provider.GetType() != typeof(CacheProvider)) return false;
            if (Element.ColorCache != null && !ReferenceEquals(CacheManager.CachedColors.Comparer, EqualityComparer<object>.Default)) return false;
            if (Element.ExtraDataCache != null && !ReferenceEquals(CacheManager.CachedExtradata.Comparer, EqualityComparer<object>.Default)) return false;

            var replacementColors = Element.ColorCache != null && CacheManager.CachedColors.ContainsKey(Element.ColorCache)
                ? CacheManager.CachedColors[Element.ColorCache] : Element.Colors;
            var replacementExtras = Element.ExtraDataCache != null && CacheManager.CachedExtradata.ContainsKey(Element.ExtraDataCache)
                ? CacheManager.CachedExtradata[Element.ExtraDataCache] : Element.ExtraData;
            if (replacementColors != null && Element.VariateColor && World.Provider?.GetType() != typeof(WorldProvider)) return false;
            var colors = replacementColors ?? source.Colors;
            var extras = replacementExtras ?? source.Extradata;
            if (!SimpleCollection(colors) || !SimpleCollection(extras)) return false;
            var resetExtras = replacementExtras != null && !Element.HasExtraData;
            var vertices = source.Vertices.Count;
            if (colors.Count != vertices || !resetExtras && extras.Count != vertices) return false;

            var vertexStart = Target.Vertices.Count;
            var normalStart = Target.Normals.Count;
            var colorStart = Target.Colors.Count;
            var extraStart = Target.Extradata.Count;
            var indexStart = Target.Indices.Count;
            Target.Vertices.AddRange(source.Vertices);
            Target.Colors.AddRange(colors);
            Target.Normals.AddRange(source.Normals);
            Target.Indices.AddRange(source.Indices);
            var indexCount = Target.Indices.Count - indexStart;
            if (resetExtras)
            {
                // Append zeros without allocating a temporary native model.
                for (var i = 0; i < vertices; i++) Target.Extradata.Add(0f);
            }
            else Target.Extradata.AddRange(extras);

            // Any append can relocate the arena. Resolve all buffer views only
            // after capacity growth is complete; the following loops allocate nothing.
            TransformAppended(Target, Element.TransMatrix, vertexStart, normalStart);
            if (replacementColors != null && Element.VariateColor)
            {
                Distribution.Seed = OffsetX + OffsetZ + World.Seed + Index;
                var variation = (Distribution.NextFloat() * 2f - 1f) * (24 / 256f);
                var colorsToVary = (Vector4*)Target.Colors.Pointer + colorStart;
                for (var i = 0; i < vertices; i++) colorsToVary[i] += new Vector4(variation, variation, variation, 0);
            }
            if (replacementExtras != null)
            {
                Distribution.Seed = Unique.GenerateSeed(Element.Position.Xz());
                var random = Distribution.NextFloat();
                var extrasToPack = (float*)Target.Extradata.Pointer + extraStart;
                for (var i = 0; i < vertices; i++)
                {
                    if (extrasToPack[i] != 0 && extrasToPack[i] != -10f)
                        extrasToPack[i] = Mathf.Pack(new Vector2(extrasToPack[i], random), 2048);
                    if (extrasToPack[i] == -10f) extrasToPack[i] = -1f;
                }
            }
            var outputColors = (Vector4*)Target.Colors.Pointer + colorStart;
            var outputExtras = (float*)Target.Extradata.Pointer + extraStart;
            var outputIndices = (uint*)Target.Indices.Pointer + indexStart;
            for (var i = 0; i < vertices; i++) outputColors[i] = new Vector4(outputColors[i].Xyz(), outputExtras[i]);
            var offset = (uint)vertexStart;
            for (var i = 0; i < indexCount; i++) outputIndices[i] = unchecked(outputIndices[i] + offset);
            return true;
        }

        private static unsafe void TransformAppended(NativeVertexData Mesh, Matrix4x4 Matrix, int VertexStart, int NormalStart)
        {
            var vertices = (Vector3*)Mesh.Vertices.Pointer;
            var normals = (Vector3*)Mesh.Normals.Pointer;
            for (var i = VertexStart; i < Mesh.Vertices.Count; i++) vertices[i] = Vector3.Transform(vertices[i], Matrix);
            var normalMat = Matrix.ClearScale().ClearTranslation().Inverted().Transposed();
            for (var i = NormalStart; i < Mesh.Normals.Count; i++) normals[i] = Vector3.TransformNormal(normals[i], normalMat);
        }

        private static bool SimpleCacheKey(object Key) => Key == null || Key.GetType() == typeof(object) || Key is float || Key is Vector4;
        private static bool SimpleCollection<T>(IList<T> Collection) => Collection != null &&
            (Collection.GetType() == typeof(List<T>) || Collection.GetType() == typeof(T[]));

        private static unsafe void PackAndAddModel(NativeVertexData InstanceModel, NativeVertexData Model)
        {
            var colors = (Vector4*)InstanceModel.Colors.Pointer;
            var extras = (float*)InstanceModel.Extradata.Pointer;
            for (var i = 0; i < InstanceModel.Extradata.Count; i++)
                colors[i] = new Vector4(colors[i].Xyz(), extras[i]);

            AddManually(
                Model.Vertices, Model.Normals, Model.Colors, Model.Extradata, Model.Indices,
                InstanceModel.Vertices, InstanceModel.Normals, InstanceModel.Colors, InstanceModel.Extradata,
                InstanceModel.Indices
            );
        }

        private static unsafe void AddManually(IList<Vector3> Vertices, IList<Vector3> Normals, IList<Vector4> Colors,
            IList<float> Extradata, IList<uint> Indices,
            IList<Vector3> NewVertices, IList<Vector3> NewNormals, IList<Vector4> NewColors, IList<float> NewExtradata,
            IList<uint> NewIndices)
        {
            /* Manually add these vertex data's for maximum performance */
            if (NewIndices is NativeList<uint> nativeIndices && Vertices is NativeList<Vector3>)
            {
                var indices = (uint*)nativeIndices.Pointer;
                var offset = (uint)Vertices.Count;
                for (var k = 0; k < nativeIndices.Count; k++) indices[k] = unchecked(indices[k] + offset);
            }
            else
                for (var k = 0; k < NewIndices.Count; k++) NewIndices[k] += (uint)Vertices.Count;

            Append(Vertices, NewVertices);
            Append(Colors, NewColors);
            Append(Normals, NewNormals);
            Append(Indices, NewIndices);
            Append(Extradata, NewExtradata);
        }

        private static void Append<T>(IList<T> Target, IList<T> Source) where T : unmanaged
        {
            if (Target is NativeList<T> native) native.AddRange(Source);
            else Target.AddRange(Source);
        }

        private void AssertValidModel(NativeVertexData Model)
        {
            if (_parent.Disposed) return;
            if (Model.Colors.Count != Model.Extradata.Count)
                throw new ArgumentOutOfRangeException(
                    $"Extradata '{Model.Extradata.Count}' or color '{Model.Colors.Count}' mismatch");

            if (Model.Colors.Count != Model.Vertices.Count)
                throw new ArgumentOutOfRangeException(
                    $"Vertex '{Model.Extradata.Count}' and color '{Model.Colors.Count}' mismatch");
        }

        private unsafe void SetColor(NativeVertexData Model, InstanceData Element, int Index, RandomDistribution Distribution)
        {
            var replacement = Element.ColorCache != null && CacheManager.CachedColors.ContainsKey(Element.ColorCache)
                ? CacheManager.CachedColors[Element.ColorCache]
                : Element.Colors;

            if (replacement == null) return;
            Model.Colors.Clear();
            Model.Colors.AddRange(replacement);

            if (Element.VariateColor)
            {
                Distribution.Seed = OffsetX + OffsetZ + World.Seed + Index;
                var variateFactor = (Distribution.NextFloat() * 2f - 1f) * (24 / 256f);
                var colors = (Vector4*)Model.Colors.Pointer;
                for (var l = 0; l < Model.Colors.Count; l++)
                    colors[l] += new Vector4(variateFactor, variateFactor, variateFactor, 0);
            }

            if (Model.Colors.Count != Model.Vertices.Count)
            {
                _parent.RemoveInstance(Element);
                Log.WriteLine(
                    $"Removed instance data '{Model.Name}' because of mismatch. ({Model.Colors.Count}|{Model.Vertices.Count})");
                return;
                //throw new ArgumentOutOfRangeException($"Color '{Model.Colors.Count}' and vertices '{Model.Vertices.Count}' mismatch. This is probably a cache collision");
            }

            if (Element.GraduateColor) Model.GraduateColor(Vector3.UnitY);
        }

        private static unsafe void SetExtraData(NativeVertexData Model, InstanceData Element, RandomDistribution Distribution)
        {
            var replacement = Element.ExtraDataCache != null &&
                              CacheManager.CachedExtradata.ContainsKey(Element.ExtraDataCache)
                ? CacheManager.CachedExtradata[Element.ExtraDataCache]
                : Element.ExtraData;

            if (replacement == null) return;
            Model.Extradata.Clear();
            Model.Extradata.AddRange(replacement);

            if (!Element.HasExtraData)
                Model.Extradata.Set(0, Model.Vertices.Count);

            /* Pack some randomness to the wind values */
            Distribution.Seed = Unique.GenerateSeed(Element.Position.Xz());
            var rng = Distribution.NextFloat();
            var extras = (float*)Model.Extradata.Pointer;
            for (var k = 0; k < Model.Extradata.Count; k++)
            {
                if (extras[k] != 0 && extras[k] != -10f)
                    extras[k] = Mathf.Pack(new Vector2(extras[k], rng), 2048);

                if (extras[k] == -10f)
                    extras[k] = -1f;
            }
        }
    }
}
