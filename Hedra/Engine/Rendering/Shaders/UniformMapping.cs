using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Hedra.Engine.Rendering.Core;

namespace Hedra.Engine.Rendering.Shaders
{
    public class UniformMapping
    {
        private interface IValueCache
        {
            object BoxedValue { get; }
        }

        private sealed class ValueCache<T> : IValueCache where T : unmanaged
        {
            public T Value;
            public object Boxed;
            public IGLProvider Provider;
            public object BoxedValue => Boxed ??= Value;
        }

        private object _value;
        public UniformMapping(int Location, object Value, MappingType Type)
        {
            this.Location = Location;
            this.Value = Value;
            this.Type = Type;
        }

        public int Location { get; }
        public object Value
        {
            get => _value is IValueCache cache ? cache.BoxedValue : _value;
            set => _value = value;
        }
        internal Matrix4x4 MatrixValue => GetValue<Matrix4x4>();
        internal bool IsIntegerValue => _value is int || _value is ValueCache<int>;

        internal T GetValue<T>() where T : unmanaged => _value is ValueCache<T> cache ? cache.Value : (T)Value;

        internal bool Matches<T>(T Value, IGLProvider Provider) where T : unmanaged
        {
            if (!Loaded || !(_value is ValueCache<T> cache) || !ReferenceEquals(cache.Provider, Provider)) return false;
            // Numeric equality would lose signed zero and NaN payload changes.
            return MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref cache.Value, 1))
                .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Value, 1)));
        }

        internal void SetValue<T>(T Value) where T : unmanaged
        {
            if (!(_value is ValueCache<T> cache)) _value = cache = new ValueCache<T>();
            cache.Value = Value;
            cache.Boxed = null;
            cache.Provider = null;
        }

        internal void MarkLoaded<T>(IGLProvider Provider) where T : unmanaged
        {
            ((ValueCache<T>)_value).Provider = Provider;
            Loaded = true;
        }

        internal void SetMatrixValue(Matrix4x4 Value) => SetValue(Value);

        public bool Loaded { get; set; }
        public MappingType Type { get; }
    }
}
