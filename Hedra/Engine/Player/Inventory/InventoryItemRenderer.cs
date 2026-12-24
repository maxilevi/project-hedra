using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.ItemSystem;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.UI;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Numerics;
using Hedra.Rendering;

namespace Hedra.Engine.Player.Inventory
{
    public class InventoryItemRenderer
    {
        public const float ZOffsetFactor = 5f;
        public static readonly FBO Framebuffer;
        private static float _itemRotation;
        private readonly int _length;
        private readonly VertexData[] _modelCache;
        private readonly ObjectMesh[] _models;
        private readonly Vector3[] _modelsSize;
        private readonly int _offset;
        private InventoryArray _array;

        static InventoryItemRenderer()
        {
            Framebuffer = new FBO(256, 256);
        }

        public InventoryItemRenderer(InventoryArray Array, int Offset, int Length)
        {
            _array = Array;
            _length = Length;
            _offset = Offset;
            _models = new ObjectMesh[_length];
            _modelsSize = new Vector3[_length];
            _modelCache = new VertexData[_length];
        }

        public void SetArray(InventoryArray New)
        {
            _array = New;
        }

        public void UpdateView()
        {
            var itemCount = 0;
            for (var i = 0; i < _length; i++)
            {
                if (_array[i + _offset] != null && _array[i + _offset].Model == _modelCache[i]) continue;
                if (_models[i] != null)
                {
                    _models[i].Dispose();
                    _models[i] = null;
                    _modelCache[i] = null;
                }

                if (_array[i + _offset] != null)
                {
                    _models[i] = BuildModel(_array[i + _offset].Model, out _modelsSize[i]);
                    _modelCache[i] = _array[i + _offset].Model;
                    itemCount++;
                }
            }
        }

        public static ObjectMesh BuildModel(VertexData Model, out Vector3 ModelSizes)
        {
            var model = CenterModel(Model.Clone());
            ModelSizes = new Vector3(
                model.SupportPoint(Vector3.UnitX).X - model.SupportPoint(-Vector3.UnitX).X,
                model.SupportPoint(Vector3.UnitY).Y - model.SupportPoint(-Vector3.UnitY).Y,
                model.SupportPoint(Vector3.UnitZ).Z - model.SupportPoint(-Vector3.UnitZ).Z
            );
            var mesh = ObjectMesh.FromVertexData(model);
            //mesh.BaseTint = EffectDescriber.EffectColorFromItem(Item);
            mesh.ApplyFog = false;
            DrawManager.RemoveObjectMesh(mesh);
            return mesh;
        }

        public uint Draw(int Id)
        {
            return Draw(_models[Id], _array[Id + _offset], true, _modelsSize[Id]);
        }

        public static uint Draw(ObjectMesh Mesh, bool IsWeapon, bool TiltIfWeapon, Vector3 Size)
        {
            var zoffset = ZOffsetFactor * Size.Length();
            return Draw(Mesh, IsWeapon, TiltIfWeapon, zoffset);
        }

        public static uint Draw(ObjectMesh Mesh, Item Item, bool TiltIfWeapon, Vector3 Size)
        {
            if (Item == null) return GUIRenderer.TransparentTexture;
            return Draw(Mesh, Item.IsWeapon, TiltIfWeapon, Size);
        }

        /*
         * Icons are drawn while the interface is being drawn to the screen. Switching to an
         * offscreen target in the middle of that splits the screen's render pass (the whole
         * screen is stored and reloaded) and every light colour change rewrites the lights
         * buffer, once per icon per frame. Each icon therefore gets its own target, and the
         * icons requested in the last frame are drawn together before the frame starts.
         */
        private const int IconSize = 256;
        private const int EvictAfterFrames = 120;
        private static readonly Dictionary<ObjectMesh, CachedIcon> Icons = new();
        private static readonly List<ObjectMesh> Evicted = new();
        private static int _frame;

        private sealed class CachedIcon
        {
            public FBO Target;
            public int RequestedFrame;
            public int RenderedFrame = -1;
            public bool Tilt;
            public float ZOffset;
            public float Rotation;
        }

        /// <summary>Draws the icons used last frame in one batch, before anything is drawn to the screen.</summary>
        public static void PrepareFrame()
        {
            _frame++;
            if (Icons.Count == 0) return;
            var pending = false;
            foreach (var pair in Icons)
            {
                if (_frame - pair.Value.RequestedFrame > EvictAfterFrames || pair.Key.Disposed) Evicted.Add(pair.Key);
                else if (pair.Value.RequestedFrame == _frame - 1) pending = true;
            }
            for (var i = 0; i < Evicted.Count; i++)
            {
                Icons[Evicted[i]].Target?.Dispose();
                Icons.Remove(Evicted[i]);
            }
            Evicted.Clear();
            if (!pending) return;

            var previousBound = Renderer.ShaderBound;
            var previousFBO = Renderer.FBOBound;
            var previousProjection = Renderer.ProjectionMatrix;
            var previousModelView = Renderer.ModelViewMatrix;
            var previousShadows = GameSettings.GlobalShadows;
            var currentDayColor = ShaderManager.LightColor;
            var depthTest = Renderer.CapHandler.IsEnabled(EnableCap.DepthTest);
            var blend = Renderer.CapHandler.IsEnabled(EnableCap.Blend);
            var cullFace = Renderer.CapHandler.IsEnabled(EnableCap.CullFace);
            GameSettings.GlobalShadows = false;
            ShaderManager.SetLightColorInTheSameThread(Vector3.One);
            foreach (var pair in Icons)
                if (pair.Value.RequestedFrame == _frame - 1)
                    Render(pair.Key, pair.Value);
            ShaderManager.SetLightColorInTheSameThread(currentDayColor);
            GameSettings.GlobalShadows = previousShadows;
            Renderer.LoadProjection(previousProjection);
            Renderer.LoadModelView(previousModelView);
            Renderer.BindFramebuffer(FramebufferTarget.Framebuffer, previousFBO);
            Renderer.Viewport(0, 0, GameSettings.DeviceWidth, GameSettings.DeviceHeight);
            Renderer.BindShader(previousBound);
            Renderer.CapHandler.Set(EnableCap.DepthTest, depthTest);
            Renderer.CapHandler.Set(EnableCap.Blend, blend);
            Renderer.CapHandler.Set(EnableCap.CullFace, cullFace);
        }

        private static void Render(ObjectMesh Mesh, CachedIcon Icon)
        {
            Icon.Target ??= new FBO(IconSize, IconSize);
            Icon.Rotation = _itemRotation;
            Icon.RenderedFrame = _frame;
            DrawMesh(Mesh, Icon.Tilt, Icon.ZOffset, Icon.Target);
        }

        private static uint Draw(ObjectMesh Mesh, bool IsWeapon, bool TiltIfWeapon = true, float ZOffset = 3.0f)
        {
            ZOffset = Math.Max(ZOffset, 3.0f);
            if (Mesh == null) return GUIRenderer.TransparentTexture;
            var willTilt = TiltIfWeapon && IsWeapon;
            if (!Icons.TryGetValue(Mesh, out var icon)) Icons.Add(Mesh, icon = new CachedIcon());
            icon.RequestedFrame = _frame;
            if (icon.RenderedFrame == _frame && icon.Tilt == willTilt && icon.ZOffset == ZOffset && icon.Rotation == _itemRotation)
                return icon.Target.TextureId[0];
            icon.Tilt = willTilt;
            icon.ZOffset = ZOffset;

            // Not drawn ahead (first use or changed): draw now, as before.
            var previousBound = Renderer.ShaderBound;
            var previousFBO = Renderer.FBOBound;
            var currentDayColor = ShaderManager.LightColor;
            var previousShadows = GameSettings.GlobalShadows;
            GameSettings.GlobalShadows = false;
            ShaderManager.SetLightColorInTheSameThread(Vector3.One);
            Render(Mesh, icon);
            ShaderManager.SetLightColorInTheSameThread(currentDayColor);
            GameSettings.GlobalShadows = previousShadows;
            Renderer.BindFramebuffer(FramebufferTarget.Framebuffer, previousFBO);
            Renderer.Viewport(0, 0, GameSettings.DeviceWidth, GameSettings.DeviceHeight);
            Renderer.BindShader(previousBound);
            Renderer.Disable(EnableCap.DepthTest);
            Renderer.Enable(EnableCap.Blend);
            return icon.Target.TextureId[0];
        }

        private static void DrawMesh(ObjectMesh Mesh, bool willTilt, float ZOffset, FBO Target)
        {
            Mesh.Rotation = new Vector3(0, _itemRotation, willTilt ? 45 : 0);
            Target.Bind();

            var meshPrematureCulling = Mesh.PrematureCulling;
            Mesh.PrematureCulling = false;

            /* The icon targets are square; any other aspect squashes every item. */
            var aspect = Target.Size.Width / (float)Target.Size.Height;
            var projectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(10 * Mathf.Radian, aspect, 1, 1024f);
            Renderer.LoadProjection(projectionMatrix);

            var lookAt = Matrix4x4.CreateLookAt(Vector3.UnitZ * ZOffset * (willTilt ? .75f : 1f), Vector3.Zero,
                Vector3.UnitY);
            Renderer.LoadModelView(lookAt);

            Renderer.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            Renderer.Enable(EnableCap.DepthTest);
            Renderer.Disable(EnableCap.Blend);

            Mesh.Draw();

            /*
            Renderer.BindFramebuffer(FramebufferTarget.DrawFramebuffer, ItemsFBO.BufferID);
            Renderer.BindFramebuffer(FramebufferTarget.ReadFramebuffer, MultisampleItemsFBO.BufferID);
            Renderer.BlitFramebuffer(0,GameSettings.Height,GameSettings.Width,0, 0,GameSettings.Height,GameSettings.Width,0
                               , ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
            
            Renderer.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
            Renderer.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
          */
            Mesh.PrematureCulling = meshPrematureCulling;
        }

        public static void Update()
        {
            _itemRotation += 25 * Time.DeltaTime;
        }

        private static VertexData CenterModel(VertexData Model)
        {
            Model.Center();
            return Model;
        }

        public static void Dispose()
        {
            foreach (var icon in Icons.Values) icon.Target?.Dispose();
            Icons.Clear();
            Framebuffer.Dispose();
        }
    }
}