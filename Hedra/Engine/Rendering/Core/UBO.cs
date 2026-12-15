using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Hedra.Engine.Windowing;

namespace Hedra.Engine.Rendering.Core
{
    public abstract class UBO : GLObject<UBO>
    {
        protected static int BufferObjectBinding;
    }

    public sealed class UBO<T> : UBO where T : unmanaged
    {
        private readonly int _bindingPoint;
        private readonly int _size;
        private readonly int _allocatedSize;
        private static readonly bool Orphan = Environment.GetEnvironmentVariable("HEDRA_EXP_UBO_ORPHAN") == "1";
        private readonly string _uniformName;
        private readonly List<(Shader Shader, ShaderChangeEvent Handler)> _registrations = new();
        private uint _id;
        private T _lastValue;

        public UBO(string UniformName)
        {
            _bindingPoint = BufferObjectBinding++;
            _uniformName = UniformName;
            _size = Marshal.SizeOf(default(T));
            // std140 rounds a block's size up to a multiple of 16 (vec4). A buffer
            // smaller than GL_UNIFORM_BLOCK_DATA_SIZE is undefined behaviour, so
            // allocate the padded size while uploading only the struct's bytes.
            var allocatedSize = _allocatedSize = (_size + 15) & ~15;
            Renderer.GenBuffers(1, out _id);
            Renderer.BindBuffer(BufferTarget.UniformBuffer, Id);
            Renderer.BufferData(BufferTarget.UniformBuffer, (IntPtr)allocatedSize, IntPtr.Zero, BufferUsageHint.DynamicDraw);
            Renderer.BindBufferBase(BufferRangeTarget.UniformBuffer, _bindingPoint, (int)Id);
        }

        public override uint Id => _id;

        public void RegisterShader(Shader Entry)
        {
            void BindToShader()
            {
                var index = Renderer.GetUniformBlockIndex(Entry.ShaderId, _uniformName);
                if (index != -1)
                    Renderer.UniformBlockBinding(Entry.ShaderId, index, _bindingPoint);
            }

            if (_registrations.Exists(R => ReferenceEquals(R.Shader, Entry))) return;
            BindToShader();
            Entry.ShaderReloaded += BindToShader;
            _registrations.Add((Entry, BindToShader));
        }

        public void Update(T Data)
        {
            if (EqualityComparer<T>.Default.Equals(Data, _lastValue)) return;
            Renderer.BindBuffer(BufferTarget.UniformBuffer, Id);
            if (Orphan) Renderer.BufferData(BufferTarget.UniformBuffer, (IntPtr)_allocatedSize, IntPtr.Zero, BufferUsageHint.DynamicDraw);
            Renderer.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, (IntPtr)_size, ref Data);
            Renderer.BindBuffer(BufferTarget.UniformBuffer, 0);
            _lastValue = Data;
        }

        public override void Dispose()
        {
            if (_id == 0) return;
            base.Dispose();
            foreach (var (shader, handler) in _registrations) shader.ShaderReloaded -= handler;
            _registrations.Clear();
            Renderer.DeleteBuffers(1, ref _id);
            _id = 0;
        }
    }
}
