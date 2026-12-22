using System;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.Player;
using Hedra.EntitySystem;
using Hedra.Game;
using Hedra.Numerics;
using Hedra.Rendering;
using Hedra.WeaponSystem;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Hedra.Engine.Rendering.UI
{
    /// <summary>
    ///     A crosshair that turns red over enemies, closes in while charging, jumps open on every shot and flashes a
    ///     cross when a shot connects. Sizes are pixels on a 1080p screen.
    /// </summary>
    public class Crosshair : UIElement
    {
        private const float RestGap = 9f;
        private const float ChargedGap = 3.5f;
        private const float ShotKick = 9f;
        private const float TickLength = 9f;
        private const float TickWidth = 2.5f;
        private const float DotSize = 3f;
        private const float Outline = 1f;
        private const float MarkerSize = 30f;
        private const float MarkerSeconds = .28f;
        private static readonly Vector4 White = new Vector4(1f, 1f, 1f, 1f);
        private static readonly Vector4 EnemyColor = new Vector4(1f, .2f, .15f, 1f);
        private static readonly Vector4 ChargedColor = new Vector4(1f, .85f, .3f, 1f);
        private static readonly Vector2[] Sides =
        {
            Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY
        };

        private readonly IPlayer _player;
        private readonly BackgroundTexture[] _outlines = new BackgroundTexture[Sides.Length + 1];
        private readonly BackgroundTexture[] _ticks = new BackgroundTexture[Sides.Length + 1];
        private readonly BackgroundTexture _marker;
        private bool _enabled;
        private float _enemy;
        private float _gap = RestGap;
        private float _kick;
        private float _markerTimer;
        private float _markerScale = 1f;

        public Crosshair(IPlayer Player)
        {
            _player = Player;
            for (var i = 0; i < _ticks.Length; ++i)
                _outlines[i] = new BackgroundTexture(new Vector4(0f, 0f, 0f, 1f), Vector2.Zero, Vector2.Zero);
            for (var i = 0; i < _ticks.Length; ++i)
            {
                _ticks[i] = new BackgroundTexture(White, Vector2.Zero, Vector2.Zero);
                /* The interface shader only tints textures drawn in grayscale. */
                _ticks[i].TextureElement.Grayscale = true;
            }

            _marker = new BackgroundTexture(CreateMarker(), Vector2.Zero, Vector2.Zero);
            _marker.TextureElement.Grayscale = true;
            AimFeedback.Shot += OnShot;
            AimFeedback.Hit += OnHit;
        }

        public Vector2 Position { get; set; }
        public Vector2 Scale { get; set; } = Vector2.One;

        public void Enable()
        {
            _enabled = true;
        }

        public void Disable()
        {
            _enabled = false;
            SetVisible(false);
        }

        public void Dispose()
        {
            AimFeedback.Shot -= OnShot;
            AimFeedback.Hit -= OnHit;
            foreach (var texture in _outlines) texture.Dispose();
            foreach (var texture in _ticks) texture.Dispose();
            _marker.Dispose();
        }

        private void OnShot()
        {
            _kick = ShotKick;
        }

        private void OnHit(HitStrength Strength)
        {
            _markerTimer = MarkerSeconds;
            _markerScale = Strength == HitStrength.Normal ? 1f : 1.45f;
            _marker.TextureElement.Tint = Strength switch
            {
                HitStrength.Kill => EnemyColor,
                HitStrength.Critical => ChargedColor,
                _ => White
            };
        }

        public void Update()
        {
            if (!_enabled) return;
            var delta = Time.IndependentDeltaTime;
            var weapon = _player.LeftWeapon;
            var charge = weapon is RangedWeapon { Charging: true } ? weapon.ChargingIntensity : 0f;
            _gap = Mathf.Lerp(_gap, Mathf.Lerp(RestGap, ChargedGap, charge), Mathf.SmoothFactor(20f, delta));
            _kick = Mathf.Lerp(_kick, 0f, Mathf.SmoothFactor(10f, delta));
            _enemy = Mathf.Lerp(_enemy, Aim.EnemyFor(_player) != null ? 1f : 0f, Mathf.SmoothFactor(22f, delta));
            _markerTimer = Math.Max(0f, _markerTimer - delta);

            SetVisible(true);
            var color = Vector4.Lerp(charge >= 1f ? ChargedColor : White, EnemyColor, _enemy);
            for (var i = 0; i < Sides.Length; ++i)
            {
                var along = Vector2.Abs(Sides[i]);
                var size = along * TickLength + (Vector2.One - along) * TickWidth;
                Place(i, Sides[i] * (_gap + _kick + TickLength * .5f), size, color);
            }

            Place(Sides.Length, Vector2.Zero, Vector2.One * DotSize, color);

            var fade = _markerTimer / MarkerSeconds;
            _marker.Position = Position;
            _marker.Scale = ToScreen(Vector2.One * MarkerSize * _markerScale * (.85f + .35f * fade)) * .5f;
            _marker.TextureElement.Opacity = Math.Min(1f, fade * 2f);
        }

        private void Place(int Index, Vector2 Offset, Vector2 Size, Vector4 Color)
        {
            var position = Position + ToScreen(Offset);
            _ticks[Index].Position = position;
            _ticks[Index].Scale = ToScreen(Size) * .5f;
            _ticks[Index].TextureElement.Tint = Color;
            _outlines[Index].Position = position;
            _outlines[Index].Scale = ToScreen(Size + Vector2.One * Outline * 2f) * .5f;
            _outlines[Index].TextureElement.Opacity = .45f;
        }

        private void SetVisible(bool Visible)
        {
            for (var i = 0; i < _ticks.Length; ++i)
            {
                Set(_ticks[i], Visible);
                Set(_outlines[i], Visible);
            }

            Set(_marker, Visible && _markerTimer > 0f);
        }

        private static void Set(BackgroundTexture Texture, bool Visible)
        {
            if (Visible) Texture.Enable();
            else Texture.Disable();
        }

        private static Vector2 ToScreen(Vector2 Pixels)
        {
            return Pixels * 2f / 1080f * new Vector2(GameSettings.Height / (float)GameSettings.Width, 1f);
        }

        /* Four diagonal strokes with an open centre. */
        private static uint CreateMarker()
        {
            const int size = 64;
            var bitmap = new Image<Rgba32>(size, size);
            for (var x = 0; x < size; ++x)
            for (var y = 0; y < size; ++y)
            {
                var dx = Math.Abs(x - (size - 1) * .5f);
                var dy = Math.Abs(y - (size - 1) * .5f);
                var across = Math.Abs(dx - dy) * .7071f;
                var along = (dx + dy) * .7071f;
                var coverage = Math.Clamp(3.5f - across, 0f, 1f) * Math.Clamp(along - 13f, 0f, 1f) *
                               Math.Clamp(41f - along, 0f, 1f);
                bitmap[x, y] = new Rgba32(255, 255, 255, (byte)(coverage * 255f));
            }

            return Graphics2D.LoadTexture(new BitmapObject
            {
                Bitmap = bitmap,
                Path = "UI:Crosshair:Marker"
            });
        }
    }
}
