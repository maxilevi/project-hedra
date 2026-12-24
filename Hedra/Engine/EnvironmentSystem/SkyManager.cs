/*
 * Author: Zaphyk
 * Date: 10/02/2016
 * Time: 09:56 p.m.
 *
 */

using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.BiomeSystem;
using Hedra.Core;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering.Core;
using Hedra.Numerics;
using Gen = Hedra.Engine.Generation;

namespace Hedra.Engine.EnvironmentSystem
{
    public delegate void OnTimeChange();

    public static class SkyManager
    {
        private static readonly Stack<SkySettings> SkyStack;
        private static SkySettings _settings;
        private static Region _currentRegion;
        private static Func<Vector4> _targetTopColor;
        private static Func<Vector4> _nextTargetTopColor;
        private static Func<Vector4> _targetBotColor;
        private static Func<Vector4> _nextTargetBotColor;
        private static Vector4 _targetBiomeTopColor;
        private static Vector4 _nextTargetBiomeTopColor;
        private static Vector4 _targetBiomeBotColor;
        private static Vector4 _nextTargetBiomeBotColor;
        private static Vector3 _targetLightColor;
        private static float _minLight;
        private static float _maxLight;
        private static float _stackedDaytime;
        private static float _intensity;
        private static float _dayTimeBeforeEventLaunch;

        static SkyManager()
        {
            _settings = new SkySettings();
            SkyStack = new Stack<SkySettings>();
            SkyStack.Push(_settings);
            Sky = new Sky();
            FogManager = new Fog();
            Weather = new WeatherManager();
        }

        public static Fog FogManager { get; }
        public static Sky Sky { get; }
        public static WeatherManager Weather { get; }
        public static float LastDayFactor { get; set; }
        public static bool LoadTime { get; set; }
        public static float TargetIntensity { get; set; } = 1;
        public static float StackedDaytime => DayTime + _stackedDaytime;
        public static float StackedDaytimeModifier => Math.Max(0, StackedDaytime / 24000 * 2f);

        public static int StackLength => SkyStack.Count;

        public static bool IsSleepTime => DayTime > 18000 || DayTime < 8000;

        public static bool IsNight => DayTime > 20000 || DayTime < 6000;

        public static bool Snowing { get; set; }

        public static float DayTime
        {
            get => _settings.DayTime;
            set => _settings.DayTime = value;
        }

        public static bool Enabled
        {
            get => _settings.Enabled;
            set => _settings.Enabled = value;
        }

        /* Blends two colours, then restores the colourfulness (max minus min channel) the plain blend loses: blue
         * to orange would otherwise pass through grey. */
        public static Vector4 VividLerp(Vector4 A, Vector4 B, float T)
        {
            var mixed = Mathf.Lerp(A, B, T);
            static float Chroma(Vector4 C) => Math.Max(C.X, Math.Max(C.Y, C.Z)) - Math.Min(C.X, Math.Min(C.Y, C.Z));
            var chroma = Chroma(mixed);
            var wanted = Chroma(A) + (Chroma(B) - Chroma(A)) * T;
            if (chroma < 1e-4f || wanted <= chroma) return mixed;
            var grey = (mixed.X + mixed.Y + mixed.Z) / 3f;
            var scale = wanted / chroma;
            var colour = new Vector3(mixed.X - grey, mixed.Y - grey, mixed.Z - grey) * scale + new Vector3(grey);
            colour = Vector3.Clamp(colour, Vector3.Zero, Vector3.One);
            return new Vector4(colour, mixed.W);
        }

        public static bool UpdateDayColors
        {
            get => _settings.UpdateDayColors;
            set => _settings.UpdateDayColors = value;
        }

        public static float DaytimeSpeed
        {
            get => _settings.DaytimeSpeed;
            set => _settings.DaytimeSpeed = value;
        }

        public static event OnTimeChange TimeChange;

        public static void PushTime()
        {
            PushTime(new SkySettings
            {
                DayTime = DayTime,
                DaytimeSpeed = DaytimeSpeed,
                Enabled = Enabled
            });
        }

        public static void PushTime(SkySettings Settings)
        {
            SkyStack.Push(Settings);
            _settings = SkyStack.Peek();
        }

        public static SkySettings PopTime()
        {
            var settings = SkyStack.Pop();
            _settings = SkyStack.Peek();
            return settings;
        }

        public static void SetTime(float Time)
        {
            DayTime = Time;
            _stackedDaytime = 0;
            LoadTime = true;
        }

        private static void UpdateTargets()
        {
            _targetBiomeTopColor = _targetTopColor();
            _targetBiomeBotColor = _targetBotColor();
            _nextTargetBiomeTopColor = _nextTargetTopColor();
            _nextTargetBiomeBotColor = _nextTargetBotColor();
        }

        public static void Update()
        {
            var underChunk = World.GetChunkAt(LocalPlayer.Instance.Position);
            if (underChunk == null) return;
            Weather.Update(underChunk);
            _currentRegion = underChunk.Biome;

            var simplifiedTime = DayTime % 24000;
            var simplifiedFactor = 0f;
            float dayFactor;
            if (simplifiedTime < 12000)
                dayFactor = simplifiedTime / 12000;
            else
                dayFactor = 1 - (simplifiedTime - 12000) / 12000;
            if (Enabled)
            {
                if (DayTime >= 24000)
                {
                    _stackedDaytime = DayTime;
                    DayTime = 0;
                }

                DayTime += Time.DeltaTime * 5f * DaytimeSpeed;
                if (Math.Abs(_dayTimeBeforeEventLaunch - DayTime) > 25)
                {
                    TimeChange?.Invoke();
                    _dayTimeBeforeEventLaunch = DayTime;
                }
            }

            if (simplifiedTime >= 10000 && simplifiedTime < 20000)
            {
                _targetTopColor = () => _currentRegion.Sky.MiddayTop;
                _targetBotColor = () => _currentRegion.Sky.MiddayBot;

                _nextTargetTopColor = () => _currentRegion.Sky.AfternoonTop;
                _nextTargetBotColor = () => _currentRegion.Sky.AfternoonBot;
                UpdateTargets();
                TargetIntensity = 1f;
                /* Keep the midday sky until 16:00 and then ease into the afternoon; blending across the whole
                 * span left the sky half way to orange, a flat grey, for most of the day. */
                var afternoon = Math.Clamp((simplifiedTime - 16000f) / 4000f, 0f, 1f);
                simplifiedFactor = afternoon * afternoon * (3f - 2f * afternoon);
            }

            if (simplifiedTime >= 20000 && simplifiedTime < 22000)
            {
                _targetTopColor = () => _currentRegion.Sky.AfternoonTop;
                _targetBotColor = () => _currentRegion.Sky.AfternoonBot;

                _nextTargetTopColor = () => _currentRegion.Sky.NightTop;
                _nextTargetBotColor = () => _currentRegion.Sky.NightBot;
                UpdateTargets();
                TargetIntensity = .5f;
                simplifiedFactor = (simplifiedTime - 20000f) / 4000f;
            }

            if (simplifiedTime >= 22000 && simplifiedTime < 24000 || simplifiedTime >= 0 && simplifiedTime < 8000)
            {
                _targetTopColor = () => _currentRegion.Sky.NightTop;
                _targetBotColor = () => _currentRegion.Sky.NightBot;

                _nextTargetTopColor = () => _currentRegion.Sky.SunriseTop;
                _nextTargetBotColor = () => _currentRegion.Sky.SunriseBot;
                UpdateTargets();
                TargetIntensity = 0f;
                if (simplifiedTime >= 22000 && simplifiedTime < 24000)
                    simplifiedFactor = (24000f - simplifiedTime) / 2000f;
                else
                    simplifiedFactor = simplifiedTime / 8000f;
            }

            if (simplifiedTime >= 8000 && simplifiedTime < 10000)
            {
                _targetTopColor = () => _currentRegion.Sky.SunriseTop;
                _targetBotColor = () => _currentRegion.Sky.SunriseBot;

                _nextTargetTopColor = () => _currentRegion.Sky.MiddayTop;
                _nextTargetBotColor = () => _currentRegion.Sky.MiddayBot;
                UpdateTargets();
                TargetIntensity = .5f;
                simplifiedFactor = (simplifiedTime - 8000f) / 2000f;
            }

            _intensity = Mathf.Lerp(_intensity, TargetIntensity, Time.IndependentDeltaTime * 2f);
            const float biomeInterpolateSpeed = .3f;
            _minLight = Mathf.Lerp(_minLight, _currentRegion.Sky.MinLight, biomeInterpolateSpeed);
            _maxLight = Mathf.Lerp(_maxLight, _currentRegion.Sky.MaxLight, biomeInterpolateSpeed);

            _targetBiomeTopColor = Mathf.Lerp(_targetBiomeTopColor, _targetTopColor(),
                Time.IndependentDeltaTime * biomeInterpolateSpeed);
            _targetBiomeBotColor = Mathf.Lerp(_targetBiomeBotColor, _targetBotColor(),
                Time.IndependentDeltaTime * biomeInterpolateSpeed);
            _nextTargetBiomeTopColor = Mathf.Lerp(_nextTargetBiomeTopColor, _nextTargetTopColor(),
                Time.IndependentDeltaTime * biomeInterpolateSpeed);
            _nextTargetBiomeBotColor = Mathf.Lerp(_nextTargetBiomeBotColor, _nextTargetBotColor(),
                Time.IndependentDeltaTime * biomeInterpolateSpeed);

            if (UpdateDayColors)
            {
                Sky.TopColor = VividLerp(_targetBiomeTopColor, _nextTargetBiomeTopColor, simplifiedFactor);
                Sky.BotColor = VividLerp(_targetBiomeBotColor, _nextTargetBiomeBotColor, simplifiedFactor);
            }

            if (Math.Abs(dayFactor - LastDayFactor) > .005f || LoadTime)
            {
                FogManager.UpdateFogSettings(FogManager.MinDistance, FogManager.MaxDistance);
                LastDayFactor = dayFactor;
            }

            /* In daylight the light is neutral, warmed by the shaders; the sky's own hue only tints it at dusk and
             * night. Taking the blue sky's hue at noon cast cyan over everything and dulled warm colours. */
            var skyTint = (Sky.TopColor * .5f + Sky.BotColor * .5f).Xyz();
            var skyGrey = new Vector3((skyTint.X + skyTint.Y + skyTint.Z) / 3f);
            skyTint = Mathf.Lerp(skyTint, skyGrey, .8f * Math.Clamp(_intensity, 0f, 1f));
            var avgSkyColor = skyTint * .5f + Vector3.One * 0.5f * _intensity;
            var newLightColor = Weather.IsRaining
                ? avgSkyColor * Mathf.Clamp(dayFactor * 0.7f, _minLight, _maxLight)
                : avgSkyColor * Mathf.Clamp(dayFactor * 1.0f, _minLight, _maxLight);

            _targetLightColor = new Vector3(Math.Max(0f, newLightColor.X), Math.Max(0f, newLightColor.Y),
                Math.Max(0f, newLightColor.Z));
            var previousLightColor = ShaderManager.LightColor;
            var interpolatedLightColor =
                Mathf.Lerp(ShaderManager.LightColor, _targetLightColor, Time.IndependentDeltaTime * 12f);
            if ((previousLightColor - interpolatedLightColor).Length() > 0.005f)
                ShaderManager.LightColor = interpolatedLightColor;
            LoadTime = false;
        }

        public static void Draw()
        {
            Sky.Draw();
        }

        public static void DrawBehindScene()
        {
            Sky.DrawDeferred();
        }
    }
}