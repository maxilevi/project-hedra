/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 23/09/2017
 * Time: 03:13 p.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.EnvironmentSystem;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.IO;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Shaders;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Numerics;

namespace Hedra.Engine.Rendering
{
    /// <summary>
    ///     Description of WorldRenderer.
    /// </summary>
    public static class WorldRenderer
    {
        public const int NoShadowsFlag = -1;
        public const int NoHighlightFlag = -2;
        private static IntPtr[] _shadowOffsets;
        private static uint[] _shadowCounts;
        public static Shader WaterShader { get; private set; }
        public static Shader StaticShader { get; private set; }
        private static Shader StaticNearShader { get; set; }
        public static Shader FarTreeShader { get; private set; }
        public static float WaveMovement { get; private set; }
        public static BufferBalancer StaticBuffer { get; private set; }
        public static BufferBalancer InstanceBuffer { get; private set; }
        public static BufferBalancer WaterBuffer { get; private set; }
        public static bool ShowWaterBackfaces { get; set; }
        /// <summary>Draw commands issued by the last water draw; zero means no water pixels were written.</summary>
        public static int WaterCommandsDrawn { get; private set; }
        public static Texture3D NoiseTexture { get; private set; }
        public static Texture2D DuDvMap { get; private set; }
        public static Texture2D NormalMap { get; private set; }
        public static float WaterSmoothness { get; set; } = 1f;
        public static bool EnableCulling { get; set; } = true;
        public static Vector3 BakedOffset { get; set; }
        public static Vector3 Scale { get; set; } = Vector3.One;
        public static Vector3 Offset { get; set; }
        public static Matrix4x4 TransformationMatrix { get; set; } = Matrix4x4.Identity;

        public static void Initialize()
        {
            WaterShader = Shader.Build("Shaders/Water.vert", "Shaders/Water.frag");
            StaticShader = Shader.Build("Shaders/Static.vert", "Shaders/Static.frag");
            StaticNearShader = Shader.Build(
                new ShaderData { Name = "Static.vert", Path = "Shaders/Static.vert", Source = AssetManager.ReadShader("Shaders/Static.vert") }, null,
                new ShaderData { Name = "Static-near.frag", Path = "Shaders/Static.frag", Source = NoDiscard(), SourceFinder = NoDiscard });
            FarTreeShader = Shader.Build("Shaders/FarTrees.vert", "Shaders/Static.frag");

            OpenSimplexNoise.Load(123);
            var noiseValues = CreateNoiseArray(out var width, out var height, out var depth);
            Log.WriteLine("Creating 3D noise texture...");
            NoiseTexture = new Texture3D(noiseValues, width, height, depth);
            Log.WriteLine("Loading DuDvMap...");
            DuDvMap = new Texture2D("Assets/FX/waterDuDvMap.png", true);
            Log.WriteLine("Loading water normal map...");
            NormalMap = new Texture2D("Assets/FX/waterNormalMap.png", true);
        }

        public static float[] CreateNoiseArray(out int Width, out int Height, out int Depth)
        {
            const int width = 16, height = 16, depth = 16;
            var noiseValues = new float[width * height * depth];
            for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++)
            for (var z = 0; z < depth; z++)
                noiseValues[x * depth * height + y * depth + z] =
                    (float)OpenSimplexNoise.Evaluate(x * 0.6f, y * 0.6f, z * 0.6f) * .5f + .5f;

            Width = width;
            Height = height;
            Depth = depth;
            return noiseValues;
        }

        public static void Allocate()
        {
            StaticBuffer = new BufferBalancer(
                new WorldBuffer(PoolSize.Normal),
                new WorldBuffer(PoolSize.Normal),
                new WorldBuffer(PoolSize.Normal)
            );
            InstanceBuffer = new BufferBalancer(
                new WorldBuffer(PoolSize.Normal),
                new WorldBuffer(PoolSize.Normal),
                new WorldBuffer(PoolSize.Normal),
                new WorldBuffer(PoolSize.Small)
            );
            WaterBuffer = new BufferBalancer(
                new WorldBuffer(PoolSize.Normal),
                new WorldBuffer(PoolSize.Normal)
            );
            _shadowOffsets = new IntPtr[GeneralSettings.MaxChunks];
            _shadowCounts = new uint[GeneralSettings.MaxChunks];
        }

        private static string NoDiscard()
        {
            var source = AssetManager.ReadShader("Shaders/Static.frag");
            return source.Insert(source.IndexOf('\n') + 1, "#define HEDRA_NO_DISCARD\n");
        }

        public static void PrepareCameraMatrix()
        {
            Culling.BuildFrustum(GameManager.Player.View.ModelViewMatrix);
        }

        public static void PrepareShadowMatrix()
        {
            // Cull with this frame's light view; ShadowRenderer.Bind runs later in the frame.
            ShadowRenderer.UpdateMatrices();
            Culling.Frustum.SetMatrices(ShadowRenderer.DepthProj, ShadowRenderer.DepthView);
        }

        public static void ResetWaterCommands() => WaterCommandsDrawn = 0;

        /* Whether a water draw this frame would draw anything. */
        public static bool HasWaterToDraw(Dictionary<Vector2, Chunk> ToDraw)
        {
            return ToDraw.Count != 0 && !GameSettings.HideWorld && WaterBuffer.AnyDrawable(ToDraw);
        }

        public static void Render(Dictionary<Vector2, Chunk> ToDraw, Dictionary<Vector2, Chunk> ToDrawShadow,
            WorldRenderType Type)
        {
            if (Type == WorldRenderType.Water) WaterCommandsDrawn = 0;
            if (ToDraw.Count == 0 || GameSettings.HideWorld) return;
            if ((Type & WorldRenderType.Static) == WorldRenderType.Static)
            {
                TerrainDraw(ToDraw, ToDrawShadow);
                if ((Type & WorldRenderType.Instance) == WorldRenderType.Instance) InstanceDraw(ToDraw);
                StaticUnBind();
            }
            else if (Type == WorldRenderType.Water)
            {
                WaterDraw(ToDraw);
            }
        }

        private static void InstanceDraw(Dictionary<Vector2, Chunk> ToDraw)
        {
            FrameGpuProfiler.Mark("vegetation");
            StaticShader.SetUniform("Dither", GameSettings.SmoothLod ? 1 : 0);
            StaticShader.SetUniform("MaxDitherDistance", GameSettings.Quality
                ? GeneralSettings.MaxLod2DitherDistance
                : GeneralSettings.MaxLod1DitherDistance);
            StaticShader.SetUniform("MinDitherDistance", GameSettings.Quality
                ? GeneralSettings.MinLod2DitherDistance
                : GeneralSettings.MinLod1DitherDistance);

            InstanceBuffer.Draw(ToDraw);
        }

        private static void TerrainDraw(Dictionary<Vector2, Chunk> ToDraw, Dictionary<Vector2, Chunk> ShadowDraw)
        {
            if (GameSettings.Shadows && ShadowRenderer.RenderThisFrame)
            {
                FrameGpuProfiler.Mark("shadow-map");
                ShadowRenderer.Bind();
                StaticBuffer.DrawShadows(ShadowDraw, ref _shadowOffsets, ref _shadowCounts);
                ShadowRenderer.UnBind();
            }

            FrameGpuProfiler.Mark("terrain");
            if (!SplitByFog(ToDraw))
            {
                StaticBind(StaticShader);
                StaticBuffer.Draw(ToDraw);
            }
            else
            {
                DrawSplitTerrain();
            }

            // Either path leaves the complete shader bound.
            FrameGpuProfiler.Mark("far-terrain");
            FarTerrain.Draw(StaticShader);
            if (FarTerrain.HasTrees)
            {
                FrameGpuProfiler.Mark("far-trees");
                FarTreeShader.Bind();
                SetStaticUniforms(FarTreeShader);
                FarTerrain.DrawTrees(FarTreeShader);
                StaticShader.Bind();
            }
        }

        private static void DrawSplitTerrain()
        {
            // A shader that may discard turns off the GPU's hidden surface removal, so chunks
            // that are nowhere near the fog limit use the variant without the discard.
            if (_nearChunks.Count != 0)
            {
                StaticBind(StaticNearShader);
                StaticBuffer.Draw(_nearChunks);
                StaticNearShader.Unbind();
            }
            StaticBind(StaticShader);
            if (_farChunks.Count != 0) StaticBuffer.Draw(_farChunks);
        }

        private static readonly bool SplitTerrain = Environment.GetEnvironmentVariable("HEDRA_EXP_NODISCARD") != "0";
        private static Dictionary<Vector2, Chunk> _nearChunks, _farChunks;

        /* The static shader discards terrain past the fog (Visibility < 0.005) and, when Dither
         * is set, for level-of-detail dithering; terrain draws with Dither off. Chunks whose
         * farthest corner is safely inside the fog cannot reach the discard. */
        private static bool SplitByFog(Dictionary<Vector2, Chunk> ToDraw)
        {
            if (!SplitTerrain || Scale != Vector3.One || Offset != Vector3.Zero || TransformationMatrix != Matrix4x4.Identity) return false;
            var fog = SkyManager.FogManager;
            var fogRange = fog.MaxDistance - fog.MinDistance;
            if (!(fogRange > 0) || !float.IsFinite(fog.MaxDistance)) return false;
            if (_nearChunks == null || !ReferenceEquals(_nearChunks.Comparer, ToDraw.Comparer))
            {
                _nearChunks = new Dictionary<Vector2, Chunk>(ToDraw.Comparer);
                _farChunks = new Dictionary<Vector2, Chunk>(ToDraw.Comparer);
            }
            _nearChunks.Clear();
            _farChunks.Clear();
            // Margin for vegetation sway and the baked offset.
            var limit = fog.MaxDistance - fogRange * 0.005f - 16f - BakedOffset.Xz().Length();
            var player = GameManager.Player.Position.Xz();
            foreach (var pair in ToDraw)
            {
                var min = pair.Key;
                var dx = Math.Max(Math.Abs(player.X - min.X), Math.Abs(player.X - (min.X + Chunk.Width)));
                var dz = Math.Max(Math.Abs(player.Y - min.Y), Math.Abs(player.Y - (min.Y + Chunk.Width)));
                if (dx * dx + dz * dz < limit * limit) _nearChunks.Add(pair.Key, pair.Value);
                else _farChunks.Add(pair.Key, pair.Value);
            }
            return true;
        }

        private static void WaterDraw(Dictionary<Vector2, Chunk> ToDraw)
        {
            WaveMovement += Time.IndependentDeltaTime * Mathf.Radian * 32;
            //if (WaveMovement >= 5f)
            //    WaveMovement = 0;

            WaterBind();

            WaterCommandsDrawn = WaterBuffer.Draw(ToDraw);

            WaterUnBind();
        }

        public static void Remove(Vector2 ChunkOffset)
        {
            StaticBuffer.Remove(ChunkOffset);
            InstanceBuffer.Remove(ChunkOffset);
            WaterBuffer.Remove(ChunkOffset);
        }

        public static bool UpdateStatic(Vector2 Offset, NativeVertexData Data)
        {
            return StaticBuffer.Update(Offset, Data);
        }

        public static bool UpdateWater(Vector2 Offset, NativeVertexData Data)
        {
            return WaterBuffer.Update(Offset, Data);
        }

        public static bool UpdateInstance(Vector2 Offset, NativeVertexData Data)
        {
            return InstanceBuffer.Update(Offset, Data);
        }

        public static void Discard()
        {
            StaticBuffer.Discard();
            WaterBuffer.Discard();
            InstanceBuffer.Discard();
        }

        public static void ForceDiscard()
        {
            StaticBuffer.ForceDiscard();
            WaterBuffer.ForceDiscard();
            InstanceBuffer.ForceDiscard();
        }

        #region Binds

        private static void StaticBind(Shader Program)
        {
            Renderer.Disable(EnableCap.Blend);
            Program.Bind();
            SetStaticUniforms(Program);
        }

        /* Uniforms shared by every program that uses Static.frag, set on the bound shader. */
        private static void SetStaticUniforms(Shader Program)
        {
            Program.SetUniform("PlayerPosition", GameManager.Player.Position);
            Program.SetUniform("Dither", 0);
            // The variant without discards does not have it.
            if (Program != StaticNearShader) Program.SetUniform("InnerRadius", 0f);
            Program.SetUniform("BakedOffset", BakedOffset);
            Program.SetUniform("CloudShadow", GameManager.InStartMenu ? 0f : .3f * Mathf.Clamp((SkyManager.LastDayFactor - .35f) / .35f, 0, 1));
            Program.SetUniform("TimeFancyShadowDistanceUseShadows", new Vector4(
                !GameManager.InStartMenu ? Time.AccumulatedFrameTime : Time.IndependentAccumulatedFrameTime,
                GameSettings.Quality ? 1.0f : 0.0f,
                ShadowRenderer.ShadowDistance,
                GameSettings.ShadowQuality * (GameSettings.Shadows ? 1f : 0f)
            ));
            Program.SetUniform("Scale", Scale);
            Program.SetUniform("Offset", Offset);
            Program.SetUniform("TransformationMatrix", TransformationMatrix);

            var highlights = World.Highlighter.Highlights.Where(H => !H.OnlyWater).ToArray();
            Program.SetUniform("AreaCount", highlights.Length);
            Program["AreaPositions"] = highlights.Select(H => H.AreaPosition).ToArray();
            Program["AreaColors"] = highlights.Select(H => H.AreaColor).ToArray();

            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture3D, NoiseTexture.Id);
            Program.SetUniform("noiseTexture", 1);

            if (GameSettings.Shadows)
            {
                Program.SetUniform("ShadowMVP", ShadowRenderer.ShadowMvp);
                Renderer.ActiveTexture(TextureUnit.Texture0);
                Renderer.BindTexture(TextureTarget.Texture2D, ShadowRenderer.ShadowFbo.TextureId[0]);
                Program.SetUniform("ShadowTex", 0);
            }
        }

        private static void StaticUnBind()
        {
            /* Clear the texture units. */
            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture3D, 0);
            StaticShader.Unbind();
        }

        private static void WaterBind()
        {
            Renderer.BlendEquation(BlendEquationMode.FuncAdd);
            Renderer.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            if (!GameSettings.UseSSR)
                Renderer.Enable(EnableCap.Blend);

            WaterShader.Bind();
            WaterShader.SetUniform("PlayerPosition", GameManager.Player.Position);

            WaterShader.SetUniform("depthMap", 0);
            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D,
                GameSettings.SSAO && GameSettings.Quality ? DrawManager.MainBuffer.Ssao.DepthPass.TextureId[0] : 0);

            WaterShader.SetUniform("dudvMap", 1);
            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture2D, DuDvMap.Id);

            WaterShader.SetUniform("normalMap", 2);
            Renderer.ActiveTexture(TextureUnit.Texture2);
            Renderer.BindTexture(TextureTarget.Texture2D, NormalMap.Id);

            WaterShader.SetUniform("TransformationMatrix", TransformationMatrix);
            WaterShader.SetUniform("BakedOffset", BakedOffset);
            WaterShader.SetUniform("Scale", Scale);
            WaterShader.SetUniform("Offset", Offset);
            WaterShader.SetUniform("AreaCount", World.Highlighter.AreaCount);
            WaterShader["AreaPositions"] = World.Highlighter.AreaPositions;
            WaterShader["AreaColors"] = World.Highlighter.AreaColors;
            WaterShader.SetUniform("WaveMovement", WaveMovement);
            WaterShader.SetUniform("Smoothness", WaterSmoothness);
            WaterShader.SetUniform("useSSR", GameSettings.UseSSR ? 1f : 0f);

            //if (ShowWaterBackfaces) Renderer.Disable(EnableCap.CullFace);
        }

        private static void WaterUnBind()
        {
            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
            Renderer.ActiveTexture(TextureUnit.Texture2);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
            Renderer.ActiveTexture(TextureUnit.Texture3);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);

            Renderer.Disable(EnableCap.Blend);
            Renderer.Enable(EnableCap.CullFace);
            WaterShader.Unbind();
        }

        #endregion
    }

    [Flags]
    public enum WorldRenderType : byte
    {
        Static = 1,
        Water = 2,
        Instance = 4,
        StaticAndInstance = Static | Instance
    }
}