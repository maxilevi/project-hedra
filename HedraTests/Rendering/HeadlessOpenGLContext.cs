using System;
using System.Runtime.InteropServices;
using Silk.NET.OpenGL;

namespace HedraTests.Rendering
{
    // CGL context only: no NSApplication, game, window, or drawable is created.
    internal sealed class HeadlessOpenGLContext : IDisposable
    {
        private const string Library = "/System/Library/Frameworks/OpenGL.framework/OpenGL";
        private readonly IntPtr _previous;
        private IntPtr _context;
        private IntPtr _library;
        public GL Api { get; }

        public HeadlessOpenGLContext()
        {
            _previous = CGLGetCurrentContext();
            var result = CGLChoosePixelFormat(new[] { 99, 0x4100, 73, 0 }, out var format, out _);
            if (result != 0 || format == IntPtr.Zero) throw new InvalidOperationException($"CGL pixel format error {result}");
            try { result = CGLCreateContext(format, IntPtr.Zero, out _context); }
            finally { CGLDestroyPixelFormat(format); }
            if (result != 0) throw new InvalidOperationException($"CGL context error {result}");
            try
            {
                result = CGLSetCurrentContext(_context);
                if (result != 0) throw new InvalidOperationException($"CGL current-context error {result}");
                _library = NativeLibrary.Load(Library);
                Api = GL.GetApi(name => NativeLibrary.TryGetExport(_library, name, out var pointer) ? pointer : IntPtr.Zero);
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            Api?.Dispose();
            if (_context != IntPtr.Zero)
            {
                CGLSetCurrentContext(_previous);
                CGLDestroyContext(_context);
                _context = IntPtr.Zero;
            }
            if (_library != IntPtr.Zero) { NativeLibrary.Free(_library); _library = IntPtr.Zero; }
        }

        [DllImport(Library)] private static extern int CGLChoosePixelFormat(int[] Attributes, out IntPtr Format, out int Count);
        [DllImport(Library)] private static extern int CGLCreateContext(IntPtr Format, IntPtr Share, out IntPtr Context);
        [DllImport(Library)] private static extern int CGLDestroyPixelFormat(IntPtr Format);
        [DllImport(Library)] private static extern int CGLSetCurrentContext(IntPtr Context);
        [DllImport(Library)] private static extern IntPtr CGLGetCurrentContext();
        [DllImport(Library)] private static extern int CGLDestroyContext(IntPtr Context);
    }
}
