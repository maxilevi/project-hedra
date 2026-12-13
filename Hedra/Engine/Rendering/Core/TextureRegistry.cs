using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.UI;
using Hedra.Engine.Windowing;

namespace Hedra.Engine.Rendering.Core
{
    public static class TextureRegistry
    {
        private const uint DefaultId = 0;

        private static readonly Dictionary<uint, TextureInformation> Textures = new ();

        public static int Count => Textures.Count;
        public static uint[] All => Textures.Keys.ToArray();

        // Cached UI images have immutable filtering metadata. Explicit-gradient
        // multi-texture batches preserve linear level-zero sampling; nearest
        // and mipmapped images retain the original implicit-derivative path.
        internal static bool UsesLinearGuiFiltering(uint Id) => Id == 0 ||
            Textures.TryGetValue(Id, out var information) && !information.IsDefault &&
            information.Min == TextureMinFilter.Linear && information.Mag == TextureMagFilter.Linear;

        public static void Use(uint Id)
        {
            if (Id == 0 || !Textures.TryGetValue(Id, out var information)) return;
            information.Uses++;
        }

        public static void MarkStatic(uint Id)
        {
            Use(Id);
            Textures[Id].Static = true;
        }

        public static void Register(uint Id)
        {
            Textures.Add(Id, new TextureInformation
            {
                Path = TextureInformation.Default.Path,
                Uses = 0
            });
        }

        public static void Unregister(uint Id)
        {
            Textures.Remove(Id);
        }

        public static bool Contains(string Path, TextureMinFilter Min, TextureMagFilter Mag, TextureWrapMode Wrap,
            out uint Id)
        {
            Id = 0;
            var cache = Textures.FirstOrDefault(P => P.Value.IsSame(Path, Min, Mag, Wrap));
            if (cache.Value == null) return false;
            Id = cache.Key;
            return true;
        }

        public static bool IsKnown(uint Id)
        {
            return DefaultId == Id || Textures[Id].IsDefault || Textures[Id].Uses > 0;
        }

        public static void Add(uint Id, string Path, TextureMinFilter Min, TextureMagFilter Mag, TextureWrapMode Wrap)
        {
            if (Id == 0) throw new ArgumentOutOfRangeException();
            var information = new TextureInformation
            {
                Path = Path,
                Min = Min,
                Mag = Mag,
                Wrap = Wrap,
                Uses = 0
            };
            if (Textures.ContainsKey(Id))
            {
                if (Textures[Id].IsDefault)
                    Textures[Id] = information;
                else
                    Textures[Id].Uses++;
            }
            else
            {
                Textures.Add(Id, information);
            }
        }

        public static void Remove(uint Id)
        {
            if (Id == 0) return;
            if (!Textures.ContainsKey(Id)) return;
            if (Textures[Id].Static) return;
            
            Textures[Id].Uses--;
            if (Textures[Id].Uses == 0)
            {
                if (Textures[Id].Static)
                    throw new ArgumentOutOfRangeException();
                Dispose(Id);
            }
        }

        public static void Dispose(uint Id)
        {
            if (TextCache.Exists(Id))
                throw new ArgumentOutOfRangeException("Textures should not be in any cache when disposing of them.");

            // Path-cached textures are shared through ids that callers keep in fields
            // (icons, blueprints, billboards) without holding a registry reference, so
            // deleting the GL name here when Uses reaches zero frees textures that are
            // still drawn. Only the bookkeeping entry is dropped; these textures are
            // bounded by the number of distinct asset paths and freed on shutdown.
            // Textures with a single owner (text, procedural) use DeleteOwned instead.
            void DisposeProcess()
            {
                Textures.Remove(Id);
            }

            RunOnRenderThread(DisposeProcess);
        }

        /// <summary>
        ///     Deletes a GL texture that has exactly one owner and was never shared
        ///     through the path cache. Safe to call from any thread.
        /// </summary>
        public static void DeleteOwned(uint Id)
        {
            if (Id == 0) return;
            RunOnRenderThread(() =>
            {
                Textures.Remove(Id);
                Renderer.Provider.DeleteTexture(Id);
            });
        }

        private static void RunOnRenderThread(Action Process)
        {
            if (Thread.CurrentThread.ManagedThreadId != Loader.Hedra.RenderingThreadId)
                Executer.ExecuteOnMainThread(Process);
            else
                Process();
        }

        private class TextureInformation
        {
            private const string DefaultPath = "UNASSIGNED";

            public static readonly TextureInformation Default = new TextureInformation
            {
                Path = DefaultPath
            };

            private StackTrace _trace = new StackTrace();

            public string Path { get; set; }
            public TextureMinFilter Min { get; set; }
            public TextureMagFilter Mag { get; set; }
            public TextureWrapMode Wrap { get; set; }
            public int Uses { get; set; }
            public bool Static { get; set; }

            public bool IsDefault => Path == DefaultPath;

            public bool IsSame(string Path, TextureMinFilter Min, TextureMagFilter Mag, TextureWrapMode Wrap)
            {
                return this.Path == Path && this.Min == Min && this.Mag == Mag && this.Wrap == Wrap;
            }

            public override string ToString()
            {
                return $"{Path}|{Uses}";
            }
        }
    }
}
