using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Hedra.Engine.IO;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Hedra.Engine.Rendering.UI
{
    /// <summary>
    ///     Description of GUIRenderer.
    /// </summary>
    public class GUIRenderer : IDisposable
    {
        public static Shader Shader;
        private static bool _inited;
        private static VAO<Vector2> _vao;
        private static VBO<Vector2> _vbo;
        private readonly object _lock;
        private readonly Shader _defaultShader;
        private GuiTextureBatch _batch;
        public bool BatchTextures { get; set; } = true;
        private readonly List<TextureCommand> _renderableUIList;
        private readonly HashSet<TextureCommand> _renderableUISet;
        private readonly List<GUITexture> _textures;

        public GUIRenderer()
        {
            Shader = Shader.Build("Shaders/GUI.vert", "Shaders/GUI.frag");
            _defaultShader = Shader;
            _renderableUISet = new HashSet<TextureCommand>();
            _renderableUIList = new List<TextureCommand>();
            _textures = new List<GUITexture>();
            _vbo = new VBO<Vector2>(
                new[]
                {
                    new Vector2(1, 1),
                    new Vector2(-1, 1),
                    new Vector2(-1, -1),
                    new Vector2(1, -1),
                    new Vector2(1, 1),
                    new Vector2(-1, -1)
                }, 6 * HedraSize.Vector2, VertexAttribPointerType.Float);

            _vao = new VAO<Vector2>(_vbo);
            _lock = new object();
            var bmp = new Image<Rgba32>(1, 1);
            bmp[0, 0] = Color.Transparent;

        TransparentTexture = Graphics2D.LoadTexture(new BitmapObject
            {
                Bitmap = bmp,
                Path = "UI:TransparentTexture"
            });
            ImmortalTextures = new[] { TransparentTexture };
        }

        public static uint TransparentTexture { get; private set; }
        public static uint[] ImmortalTextures { get; private set; }

        public int DrawCount { get; private set; }
        public int RenderableCount => _renderableUISet.Count;
        public int TextureCount => _textures.Count;

        public void Dispose()
        {
            _batch?.Dispose();
            _vbo.Dispose();
        }

        public void DrawQuad()
        {
            _vao.Bind();
            Renderer.DrawArrays(PrimitiveType.Triangles, 0, _vbo.Count);
            _vao.Unbind();
        }

        public void Add(GUITexture Texture)
        {
            lock (_lock)
            {
                if (!_textures.Contains(Texture))
                    _textures.Add(Texture);
            }
        }

        public void Add(IRenderable Texture)
        {
            lock (_lock)
            {
                var command = new TextureCommand(Texture, DrawOrder.Before);
                _renderableUIList.Add(command);
                _renderableUISet.Add(command);
            }
        }

        public void Add(IRenderable Texture, DrawOrder Order)
        {
            lock (_lock)
            {
                var command = new TextureCommand(Texture, Order);
                _renderableUIList.Add(command);
                _renderableUISet.Add(command);
            }
        }

        public void Remove(GUITexture Texture)
        {
            lock (_lock)
            {
                if (_textures.Contains(Texture))
                    _textures.Remove(Texture);
            }
        }

        public void Remove(IRenderable Texture)
        {
            lock (_lock)
            {
                _renderableUIList.Remove(_renderableUIList.FirstOrDefault(Command => Command.Renderable == Texture));
                _renderableUISet.RemoveWhere(Command => Command.Renderable == Texture);
            }
        }

        public void Adjust()
        {
            lock (_lock)
            {
                foreach (var texture in _textures) texture.Adjust();

                foreach (var item in _renderableUISet)
                    if (item.Renderable is IAdjustable adjustable)
                        adjustable.Adjust();
            }
        }

        public void SendBack(GUITexture Texture)
        {
            _textures.Remove(Texture);
            _textures.Insert(0, Texture);
        }

        private static readonly string SkipTypes = Environment.GetEnvironmentVariable("HEDRA_EXP_SKIP_UI") ?? string.Empty;
        private static bool _loggedTypes;

        private static bool SkipRenderable(object Renderable)
        {
            var name = Renderable.GetType().Name;
            return SkipTypes == "*" || SkipTypes.Contains("," + name + ",") ||
                SkipTypes.Contains(",skills,") && Renderable is Hedra.Engine.SkillSystem.AbstractBaseSkill;
        }

        public void Draw()
        {
            if (!_loggedTypes && Environment.GetEnvironmentVariable("HEDRA_PROFILE") == "1" && _renderableUIList.Count > 0 && !GameManager.InStartMenu && !GameManager.IsLoading)
            {
                _loggedTypes = true;
                lock (_lock)
                    Log.WriteLine("UI_RENDERABLES " + string.Join(" ", _renderableUIList.GroupBy(R => R.Renderable.GetType().Name + "/" + R.Order).Select(G => $"{G.Key}x{G.Count()}")));
            }
            DrawCount = 0;
            lock (_lock)
            {
                for (var i = 0; i < _renderableUIList.Count; i++)
                    if (_renderableUIList[i].Order == DrawOrder.Before && !SkipRenderable(_renderableUIList[i].Renderable))
                        _renderableUIList[i].Renderable.Draw();
            }

            SetDraw();
            lock (_lock)
            {
                foreach (var texture in _textures)
                {
                    if (SkipTypes.Contains(",textures,")) break;
                    if (texture == null || !texture.Enabled || texture.Scale == Vector2.Zero) continue;
                    var batchable = BatchTextures && ReferenceEquals(Shader, _defaultShader) &&
                        Renderer.Provider is IMatrixArrayGLProvider && texture.IdPointer == null && texture.GetType() == typeof(GUITexture) &&
                        IsSmallBatchImage(texture);
                    if (!batchable) FlushBatch();
                    var id = texture.Id;
                    if (!IsValidId(id)) continue;
                    if (batchable && !(TextureRegistry.UsesLinearGuiFiltering(id) &&
                        TextureRegistry.UsesLinearGuiFiltering(texture.BackGroundId) &&
                        TextureRegistry.UsesLinearGuiFiltering(texture.MaskId)))
                    {
                        FlushBatch();
                        batchable = false;
                    }
                    if (batchable)
                    {
                        if (_batch == null) _batch = new GuiTextureBatch(this);
                        _batch.Begin();
                        DrawCount += _batch.Add(texture, id);
                    }
                    else
                    {
                        if (BaseDraw(texture, id, Shader)) DrawCount++;
                    }
                }
                FlushBatch();
            }

            UnsetDrawing();
            lock (_lock)
            {
                for (var i = 0; i < _renderableUIList.Count; i++)
                    if (_renderableUIList[i].Order == DrawOrder.After && !SkipRenderable(_renderableUIList[i].Renderable))
                        _renderableUIList[i].Renderable.Draw();
            }
        }

        private void FlushBatch()
        {
            if (_batch == null || !_batch.Active) return;
            DrawCount += _batch.Flush();
            _batch.End();
            Shader.Bind();
            LoadTextureUniforms(_batch.LastTexture, Shader);
        }

        private static bool IsSmallBatchImage(GUITexture Texture)
        {
            // Sampler selection costs more than a saved draw for large images.
            // Keep backgrounds and large panels on the original simple shader.
            var scale = Texture.Scale * InterfaceViewport.Scale;
            return Math.Abs(scale.X * scale.Y) * Math.Max(1, GameSettings.DeviceWidth) *
                Math.Max(1, GameSettings.DeviceHeight) <= 16384;
        }

        private bool BaseDraw(GUITexture Texture, uint Id, Shader CustomProgram)
        {
            if (Texture.Scale == Vector2.Zero || !Texture.Enabled) return false;

            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, Id);

            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture2D, Texture.BackGroundId);

            if (Texture.UseMask)
            {
                Renderer.ActiveTexture(TextureUnit.Texture2);
                Renderer.BindTexture(TextureTarget.Texture2D, Texture.MaskId);
            }

            LoadTextureUniforms(Texture, CustomProgram);
            DrawQuad();
            return true;
        }

        internal bool DrawBatchFallback(GUITexture Texture, uint Id)
        {
            Shader.Bind();
            return BaseDraw(Texture, Id, Shader);
        }

        private static void LoadTextureUniforms(GUITexture Texture, Shader CustomProgram)
        {
            CustomProgram.SetUniform("Texture", 0);
            CustomProgram.SetUniform("Background", 1);
            if (Texture.UseMask) CustomProgram.SetUniform("Mask", 2);
            CustomProgram.SetUniform("Scale", Texture.Scale * InterfaceViewport.Scale);
            CustomProgram.SetUniform("Position", GUITexture.Adjust(Texture.Position));
            CustomProgram.SetUniform("Flipped", Texture.IdPointer == null && !Texture.Flipped ? 0 : 1);
            CustomProgram.SetUniform("Opacity", Texture.Opacity);
            CustomProgram.SetUniform("Grayscale", Texture.Grayscale ? 1 : 0);
            CustomProgram.SetUniform("Tint", Texture.Tint);
            CustomProgram.SetUniform("Rotation", Math.Abs(Texture.Angle) < .05f ? Matrix4x4.Identity : Texture.RotationMatrix);
            CustomProgram.SetUniform("UseMask", Texture.UseMask ? 1 : 0);
        }

        public static void SetDraw(Shader CustomProgram = null)
        {
            (CustomProgram ?? Shader).Bind();
            Renderer.Enable(EnableCap.Blend);
            Renderer.Disable(EnableCap.DepthTest);
        }

        public static void UnsetDrawing(Shader CustomProgram = null)
        {
            Renderer.Enable(EnableCap.DepthTest);
            Renderer.Disable(EnableCap.Blend);
            Renderer.Enable(EnableCap.CullFace);
            (CustomProgram ?? Shader).Unbind();
            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
            Renderer.ActiveTexture(TextureUnit.Texture2);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
        }

        public static void SetTexture(uint Position, uint Id)
        {
            Renderer.ActiveTexture((TextureUnit)((uint)TextureUnit.Texture0 + Position));
            Renderer.BindTexture(TextureTarget.Texture2D, Id);
        }

        public void Draw(GUITexture Texture, Shader CustomProgram = null)
        {
            if (!Texture.Enabled) return;
            var id = Texture.Id;
            if (IsValidId(id))
            {
                SetDraw(CustomProgram);
                if (BaseDraw(Texture, id, CustomProgram ?? Shader)) DrawCount++;
                UnsetDrawing(CustomProgram);
            }
        }

        private static bool IsValidId(uint Id)
        {
            return Id != TransparentTexture && Id != 0;
        }
    }
}
