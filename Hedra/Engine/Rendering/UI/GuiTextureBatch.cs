using System;
using System.Numerics;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;

namespace Hedra.Engine.Rendering.UI
{
    // Preserve painter order; only adjacent ordinary GUI textures are combined.
    internal sealed class GuiTextureBatch : IDisposable
    {
        private const int Capacity = 32, TextureSlots = 8;
        private readonly GUIRenderer _owner;
        private readonly Shader _shader;
        private readonly VBO<Vector2> _vertices;
        private readonly VAO<Vector2> _vao;
        private readonly Matrix4x4[] _data = new Matrix4x4[Capacity];
        private readonly Vector4[] _bounds = new Vector4[Capacity];
        private readonly uint[] _textures = new uint[TextureSlots];
        private readonly uint[] _saved = new uint[TextureSlots - 2];
        private int _count, _used, _location;
        private bool _active, _savedState, _sawMask, _initialized, _disposed;
        private uint _lastId, _lastBackground, _lastMask;
        private bool _lastUsesMask;
        private GUITexture _firstTexture;
        private uint _firstId;
        public GUITexture LastTexture { get; private set; }
        public bool Active => _active;

        public GuiTextureBatch(GUIRenderer Owner)
        {
            _owner = Owner;
            _shader = Shader.Build("Shaders/GUIBatch.vert", "Shaders/GUIBatch.frag");
            _shader.ShaderReloaded += () => _initialized = false;
            _vertices = new VBO<Vector2>(new[] { new Vector2(1,1), new Vector2(-1,1), new Vector2(-1,-1),
                new Vector2(1,-1), new Vector2(1,1), new Vector2(-1,-1) }, 6 * HedraSize.Vector2, VertexAttribPointerType.Float);
            _vao = new VAO<Vector2>(_vertices);
        }

        public void Begin()
        {
            if (_active) return;
            _count = 0; _used = 1; _savedState = _sawMask = false;
            _textures[0] = GUIRenderer.TransparentTexture;
            _active = true;
        }

        private void SaveState()
        {
            if (_savedState) return;
            for (var i = 2; i < TextureSlots; i++)
            {
                Renderer.ActiveTexture((TextureUnit)((uint)TextureUnit.Texture0 + i));
                _saved[i - 2] = (uint)Renderer.GetInteger(GetPName.TextureBinding2D);
            }
            if (!_sawMask) _lastMask = _saved[0];
            _savedState = true;
        }

        private bool Overlaps(Vector4 Bounds)
        {
            for (var i = 0; i < _count; i++)
            {
                var other = _bounds[i];
                // Negating the separation test also treats nonfinite bounds
                // conservatively. Overlapping blends are faster as separate
                // draws on tile-based GPUs; preserve their painter order.
                if (!(Bounds.Z < other.X || other.Z < Bounds.X ||
                      Bounds.W < other.Y || other.W < Bounds.Y)) return true;
            }
            return false;
        }

        private int Find(uint Id)
        {
            if (Id == 0) return 0;
            for (var i = 1; i < _used; i++) if (_textures[i] == Id) return i;
            return -1;
        }

        private int Slot(uint Id)
        {
            var index = Find(Id);
            if (index >= 0) return index;
            _textures[_used] = Id; return _used++;
        }

        public int Add(GUITexture Texture, uint Id)
        {
            var scale = Texture.Scale * InterfaceViewport.Scale; var position = GUITexture.Adjust(Texture.Position);
            var rotation = Math.Abs(Texture.Angle) < .05f ? Matrix4x4.Identity : Texture.RotationMatrix;
            var extent = new Vector2(Math.Abs(scale.X) * (Math.Abs(rotation.M11) + Math.Abs(rotation.M21)),
                Math.Abs(scale.Y) * (Math.Abs(rotation.M12) + Math.Abs(rotation.M22)));
            var bounds = new Vector4(position - extent, position.X + extent.X, position.Y + extent.Y);
            var background = Texture.BackGroundId; var mask = Texture.MaskId;
            var additional = Find(Id) < 0 ? 1 : 0;
            if (background != Id && Find(background) < 0) additional++;
            if (mask != Id && mask != background && Find(mask) < 0) additional++;
            var draws = _count == Capacity || _used + additional > TextureSlots || Overlaps(bounds) ? Flush() : 0;
            if (_count == 0) { _firstTexture = Texture; _firstId = Id; }
            var primarySlot = Slot(Id); var backgroundSlot = Slot(background); var maskSlot = Slot(mask);
            var flags = primarySlot | backgroundSlot << 3 | maskSlot << 6 |
                (Texture.UseMask ? 512 : 0) | (Texture.Grayscale ? 1024 : 0) | (Texture.Flipped ? 2048 : 0);
            var tint = Texture.Tint;
            _bounds[_count] = bounds;
            _data[_count++] = new Matrix4x4(scale.X, scale.Y, position.X, position.Y,
                rotation.M11, rotation.M12, rotation.M21, rotation.M22,
                tint.X, tint.Y, tint.Z, tint.W, Texture.Opacity, flags, 0, 0);
            LastTexture = Texture; _lastId = Id; _lastBackground = background; _lastUsesMask = Texture.UseMask;
            if (Texture.UseMask) { _lastMask = mask; _sawMask = true; }
            return draws;
        }

        public int Flush()
        {
            if (_count == 0) return 0;
            if (_count == 1)
            {
                var drawn = _owner.DrawBatchFallback(_firstTexture, _firstId);
                _count = 0; _used = 1;
                return drawn ? 1 : 0;
            }
            SaveState();
            _shader.Bind();
            if (!_initialized)
            {
                for (var i = 0; i < TextureSlots; i++) _shader.SetUniform("Image" + i, i);
                _location = Renderer.GetUniformLocation(_shader.ShaderId, "Sprites[0]");
                _initialized = true;
            }
            for (var i = 0; i < TextureSlots; i++)
            {
                Renderer.ActiveTexture((TextureUnit)((uint)TextureUnit.Texture0 + i));
                Renderer.BindTexture(TextureTarget.Texture2D, i < _used ? _textures[i] : GUIRenderer.TransparentTexture);
            }
            if (!Renderer.TryUniformMatrix4x4Array(_location, false, _data.AsSpan(0, _count)))
                throw new InvalidOperationException("GUI batching requires matrix-array uploads");
            _vao.Bind();
            Renderer.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, _count);
            _vao.Unbind();
            _count = 0; _used = 1;
            return 1;
        }

        public void End()
        {
            if (!_active) return;
            _active = false;
            if (!_savedState) return;
            // Callbacks render item previews into shared textures. Restore the
            // legacy GUI state before invoking them, after flushing prior sprites.
            for (var i = 3; i < TextureSlots; i++)
            {
                Renderer.ActiveTexture((TextureUnit)((uint)TextureUnit.Texture0 + i));
                Renderer.BindTexture(TextureTarget.Texture2D, _saved[i - 2]);
            }
            Renderer.ActiveTexture(TextureUnit.Texture0); Renderer.BindTexture(TextureTarget.Texture2D, _lastId);
            Renderer.ActiveTexture(TextureUnit.Texture1); Renderer.BindTexture(TextureTarget.Texture2D, _lastBackground);
            Renderer.ActiveTexture(TextureUnit.Texture2); Renderer.BindTexture(TextureTarget.Texture2D, _lastMask);
            Renderer.ActiveTexture(_lastUsesMask ? TextureUnit.Texture2 : TextureUnit.Texture1);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _shader.Dispose(); _vao.Dispose(); _vertices.Dispose();
            _disposed = true;
        }
    }
}
