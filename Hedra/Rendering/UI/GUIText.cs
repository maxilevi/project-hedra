/*
 * Author: Zaphyk
 * Date: 27/02/2016
 * Time: 08:29 p.m.
 *
 */

using System.Diagnostics;
using System.Numerics;
using System.Threading;
using Hedra.Engine.Localization;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.UI;
using Hedra.Game;
using SixLabors.Fonts;
using SixLabors.ImageSharp;

namespace Hedra.Rendering.UI
{
    /// <summary>
    ///     Description of GUIText.
    /// </summary>
    public class GUIText : UIElement, ISimpleTexture, ITransparent
    {
        private static readonly Vector2 DefaultSize = new Vector2(GameSettings.Width, GameSettings.Height);
        private readonly TextConfiguration _configuration;
        private readonly AlignMode _align = AlignMode.Center;
        private Vector2 _temporalPosition;
        private string _text;
        private Translation _translation;
        private bool _ownsTranslation;
        private bool _disposed;

        public GUIText(Translation Translation, Vector2 Position, Color TextColor, Font TextFont)
        {
            _temporalPosition = Position;
            _configuration = new TextConfiguration(TextColor, TextFont);
            SetTranslation(Translation);
        }

        public GUIText(string Text, Vector2 Position, Color TextColor, Font TextFont)
            : this(Translation.Default(Text), Position, TextColor, TextFont)
        {
        }

        public static ITextProvider Provider { get; set; } = new TextProvider();
        public GUITexture UIText { get; private set; }

        public Color TextColor
        {
            get => _configuration.Color;
            set
            {
                if (_configuration.Color == value) return;
                _configuration.Color = value;
                UpdateText();
            }
        }

        public Font TextFont
        {
            get => _configuration.Font;
            set => _configuration.Font = value;
        }

        public string Text
        {
            get => _text;
            set
            {
                if (value == _text || _configuration == null || value == null) return;
                _text = value;
                UpdateText();
            }
        }

        public bool Grayscale
        {
            get => UIText.Grayscale;
            set => UIText.Grayscale = value;
        }

        public bool Stroke { get; set; }

        public float StrokeWidth { get; set; }

        public Color StrokeColor { get; set; }

        public bool Enabled => UIText.Enabled;

        public float Opacity
        {
            get => UIText.Opacity;
            set => UIText.Opacity = value;
        }

        public Vector2 Scale
        {
            get => UIText.Scale;
            set
            {
                if (UIText != null)
                    UIText.Scale = value;
            }
        }

        public Vector2 Position
        {
            get => UIText.Position;
            set
            {
                UIText.Position = value;
                _temporalPosition = value;
            }
        }

        public void Enable()
        {
            UIText.Enabled = true;
        }

        public void Disable()
        {
            UIText.Enabled = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseTranslation();
            if (UIText == null) return;
            TextCache.Remove(UIText.TextureId);
            UIText.Dispose();
            RemoveFromRenderer();
        }

        public void RemoveFromRenderer()
        {
            DrawManager.UIRenderer.Remove(UIText);
        }

        private static BitmapObject BuildBitmap(string Text, Color Color, Font Font, TextOptions Options,
            out Vector2 Measurements)
        {
            const float crispModifier = 1.5f;
            SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32> textBitmap;
            using (Hedra.Engine.Generation.GenerationMetrics.Measure("text_raster"))
                textBitmap = Provider.BuildText(Text, FontCache.Get(Font, Font.Size * crispModifier), Color, Options);
            Measurements =
                new Vector2((float)(textBitmap.Width * (1.0 / crispModifier)),
                    (float)(textBitmap.Height * (1.0 / crispModifier)));
            var obj = new BitmapObject
            {
                Bitmap = textBitmap,
                Path = $"Text:{Text}"
            };
            return obj;
        }

        public static BitmapObject BuildText(string Text, Color Color, Font Font, out Vector2 Measurements)
        {
            return BuildBitmap(Text, Color, Font, new TextOptions(), out Measurements);
        }

        public static uint LoadText(BitmapObject Bmp)
        {
            return Graphics2D.LoadTexture(Bmp);
        }

        public void UpdateText()
        {
            if (_disposed) return;
            /* Identical text (same font, colour and stroke) is rasterized once: when it is already cached only
             * its size is needed here. Most UI text repeats, and rasterizing it dominated startup. */
            BitmapObject obj = null;
            if (Text == string.Empty ||
                !TextCache.TryGetMeasurements(Text, TextFont, TextColor, BuildTextOptions(), out var measurements))
                obj = BuildBitmap(Text, TextColor, TextFont, BuildTextOptions(), out measurements);
            var previousState = UIText?.Enabled ?? false;
            if (UIText != null)
            {
                TextCache.Remove(UIText.TextureId);
                DrawManager.UIRenderer.Remove(UIText);
                UIText.Dispose();
            }

            var texture = new GUITexture(0, new Vector2(measurements.X / DefaultSize.X, measurements.Y / DefaultSize.Y),
                _temporalPosition);
            UIText = texture;
            UIText.UseTextureCache = false;
            DrawManager.UIRenderer.Add(UIText);

            if (_align == AlignMode.Left) UIText.Position -= UIText.Scale;

            UIText.Enabled = previousState;
            if (Text != string.Empty)
            {
                var text = Text;
                var font = TextFont;
                var color = TextColor;
                var options = BuildTextOptions();
                var size = measurements;
#if DEBUG
                var t = new StackTrace();
#else
                StackTrace t = null;
#endif

                void UpdateTexture()
                {
                    // This may run later on the render thread. Only fill the texture it
                    // was built for; if that texture was replaced or the text disposed in
                    // the meantime, taking a cache reference would leak it.
                    var bitmap = obj;
                    obj = null;
                    if (!_disposed && ReferenceEquals(UIText, texture))
                    {
                        // UseOrCreate disposes the bitmap it asks for. If the cached copy went away in the
                        // meantime, the text is rasterized now.
                        var consumed = false;
                        texture.TextureId = TextCache.UseOrCreate(text, font, color, options, () =>
                        {
                            consumed = true;
                            return bitmap ?? BuildBitmap(text, color, font, options, out _);
                        }, size, t);
                        if (consumed) bitmap = null;
                    }
                    bitmap?.Bitmap.Dispose();
                }

                if (Thread.CurrentThread.ManagedThreadId != Engine.Loader.Hedra.RenderingThreadId)
                    Executer.ExecuteOnMainThread(UpdateTexture);
                else
                    UpdateTexture();
            }
            else
            {
                UIText.TextureId = 0;
            }
        }

        private TextOptions BuildTextOptions()
        {
            return new TextOptions
            {
                HasStroke = Stroke,
                StrokeColor = StrokeColor,
                StrokeWidth = StrokeWidth
            };
        }

        /// <param name="Owned">
        ///     When true this text disposes the translation once it is replaced or the text is disposed.
        ///     Pass false for translations shared with other objects (e.g. an option list).
        /// </param>
        public void SetTranslation(Translation Translation, bool Owned = true)
        {
            ReleaseTranslation();
            _translation = Translation;
            _ownsTranslation = Owned;
            Translation.LanguageChanged += OnLanguageChanged;
            Text = Translation.Get();
        }

        private void OnLanguageChanged()
        {
            Text = _translation.Get();
        }

        private void ReleaseTranslation()
        {
            if (_translation == null) return;
            _translation.LanguageChanged -= OnLanguageChanged;
            if (_ownsTranslation) _translation.Dispose();
            _translation = null;
        }
    }

    public enum AlignMode
    {
        Left,
        Center
    }
}