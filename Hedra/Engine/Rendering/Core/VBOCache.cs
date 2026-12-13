using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Hedra.Engine.Windowing;
using Hedra.Game;

namespace Hedra.Engine.Rendering.Core
{
    public static class VBOCache
    {
        private static readonly HashSet<uint> _uncachedVBOs;
        private static readonly Dictionary<string, uint> _hashedReferences;
        private static readonly Dictionary<uint, string> _hashesById;

        private static readonly Dictionary<uint, int> _referenceCounter;

        private static readonly SHA256 _hasher;

        static VBOCache()
        {
            _hasher = SHA256.Create();
            _hashedReferences = new Dictionary<string, uint>();
            _hashesById = new Dictionary<uint, string>();
            _referenceCounter = new Dictionary<uint, int>();
            _uncachedVBOs = new HashSet<uint>();
        }

        public static int CachedVBOs => _referenceCounter.Count;

        public static bool Exists<T>(T[] Data, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint, out uint Id)
        {
            Id = 0;
            var hash = Hash(Data, SizeInBytes, PointerType, BufferTarget, Hint);
            if (_hashedReferences.TryGetValue(hash, out Id))
            {
                _referenceCounter[Id]++;
                return true;
            }

            return false;
        }

        public static void Create<T>(T[] Data, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint, out uint Id) where T : unmanaged
        {
            var hash = Hash(Data, SizeInBytes, PointerType, BufferTarget, Hint);
            CreateCached(Data, SizeInBytes, PointerType, BufferTarget, Hint, hash, out Id);
        }

        public static uint Acquire<T>(T[] Data, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint) where T : unmanaged
        {
            var hash = Hash(Data, SizeInBytes, PointerType, BufferTarget, Hint);
            if (_hashedReferences.TryGetValue(hash, out var id))
            {
                _referenceCounter[id]++;
                return id;
            }
            CreateCached(Data, SizeInBytes, PointerType, BufferTarget, Hint, hash, out id);
            return id;
        }

        private static void CreateCached<T>(T[] Data, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint, string Hash, out uint Id) where T : unmanaged
        {
            DoCreate(Data, SizeInBytes, PointerType, BufferTarget, Hint, out Id);
            _hashedReferences.Add(Hash, Id);
            _hashesById.Add(Id, Hash);
        }

        private static void DoCreate<T>(T[] Data, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint, out uint Id) where T : unmanaged
        {
            DoCreate(Data, Data.Length, SizeInBytes, PointerType, BufferTarget, Hint, out Id);
        }

        private static void DoCreate<T>(T[] Data, int ElementCount, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint, out uint Id) where T : unmanaged
        {
            Renderer.GenBuffers(1, out Id);
            DoUpdate(Data, ElementCount, SizeInBytes, BufferTarget, Hint, Id);
            _referenceCounter.Add(Id, 1);
        }

        public static void Update<T>(T[] Data, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint, ref uint Id) where T : unmanaged
        {
            Update(Data, Data.Length, SizeInBytes, PointerType, BufferTarget, Hint, ref Id);
        }

        public static void Update<T>(T[] Data, int ElementCount, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint, ref uint Id) where T : unmanaged
        {
            if ((uint)ElementCount > (uint)Data.Length) throw new ArgumentOutOfRangeException(nameof(ElementCount));
            var originalId = Id;
            if (Id == 0) throw new ArgumentOutOfRangeException("VBO is invalid (disposed)");
            if (_referenceCounter[originalId] == 1)
            {
                var previousHash = _uncachedVBOs.Contains(originalId) ? null : HashFromId(originalId);
                DoUpdate(Data, ElementCount, SizeInBytes, BufferTarget, Hint, originalId);
                if (previousHash != null)
                {
                    _hashedReferences.Remove(previousHash);
                    _hashesById.Remove(originalId);
                    _uncachedVBOs.Add(Id);
                }
            }
            else
            {
                Delete(ref originalId);
                DoCreate(Data, ElementCount, SizeInBytes, PointerType, BufferTarget, Hint, out Id);
                _uncachedVBOs.Add(Id);
            }
        }

        private static void DoUpdate<T>(T[] Data, int ElementCount, int SizeInBytes, BufferTarget Target, BufferUsageHint Hint, uint Id)
            where T : unmanaged
        {
            // Uploads must not change the element buffer of the currently bound VAO.
            const BufferTarget uploadTarget = BufferTarget.CopyWriteBuffer;
            var dataBytes = checked(ElementCount * Marshal.SizeOf<T>());
            if (dataBytes > SizeInBytes) throw new ArgumentOutOfRangeException(nameof(SizeInBytes));
            Renderer.BindBuffer(uploadTarget, Id);
            Renderer.BufferData(uploadTarget, (IntPtr)SizeInBytes, IntPtr.Zero, Hint);
            if (dataBytes > 0)
                Renderer.BufferSubData(uploadTarget, IntPtr.Zero, (IntPtr)dataBytes, Data);
            Renderer.BindBuffer(uploadTarget, 0);
        }

        private static string HashFromId(uint Id)
        {
            return _hashesById[Id];
        }

        public static void Delete(ref uint Id)
        {
            if (Id == 0) return;
            _referenceCounter[Id]--;
            if (_referenceCounter[Id] == 0)
            {
                Renderer.DeleteBuffers(1, ref Id);
                _referenceCounter.Remove(Id);
                if (!_uncachedVBOs.Contains(Id))
                {
                    _hashedReferences.Remove(HashFromId(Id));
                    _hashesById.Remove(Id);
                }
                else
                    _uncachedVBOs.Remove(Id);
            }

            Id = 0;
        }

        private static string Hash<T>(T[] Data, int SizeInBytes, VertexAttribPointerType PointerType,
            BufferTarget BufferTarget, BufferUsageHint Hint)
        {
            var direct = TryGetBytes(Data, out var bytes);
            var dataLength = direct ? bytes.Length : checked((Data.Length != 0 ? Marshal.SizeOf(Data[0]) : 0) * Data.Length);
            var length = checked(dataLength + 4 * sizeof(int));
            var pool = ArrayPool<byte>.Shared;
            var byteArray = pool.Rent(length);
            try
            {
                if (direct) bytes.CopyTo(byteArray);
                else CopyTo(Data, byteArray);
                Span<int> settings = stackalloc int[4] { SizeInBytes, (int)PointerType, (int)BufferTarget, (int)Hint };
                MemoryMarshal.AsBytes(settings).CopyTo(byteArray.AsSpan(dataLength));
                // Rented arrays can be larger than requested and contain old data.
                // Only initialized payload bytes and upload settings define a VBO.
                return Hash(byteArray.AsSpan(0, length));
            }
            finally { pool.Return(byteArray); }
        }

        private static bool TryGetBytes(Array Data, out ReadOnlySpan<byte> Bytes)
        {
            // These buffer types have the same managed and marshaled layouts.
            // Keep the original marshaler for bool/char and custom struct layouts.
            switch (Data)
            {
                case Vector2[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case Vector3[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case Vector4[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case Matrix4x4[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case Quaternion[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case float[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case double[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case int[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case uint[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case short[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case ushort[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case long[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case ulong[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case byte[] data: Bytes = data; return true;
                case sbyte[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case IntPtr[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                case UIntPtr[] data: Bytes = MemoryMarshal.AsBytes(data.AsSpan()); return true;
                default: Bytes = default; return false;
            }
        }

        private static string Hash(ReadOnlySpan<byte> Bytes)
        {
            Span<byte> hash = stackalloc byte[32];
            if (!_hasher.TryComputeHash(Bytes, hash, out var length)) throw new InvalidOperationException("VBO hash failed");
            return Convert.ToHexString(hash.Slice(0, length));
        }

        private static void CopyTo<T>(T[] Structures, byte[] Array)
        {
            if (Structures.Length == 0) return;
            var size = Marshal.SizeOf(Structures[0]);
            var ptr = Marshal.AllocHGlobal(size);
            var offset = 0;
            for (var i = 0; i < Structures.Length; ++i)
            {
                Marshal.StructureToPtr(Structures[i], ptr, false);
                Marshal.Copy(ptr, Array, offset, size);
                offset += size;
            }

            Marshal.FreeHGlobal(ptr);
        }

        public static void Clear()
        {
            if (!GameSettings.TestingMode) throw new NotImplementedException();
            _uncachedVBOs.Clear();
            _hashedReferences.Clear();
            _hashesById.Clear();
            _referenceCounter.Clear();
        }
    }
}
