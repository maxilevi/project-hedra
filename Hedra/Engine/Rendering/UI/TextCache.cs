using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Hedra.Engine.Rendering.Core;
using Hedra.Rendering;
using SixLabors.Fonts;
using SixLabors.ImageSharp;

namespace Hedra.Engine.Rendering.UI
{
    public static class TextCache
    {
        private static readonly object Lock = new object();
        private static readonly List<CacheOptions> Cache = new List<CacheOptions>();

        public static int Count
        {
            get
            {
                lock (Lock)
                {
                    return Cache.Count;
                }
            }
        }

        private static CacheOptions GetCache(string Text, Font TextFont, Color TextColor, TextOptions Options)
        {
            lock (Lock)
            {
                return Cache.FirstOrDefault(C => C.Matches(Text, TextFont, TextColor, Options));
            }
        }

        public static bool Exists(uint Id)
        {
            lock (Lock)
            {
                return Cache.FirstOrDefault(C => C.Id == Id) != null;
            }
        }

        /* Measurements of a cached text texture, so callers can skip rasterizing text that is already cached. */
        public static bool TryGetMeasurements(string Text, Font TextFont, Color TextColor, TextOptions Options,
            out System.Numerics.Vector2 Measurements)
        {
            lock (Lock)
            {
                var cache = GetCache(Text, TextFont, TextColor, Options);
                Measurements = cache?.Measurements ?? default;
                return cache != null;
            }
        }

        /* CreateBitmap is only called when the text is not cached yet; its bitmap is disposed here. */
        public static uint UseOrCreate(string Text, Font TextFont, Color TextColor, TextOptions Options,
            Func<BitmapObject> CreateBitmap, System.Numerics.Vector2 Measurements, StackTrace _t)
        {
            // Lookup and insertion must be one step: two callers racing on the same
            // text would otherwise both miss and the second Add would throw.
            lock (Lock)
            {
                var cache = GetCache(Text, TextFont, TextColor, Options);
                if (cache != null)
                {
                    cache.Uses++;
                    return cache.Id;
                }

                var bitmap = CreateBitmap();
                uint id;
                try
                {
                    id = Graphics2D.LoadTexture(bitmap, UseCache: false);
                }
                finally
                {
                    bitmap.Bitmap.Dispose();
                }
                if (Program.IsDummy) return id;
                Cache.Add(new CacheOptions
                {
                    TextFont = TextFont,
                    Text = Text,
                    TextColor = TextColor,
                    HasStroke = Options?.HasStroke ?? false,
                    StrokeWidth = Options?.StrokeWidth ?? 0,
                    StrokeColor = Options?.StrokeColor ?? Color.Black,
                    Id = id,
                    Uses = 1,
                    Measurements = Measurements,
                    _stack = _t
                });
                return id;
            }
        }

        public static void Remove(uint Id)
        {
            if (Id == 0) return;
            lock (Lock)
            {
                var cache = Cache.FirstOrDefault(C => C.Id == Id);
                if (cache == null) return;
                if (--cache.Uses == 0)
                {
                    Cache.Remove(cache);
                    // Text textures are created with UseCache=false, so they are owned
                    // solely by this cache and can be released on the GPU.
                    TextureRegistry.DeleteOwned(Id);
                }
            }
        }

        private class CacheOptions
        {
            public StackTrace _stack;

            public CacheOptions()
            {
#if DEBUG
                _stack = new StackTrace();
#endif
            }

            public string Text { get; set; }
            public Font TextFont { get; set; }
            public Color TextColor { get; set; }
            public bool HasStroke { get; set; }
            public float StrokeWidth { get; set; }
            public Color StrokeColor { get; set; }
            public uint Id { get; set; }
            public uint Uses { get; set; }
            public System.Numerics.Vector2 Measurements { get; set; }

            public bool Matches(string Text, Font Font, Color Color, TextOptions Options)
            {
                var hasStroke = Options?.HasStroke ?? false;
                if (this.Text != Text || TextColor != Color) return false;
                if (Math.Abs(TextFont.Size - Font.Size) >= 0.005f) return false;
                if (TextFont.Instance.Description.Style != Font.Instance.Description.Style) return false;
                if (TextFont.Family.Name != Font.Family.Name) return false;
                if (HasStroke != hasStroke) return false;
                return !hasStroke || Math.Abs(StrokeWidth - Options.StrokeWidth) < 0.005f &&
                    StrokeColor == Options.StrokeColor;
            }

            public override string ToString()
            {
                return $"{Id}|{Text}|{Uses}";
            }
        }
    }
}