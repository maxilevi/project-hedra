/*
 * Author: Zaphyk
 * Date: 04/02/2016
 * Time: 05:35 p.m.
 *
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Hedra.Engine.Bullet;
using Hedra.Engine.EnvironmentSystem;
using Hedra.Engine.IO;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine.Rendering.Particles;
using Hedra.Engine.Rendering.UI;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Rendering;

namespace Hedra.Engine.Management
{
    /// <summary>
    ///     A static class which acts as a layer between every Draw() method and the actual rendeirng
    /// </summary>
    public static class DrawManager
    {
        private static readonly object Lock = new object();
        private static readonly object TransparentLock = new object();
        private static readonly object ObjectMeshLock = new object();
        private static readonly HashSet<IRenderable> DrawFunctionsSet;
        private static readonly List<IRenderable> DrawFunctions;
        private static readonly List<IRenderable> TransparentObjects;
        private static readonly List<ObjectMesh> ObjectMeshes;
        private static bool _initialized;
        private static bool _refreshBuffer;

        static DrawManager()
        {
            DrawFunctionsSet = new HashSet<IRenderable>();
            DrawFunctions = new List<IRenderable>();
            ParticleRenderer = new List<IRenderable>();
            TrailRenderer = new List<IRenderable>();
            TransparentObjects = new List<IRenderable>();
            ObjectMeshes = new List<ObjectMesh>();
            UIRenderer = new GUIRenderer();
        }

        public static List<IRenderable> ParticleRenderer { get; }
        public static List<IRenderable> TrailRenderer { get; }
        public static GUIRenderer UIRenderer { get; }
        public static int CullableObjectsCount { get; private set; }
        public static int CulledObjectsCount { get; private set; }
        public static int DrawCalls { get; private set; }
        public static int VertsCount { get; private set; }
        public static MainFBO MainBuffer { get; private set; }

        public static void Add(IRenderable Renderable)
        {
#if DEBUG
            if (Renderable is ObjectMesh || Renderable is TrailRenderer || Renderable is ParticleSystem)
                throw new ArgumentOutOfRangeException(
                    $"This type of renderable ('{nameof(Renderable)}') is not supported");
#endif
            lock (Lock)
            {
                DrawFunctionsSet.Add(Renderable);
                DrawFunctions.Add(Renderable);
                CullableObjectsCount = DrawFunctions.Sum(D => D is ICullable ? 1 : 0);
            }
        }

        public static void Remove(IRenderable Renderable)
        {
#if DEBUG
            if (Renderable is ObjectMesh || Renderable is TrailRenderer || Renderable is ParticleSystem)
                throw new ArgumentOutOfRangeException(
                    $"This type of renderable ('{nameof(Renderable)}') is not supported");
#endif
            lock (Lock)
            {
                DrawFunctionsSet.Remove(Renderable);
                DrawFunctions.Remove(Renderable);
            }
        }

        public static void AddTransparent(IRenderable Renderable)
        {
            lock (TransparentLock)
            {
                TransparentObjects.Add(Renderable);
            }
        }

        public static void RemoveTransparent(IRenderable Renderable)
        {
            lock (TransparentLock)
            {
                TransparentObjects.Remove(Renderable);
            }
        }

        public static void AddObjectMesh(ObjectMesh Mesh)
        {
            lock (ObjectMeshLock)
            {
                ObjectMeshes.Add(Mesh);
            }
        }

        public static void RemoveObjectMesh(ObjectMesh Mesh)
        {
            lock (ObjectMeshLock)
            {
                ObjectMeshes.Remove(Mesh);
            }
        }

        private static void SetupDrawing()
        {
            World.CullTest();
        }

        private static readonly string Skip = "," + (Environment.GetEnvironmentVariable("HEDRA_EXP_SKIP") ?? "") + ",";
        private static bool Skipped(string Name) => Skip.Contains("," + Name + ",");

        private static void BulkDraw()
        {
            FrameGpuProfiler.Mark("sky");
            if (!Skipped("sky")) SkyManager.Draw();
            if (!Skipped("world")) World.Draw(WorldRenderType.StaticAndInstance);
            FrameGpuProfiler.Mark("occlusion");
            if (!Skipped("occ")) World.OccludeTest();
            FrameGpuProfiler.Mark("sky-behind");
            SkyManager.DrawBehindScene();
            FrameGpuProfiler.Mark("entities");
            if (Skipped("rest")) return;

            var drawedObjects = 0;
            var drawedCullableObjects = 0;
            lock (Lock)
            {
                for (var i = Skipped("entities") ? -1 : DrawFunctions.Count - 1; i > -1; i--)
                {
                    if (DrawFunctions[i] == null) continue;

                    if (DrawFunctions[i] is ICullable cullable)
                    {
                        if (!Culling.IsInside(cullable)) continue;
                        DrawFunctions[i].Draw();
                        drawedObjects++;
                        drawedCullableObjects++;
                    }
                    else
                    {
                        DrawFunctions[i].Draw();
                        drawedObjects++;
                    }
                }
            }

            FrameGpuProfiler.Mark("object-meshes");
            lock (ObjectMeshLock)
            {
                if (!Skipped("objects")) ObjectMeshBuffer.DrawBatched(ObjectMeshes);
            }

            FrameGpuProfiler.Mark("particles-and-transparency");
            Renderer.Enable(EnableCap.DepthTest);
            if (!GameSettings.UseSSR) World.Draw(WorldRenderType.Water);
            for (var i = TrailRenderer.Count - 1; i > -1; i--) TrailRenderer[i].Draw();
            for (var i = ParticleRenderer.Count - 1; i > -1; i--) ParticleRenderer[i].Draw();

            Culling.Draw();
            BulletPhysics.Draw();
            lock (TransparentLock)
            {
                for (var i = TransparentObjects.Count - 1; i > -1; i--)
                    if (TransparentObjects[i] is ICullable cullable)
                    {
                        if (!Culling.IsInside(cullable)) continue;
                        TransparentObjects[i].Draw();
                        drawedObjects++;
                        drawedCullableObjects++;
                    }
                    else
                    {
                        TransparentObjects[i].Draw();
                        drawedObjects++;
                    }
            }

            var worldCalls = 3; //Water + Static + Shadows
            CulledObjectsCount = CullableObjectsCount - drawedCullableObjects;
            DrawCalls = drawedObjects + UIRenderer.DrawCount + worldCalls;
        }

        /*
         * Clearing the screen at the start of the frame and then rendering offscreen makes the
         * GPU store the cleared screen and load it back for the final pass. Deferring the clear
         * to just before the first screen draw keeps it in the same pass.
         */
        public static bool ScreenClearPending { get; set; }

        public static void ClearScreenIfPending()
        {
            if (!ScreenClearPending) return;
            ScreenClearPending = false;
            Renderer.Clear(ClearBufferMask.DepthBufferBit | ClearBufferMask.ColorBufferBit | ClearBufferMask.StencilBufferBit);
        }

        public static void Draw()
        {
            VertsCount = 0;
            Player.Inventory.InventoryItemRenderer.PrepareFrame();
            ShadowRenderer.BeginFrame();
            if (MainBuffer.Enabled || _refreshBuffer)
            {
                FrameGpuProfiler.Mark("world-scene");
                SetupDrawing();
                MainBuffer.CaptureData();
                BulkDraw();
                MainBuffer.UnCaptureData();
                _refreshBuffer = false;
            }

            if (!Skipped("post")) MainBuffer.Draw();

            ClearScreenIfPending();
            FrameGpuProfiler.Mark("ui");
            if (!Skipped("ui")) UIRenderer.Draw();

            MainBuffer.Clear();

#if DEBUG
            {
                var code = Renderer.GetError();
                if (code != ErrorCode.NoError)
                    Log.WriteResult(false, "OpenGL error: " + code);
            }
#endif
        }

        public static void Load()
        {
            MainBuffer = new MainFBO
            {
                Enabled = true
            };
            _initialized = true;
        }

        public static void Resize()
        {
            if (MainBuffer == null ||
                MainBuffer.Default.Size.Width == GameSettings.RenderWidth &&
                MainBuffer.Default.Size.Height == GameSettings.RenderHeight) return;
            var previous = MainBuffer;
            MainBuffer = new MainFBO
            {
                Enabled = previous.Enabled,
                DirectPresentation = previous.DirectPresentation
            };
            MainBuffer.Ssao.UseDirectDepth = previous.Ssao.UseDirectDepth;
            previous.Dispose();
            // Paused menus keep a captured background. Regenerate it at the new size.
            _refreshBuffer = true;
        }

        public static void Dispose()
        {
            MainBuffer.Dispose();
            UIRenderer.Dispose();
        }
    }
}