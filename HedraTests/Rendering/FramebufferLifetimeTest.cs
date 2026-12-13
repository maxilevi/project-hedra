using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Hedra.Engine.Rendering.Core;
using NUnit.Framework;
using Silk.NET.OpenGL;
using EngineGl = Hedra.Engine.Windowing;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class FramebufferLifetimeTest
    {
        private sealed class Provider : GLProvider, IGLProvider
        {
            public GL Api;
            public HashSet<uint> Existing;
            public List<uint> Images;
            public new uint GenTexture()
            {
                uint id;
                do { id = Api.GenTexture(); Images.Add(id); } while (Existing.Contains(id));
                return id;
            }
        }
        private sealed class Scope : IDisposable
        {
            private readonly HeadlessOpenGLContext _context;
            private readonly IGLProvider _previous = Renderer.Provider;
            private readonly uint _previousFbo = Renderer.FBOBound;
            public readonly Provider Backend;
            public readonly List<uint> Framebuffers = new();
            public GL Gl => _context.Api;
            public Scope()
            {
                if (Environment.GetEnvironmentVariable("HEDRA_GL_SSAO_CHECK") != "1" || !OperatingSystem.IsMacOS())
                    Assert.Ignore("Opt-in CGL framebuffer lifetime checks");
                _context = new HeadlessOpenGLContext();
                Backend = (Provider)FormatterServices.GetUninitializedObject(typeof(Provider));
                Backend.Api = Gl; Backend.Existing = TextureRegistry.All.ToHashSet(); Backend.Images = new List<uint>();
                typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Backend, Gl);
                Renderer.Provider = Backend;
            }
            public uint Image()
            {
                var id = Backend.GenTexture(); Gl.BindTexture(TextureTarget.Texture2D, id);
                Gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, 2, 2, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
                return id;
            }
            public void Dispose()
            {
                foreach (var id in Framebuffers) Gl.DeleteFramebuffer(id);
                foreach (var id in Backend.Images.Distinct()) Gl.DeleteTexture(id);
                _context.Dispose(); Renderer.Provider = _previous;
                if (_previous != null) Renderer.BindFramebuffer(EngineGl.FramebufferTarget.Framebuffer, _previousFbo);
            }
        }

        [TestCase("color")]
        [TestCase("depth")]
        [TestCase("multiple")]
        [TestCase("multisample")]
        public void OwnedTexturesDieWithTheirFramebufferAndRepeatedDisposeIsSafe(string Kind)
        {
            using var scope = new Scope(); var gl = scope.Gl;
            using var fbo = Kind switch {
                "depth" => new FBO(32, 16, EngineGl.FramebufferAttachment.DepthAttachment, EngineGl.PixelInternalFormat.DepthComponent16),
                "multiple" => new FBO(new SixLabors.ImageSharp.Size(32, 16),
                    new[] { EngineGl.FramebufferAttachment.ColorAttachment0, EngineGl.FramebufferAttachment.ColorAttachment1, EngineGl.FramebufferAttachment.ColorAttachment2 },
                    new[] { EngineGl.PixelInternalFormat.Rgba32f, EngineGl.PixelInternalFormat.Rgba8, EngineGl.PixelInternalFormat.Rg32f }, false, false, 0, true),
                "multisample" => new FBO(32, 16, Multisample: true, Samples: 2, Depth: false),
                _ => new FBO(32, 16)
            };
            var images = fbo.TextureId.Concat(fbo.DepthId == 0 ? Array.Empty<uint>() : new[] { fbo.DepthId }).ToArray();
            var frame = fbo.Id; var independent = scope.Image();
            Assert.IsTrue(images.All(gl.IsTexture));
            fbo.Bind(false); fbo.Dispose();
            Assert.IsFalse(gl.IsFramebuffer(frame));
            Assert.IsTrue(images.All(id => !gl.IsTexture(id)), "Owned color/depth images must be deleted through the texture API");
            Assert.AreEqual(0u, Renderer.FBOBound); Assert.AreEqual(0u, fbo.Id); Assert.AreEqual(0u, fbo.DepthId); Assert.IsNull(fbo.TextureId);
            Assert.IsTrue(gl.IsTexture(independent));
            var replacement = scope.Image(); fbo.Dispose();
            Assert.IsTrue(gl.IsTexture(replacement), "Repeated disposal must not delete a reused texture name");
            Assert.AreEqual(GLEnum.NoError, gl.GetError());
        }

        [Test]
        public void DepthTextureNameDoesNotDeleteAnUnrelatedFramebuffer()
        {
            using var scope = new Scope(); var gl = scope.Gl;
            using var owner = new FBO(32, 16);
            var depth = owner.DepthId; Assert.Greater(depth, owner.Id);
            uint victim;
            do
            {
                victim = gl.GenFramebuffer(); scope.Framebuffers.Add(victim);
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, victim);
            } while (victim < depth);
            Assert.AreEqual(depth, victim, "Fresh CGL namespaces should reach the matching numeric name");
            Assert.IsTrue(gl.IsFramebuffer(victim));
            owner.Bind(false); owner.Dispose();
            Assert.IsTrue(gl.IsFramebuffer(victim), "Texture and framebuffer names are independent namespaces");
            Assert.IsFalse(gl.IsTexture(depth)); Assert.AreEqual(GLEnum.NoError, gl.GetError());
        }

        [Test]
        public void BorrowerDoesNotOwnTheSharedTextureOrItsReusedName()
        {
            using var scope = new Scope(); var gl = scope.Gl;
            using var owner = new FBO(32, 16, EngineGl.FramebufferAttachment.ColorAttachment0, EngineGl.PixelInternalFormat.Rg32f);
            using var borrower = new FBO(new SixLabors.ImageSharp.Size(32, 16),
                new[] { EngineGl.FramebufferAttachment.ColorAttachment0, EngineGl.FramebufferAttachment.ColorAttachment1, EngineGl.FramebufferAttachment.ColorAttachment2 },
                new[] { EngineGl.PixelInternalFormat.Rgba32f, EngineGl.PixelInternalFormat.Rgba32f, EngineGl.PixelInternalFormat.Rgba32f }, false, false, 0, false);
            var shared = owner.TextureId[0];
            ((Action<uint, int>)typeof(FBO).GetMethod("AttachSharedColor", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Action<uint, int>), borrower))(shared, 2);
            owner.Dispose(); Assert.IsFalse(gl.IsTexture(shared));
            var unrelated = scope.Image(); borrower.Dispose();
            Assert.IsTrue(gl.IsTexture(unrelated)); Assert.AreEqual(GLEnum.NoError, gl.GetError());
        }
    }
}
