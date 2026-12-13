using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Hedra.Engine.Native;

namespace Hedra.Engine.Generation
{
    public class FastNoiseSIMD : IDisposable
    {
        private readonly IntPtr _native;
        private readonly object _lock = new object();
        private bool _disposed;
        private int _seed;

        public FastNoiseSIMD(int Seed)
        {
            _native = HedraCoreNative.fastnoise_createObject(Seed);
            _seed = Seed;
        }

        public int Seed
        {
            get => _seed;
            set
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    if (_seed != value)
                        HedraCoreNative.fastnoise_setSeed(_native, _seed = value);
                }
            }
        }

        public float PerturbAmp
        {
            set
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    HedraCoreNative.fastnoise_setPerturbAmp(_native, value);
                }
            }
        }

        public float PerturbFrequency
        {
            set
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    HedraCoreNative.fastnoise_setPerturbFrequency(_native, value);
                }
            }
        }

        public PerturbType PerturbType
        {
            set
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    HedraCoreNative.fastnoise_setPerturbType(_native, value);
                }
            }
        }

        public float Frequency
        {
            set
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    HedraCoreNative.fastnoise_setFrequency(_native, value);
                }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                /* Idempotent: a second call used to free the native object twice */
                if (_disposed) return;
                _disposed = true;
                HedraCoreNative.fastnoise_deleteObject(_native);
            }

            GC.SuppressFinalize(this);
        }

        public float[] GetSimplexSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getSimplexSet(_native, Offset.X, Offset.Y, Offset.Z, (int)Size.X,
                    (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetPerlinFractalSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getPerlinFractalSet(_native, Offset.X, Offset.Y, Offset.Z,
                    (int)Size.X, (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetPerlinSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getPerlinSet(_native, Offset.X, Offset.Y, Offset.Z, (int)Size.X,
                    (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetSimplexFractalSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getSimplexFractalSet(_native, Offset.X, Offset.Y, Offset.Z,
                    (int)Size.X, (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetCubicFractalSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getCubicFractalSet(_native, Offset.X, Offset.Y, Offset.Z,
                    (int)Size.X, (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetCubicSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getCubicSet(_native, Offset.X, Offset.Y, Offset.Z, (int)Size.X,
                    (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetValueFractalSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getValueFractalSet(_native, Offset.X, Offset.Y, Offset.Z,
                    (int)Size.X, (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetValueSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getValueSet(_native, Offset.X, Offset.Y, Offset.Z, (int)Size.X,
                    (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetCellularSetWithFrequency(Vector3 Offset, Vector3 Size, Vector3 Scale, float frequency)
        {
            var size = (int)(Size.X * Size.Y * Size.Z);
            /* Serialized with Dispose: freeing the native object mid-call is a use-after-free */
            lock (_lock)
            {
                if (_disposed) return new float[size];
                Frequency = frequency;
                var pointer = HedraCoreNative.fastnoise_getCellularSet(_native, Offset.X, Offset.Y, Offset.Z, (int)Size.X,
                    (int)Size.Y, (int)Size.Z, Scale.X, Scale.Y, Scale.Z);
                return PointerToSet(pointer, (uint)size);
            }
        }

        public float[] GetCellularSetWithFrequency(Vector2 Offset, Vector2 Size, Vector2 Scale, float frequency)
        {
            return GetCellularSetWithFrequency(new Vector3(Offset.X, 0, Offset.Y), new Vector3(Size.X, 1, Size.Y),
                new Vector3(Scale.X, 1, Scale.Y), frequency);
        }

        public float[] GetPerlinFractalSetWithFrequency(Vector2 Offset, Vector2 Size, Vector2 Scale, float frequency)
        {
            return GetPerlinFractalSetWithFrequency(new Vector3(Offset.X, 0, Offset.Y), new Vector3(Size.X, 1, Size.Y),
                new Vector3(Scale.X, 1, Scale.Y), frequency);
        }

        public float[] GetSimplexFractalSetWithFrequency(Vector2 Offset, Vector2 Size, Vector2 Scale, float frequency)
        {
            return GetSimplexFractalSetWithFrequency(new Vector3(Offset.X, 0, Offset.Y), new Vector3(Size.X, 1, Size.Y),
                new Vector3(Scale.X, 1, Scale.Y), frequency);
        }

        public float[] GetSimplexSetWithFrequency(Vector2 Offset, Vector2 Size, Vector2 Scale, float frequency)
        {
            return GetSimplexSetWithFrequency(new Vector3(Offset.X, 0, Offset.Y), new Vector3(Size.X, 1, Size.Y),
                new Vector3(Scale.X, 1, Scale.Y), frequency);
        }

        public float[] GetPerlinSetWithFrequency(Vector2 Offset, Vector2 Size, Vector2 Scale, float frequency)
        {
            return GetPerlinSetWithFrequency(new Vector3(Offset.X, 0, Offset.Y), new Vector3(Size.X, 1, Size.Y),
                new Vector3(Scale.X, 1, Scale.Y), frequency);
        }

        private float[] PointerToSet(IntPtr Address, uint Size)
        {
            try
            {
                var buffer = new float[Size];
                Marshal.Copy(Address, buffer, 0, buffer.Length);
                return buffer;
            }
            finally
            {
                HedraCoreNative.fastnoise_freeNoise(Address);
            }
        }

        ~FastNoiseSIMD()
        {
            Dispose();
        }
    }
}
