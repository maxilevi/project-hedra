/*
 * Author: Zaphyk
 * Date: 27/02/2016
 * Time: 05:30 a.m.
 *
 */

using System;
using System.Numerics;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Numerics;
using SixLabors.ImageSharp;

namespace Hedra.Engine.EnvironmentSystem
{
    /// <summary>
    ///     Description of Skydome.
    /// </summary>
    public sealed class Sky : IDisposable
    {
        private static readonly Shader SkyGradientShader;
        private readonly VBO<Vector3> _gradientDome;
        private readonly SkyOverlay _starsDome;
        private readonly SkyOverlay _sunDome;
        private SkyComposite _composite;
        private bool _disposed;
        public bool UseComposite { get; set; } = true;

        static Sky()
        {
            SkyGradientShader = Shader.Build("Shaders/SkyGradient.vert", "Shaders/SkyGradient.frag");
        }

        public Sky()
        {
            _starsDome = new SkyOverlay(new[]
            {
                "Assets/Sky/stars_right.png",
                "Assets/Sky/stars_left.png",
                "Assets/Sky/stars_top.png",
                null, //"Assets/Sky/stars_bottom.png",
                "Assets/Sky/stars_front.png",
                "Assets/Sky/stars_back.png"
            });
            _sunDome = new SkyOverlay(new[]
            {
                null,
                null,
                "Assets/Sky/sunandmoon_top.png",
                null,
                null,
                null
            });
            SkyResources.Register(this);
        }

        public bool Enabled { get; set; } = true;
        public Vector4 TopColor { get; set; } = Color.CornflowerBlue.AsVector4();
        public Vector4 BotColor { get; set; } = Color.LightYellow.AsVector4();

        public void Draw()
        {
            if (!Enabled) return;
            Draw(GameManager.Player.View.Pitch, SkyManager.LastDayFactor, SkyManager.StackedDaytimeModifier);
        }

        private static readonly bool DrawBehindScene = Environment.GetEnvironmentVariable("HEDRA_EXP_SKY_FIRST") != "1";
        private (float Pitch, float DayFactor, float DaytimeModifier)? _deferred;

        public void DrawDeferred()
        {
            if (_deferred == null) return;
            var (pitch, dayFactor, daytimeModifier) = _deferred.Value;
            _deferred = null;
            var height = GameSettings.RenderHeight * (1 - pitch * .25f);
            _starsDome.ColorMultiplier = Vector4.One * (1 - dayFactor) * 2f;
            _sunDome.TransformationMatrix = Matrix4x4.CreateRotationX(Mathf.Radian * (1 - daytimeModifier) * 180f);
            _sunDome.ColorMultiplier = Vector4.One * dayFactor * 2f;
            if (_composite == null) _composite = new SkyComposite();
            _composite.Draw(_starsDome, _sunDome, TopColor, BotColor, height, true);
        }

        internal void Draw(float Pitch, float DayFactor, float DaytimeModifier)
        {
            if (!Enabled) return;
            var height = GameSettings.RenderHeight * (1 - Pitch * .25f);
            if (UseComposite && SkyComposite.CanDraw(TopColor, BotColor, height, DayFactor, DaytimeModifier))
            {
                if (DrawBehindScene)
                {
                    // Drawn by DrawDeferred once the opaque scene is in, only where nothing covers it.
                    _deferred = (Pitch, DayFactor, DaytimeModifier);
                    return;
                }
                _starsDome.ColorMultiplier = Vector4.One * (1 - DayFactor) * 2f;
                _sunDome.TransformationMatrix = Matrix4x4.CreateRotationX(Mathf.Radian * (1 - DaytimeModifier) * 180f);
                _sunDome.ColorMultiplier = Vector4.One * DayFactor * 2f;
                if (_composite == null) _composite = new SkyComposite();
                _composite.Draw(_starsDome, _sunDome, TopColor, BotColor, height);
                return;
            }

            Renderer.Disable(EnableCap.DepthTest);
            Renderer.Disable(EnableCap.Blend);

            SkyGradientShader.Bind();
            SkyGradientShader["topColor"] = TopColor;
            SkyGradientShader["botColor"] = BotColor;
            SkyGradientShader["height"] = height;

            DrawManager.UIRenderer.DrawQuad();

            _starsDome.ColorMultiplier = Vector4.One * (1 - DayFactor) * 2f;
            _starsDome.Draw();
            _sunDome.TransformationMatrix =
                Matrix4x4.CreateRotationX(Mathf.Radian * (1 - DaytimeModifier) * 180f);
            _sunDome.ColorMultiplier = Vector4.One * DayFactor * 2f;
            _sunDome.Draw();

            SkyGradientShader.Unbind();
            Renderer.Enable(EnableCap.DepthTest);
            Renderer.Enable(EnableCap.CullFace);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _composite?.Dispose();
            _starsDome.Dispose(); _sunDome.Dispose();
            SkyResources.Unregister(this);
        }
    }
}
