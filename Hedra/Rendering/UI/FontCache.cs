using System;
using System.Collections.Generic;
using System.Linq;
using Hedra.Engine.IO;
using SixLabors.Fonts;

namespace Hedra.Rendering.UI
{
    public static class FontCache
    {
        // Text is measured and rasterized from worker threads as well as the render thread.
        private static readonly object Lock = new object();
        private static readonly Dictionary<FontEntry, Font> CachedFonts = new Dictionary<FontEntry, Font>();
        private static FontFamily _normalFamily;
        private static FontFamily _boldFamily;

        static FontCache()
        {
            var defaultFamily = SystemFonts.Families.First(F => F.AvailableStyles.Contains(FontStyle.Bold));
            if (!SystemFonts.TryFind("Arial", out _normalFamily))
                _normalFamily = defaultFamily;
            if (!SystemFonts.TryFind("Arial", out _boldFamily))
                _boldFamily = defaultFamily;
        }   

        public static Font Default => Get(_normalFamily, 10);

        public static int Count
        {
            get
            {
                lock (Lock)
                {
                    return CachedFonts.Count;
                }
            }
        }

        public static void SetFonts(FontFamily NormalCollection, FontFamily BoldCollection)
        {
            _normalFamily = NormalCollection;
            _boldFamily = BoldCollection;
        }

        public static Font Get(Font Original, float Size)
        {
            return Get(Original.Family, Size, Original.Instance.Description.Style);
        }

        private static Font Get(FontFamily Family, float Size, FontStyle Style = FontStyle.Regular)
        {
            var entry = new FontEntry(Family, Size, Style);
            lock (Lock)
            {
                if (CachedFonts.TryGetValue(entry, out var cached)) return cached;
                try
                {
                    var font = new Font(entry.Family, entry.Size, entry.Style);
                    CachedFonts.Add(entry, font);
                    return font;
                }
                catch (ArgumentException e)
                {
                    Log.WriteLine(Family == null
                        ? $"Provided font family was null.{Environment.NewLine}Trace:{e}"
                        : $"Font '{Family.Name}' with size '{Size}' and style '{entry.Style}' failed to create.{Environment.NewLine}Trace:{e}");
                    if (CachedFonts.Count > 0)
                        return CachedFonts.Values.First();
                    throw;
                }
            }
        }

        public static Font GetNormal(float Size)
        {
            return Get(_normalFamily, Size);
        }

        public static Font GetBold(float Size)
        {
            return Get(_boldFamily, Size, FontStyle.Bold);
        }
    }

    public class FontEntry
    {
        public readonly FontFamily Family;
        public readonly float Size;
        public readonly FontStyle Style;

        public FontEntry(FontFamily Family, float Size, FontStyle Style)
        {
            this.Family = Family;
            this.Size = Size;
            this.Style = Style;
        }


        public override int GetHashCode()
        {
            return HashCode.Combine(Family.Name, Family.Culture.Name, Size, Style);
        }

        // Compare the actual fields: the hash truncates nothing now, but two different
        // entries may still collide, and fractional sizes (22.5pt vs 22pt) must differ.
        public override bool Equals(object obj)
        {
            return obj is FontEntry other && other.Size.Equals(Size) && other.Style == Style &&
                   other.Family.Name == Family.Name && other.Family.Culture.Name == Family.Culture.Name;
        }
    }
}