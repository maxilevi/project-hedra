using System;
using Hedra.Engine.IO;
using Hedra.Engine.Management;
using Hedra.Game;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;
using Hedra.Rendering;

namespace Hedra.Engine.Rendering
{
    public class Texture2D : IDisposable
    {
        private readonly bool _ownsTexture;
        private bool _disposed;

        public Texture2D(string Path, bool Repeat)
        {
            Id = Graphics2D.LoadFromAssets(Path, TextureMinFilter.Linear, TextureMagFilter.Linear,
                Repeat ? TextureWrapMode.Repeat : TextureWrapMode.ClampToBorder);
            // Hold a registry reference so Dispose's Remove is balanced.
            TextureRegistry.Use(Id);
        }

        public unsafe Texture2D(float[] Pixels, int Width, int Height)
        {
            _ownsTexture = true;
            Id = Renderer.GenTexture();

            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, Id);
            fixed (float* ptr = Pixels)
            {
                Renderer.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgb32f, Width, Height, 0,
                    PixelFormat.Red, PixelType.Float, (IntPtr)ptr);
            }

            Renderer.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter,
                (int)TextureMinFilter.Nearest);
            Renderer.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter,
                (int)TextureMagFilter.Nearest);
            Renderer.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS,
                (int)TextureWrapMode.Repeat);
            Renderer.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT,
                (int)TextureWrapMode.Repeat);

            var error = Renderer.GetError();
            if (error != ErrorCode.NoError)
                Log.WriteLine("GL Error: Texture3D: " + error);

            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
        }

        public uint Id { get; }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_ownsTexture)
                TextureRegistry.DeleteOwned(Id);
            else
                TextureRegistry.Remove(Id);
        }

        ~Texture2D()
        {
            // Never touch the registry or GL from the finalizer thread.
            if (_disposed || Program.IsDummy || GameSettings.TestingMode || GameManager.IsExiting) return;
            Executer.ExecuteOnMainThread(Dispose);
        }
    }
}