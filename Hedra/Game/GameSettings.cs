/*
 * Author: Zaphyk
 * Date: 04/03/2016
 * Time: 09:51 p.m.
 *
 */

using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using Hedra.Engine;
using Hedra.Engine.Game;
using Hedra.Engine.IO;
using Hedra.Engine.Management;
using Hedra.Engine.Native;
using Hedra.Engine.Rendering;
using Hedra.Localization;
using Hedra.Numerics;
using Hedra.Sound;
using Silk.NET.Windowing;

namespace Hedra.Game
{
    [Obfuscation(Exclude = false, Feature = "-rename")]
    public static class GameSettings
    {
        public const int MaxCharacters = 4;
        public static bool DarkEffect = false;
        public static bool DistortEffect = false;
        public static bool GlobalShadows = true;
        public static bool Hardcore = false;
        public static bool UnderWaterEffect = false;
        private static int _shadowQuality = 2;
        private static int _frameLimit;

        static GameSettings()
        {
//#if DEBUG
            DebugMode = true;
//#endif
            WatchScriptChanges = false; // DebugMode;
        }

        public static bool HideWorld { get; set; }
        public static bool ContinousMove { get; set; }
        public static float SurfaceWidth { get; set; }
        public static float SurfaceHeight { get; set; }
        public static bool TestingMode { get; set; }
        public static float BloomModifier { get; set; } = 1f;
        public static bool Wireframe { get; set; }
        public static bool LockFrustum { get; set; }
        public static Vector2[] AvailableResolutions { get; set; }
        public static bool DebugMode { get; set; }
        public static bool DebugView { get; set; }
        public static int DeviceWidth { get; set; }
        public static int DeviceHeight { get; set; }
        public static int Width { get; set; }
        public static int Height { get; set; }
        // Width/Height define the UI design canvas. Rendering follows the actual pixel surface.
        private static float RenderScale => DeviceWidth > 0 && DeviceHeight > 0 && Width > 0 && Height > 0
            ? Math.Min(1f, Math.Min(Width / (float)DeviceWidth, Height / (float)DeviceHeight)) : 1f;
        public static int RenderWidth => DeviceWidth > 0 ? Math.Max(1, (int)(DeviceWidth * RenderScale)) : Width;
        public static int RenderHeight => DeviceHeight > 0 ? Math.Max(1, (int)(DeviceHeight * RenderScale)) : Height;
        public static float ScreenRatio { get; set; }
        public static bool DebugPhysics { get; set; }
        public static bool WatchScriptChanges { get; set; }
        public static bool UseSSR => SSAO && EnableReflections;
        public static bool Paused { get; set; }
        public static bool BlurFilter { get; set; } = false;
        public static bool DebugAI { get; set; }
        public static bool DebugFrustum { get; set; }
        public static bool DepthEffect { get; set; }
        public static bool DebugNavMesh { get; set; }
        public static bool NewWorld { get; set; }
        public static bool Loaded => LoadedWindowSettings && LoadedNormalSettings && LoadedSetupSettings;
        public static bool LoadedWindowSettings { get; private set; }
        public static bool LoadedNormalSettings { get; private set; }
        public static bool LoadedSetupSettings { get; private set; }

        public static string SettingsPath => $"{GameLoader.AppData}settings.cfg";

        public static bool Shadows => ShadowQuality != 0 && GlobalShadows;

        [Setting] public static bool OcclusionCulling { get; set; } = false;

        [Setting] public static bool Quality { get; set; } = true;

        [Setting] public static bool SmoothLod { get; set; } = true;

        [Setting] public static bool Bloom { get; set; } = true;

        [Setting] public static bool Autosave { get; set; } = true;

        [Setting] public static bool SmoothCamera { get; set; } = true;

        [Setting] public static int ChunkLoaderRadius { get; set; } = 24;
        /* View distance in chunks when it reaches past the loaded chunks (above MaxLoadingRadius); zero otherwise. */
        [Setting] public static int FarViewDistance { get; set; }

        [Setting] public static bool TrackpadMode { get; set; } = OperatingSystem.IsMacOS();

        /* Pulls shots onto enemies next to the crosshair and makes enemies slightly easier to hit. */
        [Setting] public static bool AimAssist { get; set; } = true;

        [Setting] public static bool InvertMouse { get; set; } = false;

        [Setting] public static float MouseSensibility { get; set; } = 1f;

        [Setting] public static bool ShowChat { get; set; } = true;

        [Setting] public static bool ShowMinimap { get; set; } = true;

        [Setting] public static bool SSAO { get; set; } = false;

        [Setting] public static bool EnableReflections { get; set; } = true;

        [Setting] public static bool FXAA { get; set; } = true;

        [Setting] public static float FieldOfView { get; set; } = 85f;

        [SetupSetting] public static int WindowWidth { get; set; }
        [SetupSetting] public static int WindowHeight { get; set; }

        [SetupSetting] public static int ResolutionIndex { get; set; } = -1;
        [SetupSetting] public static float UIScaling { get; set; } = 1;

        [Setting]
        public static int FrameLimit
        {
            get => _frameLimit;
            set
            {
                _frameLimit = value;
                Program.GameWindow.TargetFramerate = value == 0 ? 0.0 : value;
            }
        }

        [Setting]
        public static bool ShowConsole
        {
            get => OSManager.ShowConsole;
            set => OSManager.ShowConsole = value;
        }

        [Setting]
        [WindowSetting]
        public static bool Fullscreen
        {
            get => Program.GameWindow.Fullscreen;
            set => Program.GameWindow.Fullscreen = value;
        }

        [Setting]
        public static float MusicVolume
        {
            get => SoundtrackManager.Volume;
            set => SoundtrackManager.Volume = value;
        }

        [Setting]
        public static float SFXVolume
        {
            get => SoundPlayer.Volume;
            set => SoundPlayer.Volume = value;
        }

        [Setting]
        public static string Language
        {
            get => Translations.Language;
            set => Translations.Language = value;
        }

        [Setting]
        public static int ShadowQuality
        {
            get => (int)Mathf.Clamp(_shadowQuality, 0, 3);
            set
            {
                _shadowQuality = value;
                Executer.ExecuteOnMainThread(
                    () => ShadowRenderer.SetQuality(ShadowQuality)
                );
            }
        }

        [Setting]
        [WindowSetting]
        public static bool VSync
        {
            get => Program.GameWindow.VSync;
            set => Program.GameWindow.VSync = value;
        }

        // Developer/benchmark overrides ("SSAO=False,FXAA=False"), applied after the settings
        // file and never written back to it.
        private static readonly string[] Overrides =
            (Environment.GetEnvironmentVariable("HEDRA_SETTINGS_OVERRIDE") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        public static void Save(string Path)
        {
            if (Overrides.Length != 0) return;
            var builder = new StringBuilder();
            var properties = GatherProperties();
            for (var i = 0; i < properties.Length; i++)
                builder.AppendLine($"{properties[i].Name}={properties[i].GetValue(null, null)}");
            File.WriteAllText(Path, builder.ToString());
        }

        public static void LoadAll(string Path)
        {
            LoadNormalSettings(Path);
            LoadWindowSettings(Path);
            LoadSetupSettings(Path);
        }

        public static void LoadNormalSettings(string Path)
        {
            Load(Path,
                P => !P.IsDefined(typeof(WindowSettingAttribute)) && !P.IsDefined(typeof(SetupSettingAttribute), true),
                LoadDefaultSettings);
            LoadedNormalSettings = true;
        }

        public static void LoadWindowSettings(string Path)
        {
            Load(Path, P => P.IsDefined(typeof(WindowSettingAttribute), true), LoadDefaultSettings);
            LoadedWindowSettings = true;
        }

        public static void LoadSetupSettings(string Path)
        {
            Load(Path, P => P.IsDefined(typeof(SetupSettingAttribute), true), () => { });
            LoadedSetupSettings = true;
        }

        private static void Load(string Path, Predicate<PropertyInfo> Predicate, Action LoadDefault)
        {
            try
            {
                if (File.Exists(Path) || Overrides.Length != 0)
                {
                    var lines = (File.Exists(Path) ? File.ReadAllLines(Path) : Array.Empty<string>()).Concat(Overrides).ToArray();
                    var properties = GatherProperties();
                    for (var i = 0; i < lines.Length; i++)
                    {
                        var parts = lines[i].Split('=');
                        for (var k = 0; k < properties.Length; k++)
                        {
                            if (!Predicate(properties[k])) continue;
                            if (properties[k].Name != parts[0]) continue;
                            var value = ConvertString(parts[1], properties[k].PropertyType);
                            properties[k].SetValue(null, value, null);
                        }
                    }
                }
                else
                {
                    LoadDefault();
                }
            }
            catch (Exception e)
            {
                Log.WriteLine($"Failed to load settings:\n{e}");
                LoadDefault();
            }
        }

        private static PropertyInfo[] GatherProperties()
        {
            return
                typeof(GameSettings).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    .Where(P => P.IsDefined(typeof(SettingAttribute), true)).ToArray();
        }

        private static object ConvertString(string Value, Type Type)
        {
            return Type.IsEnum ? Enum.Parse(Type, Value) : Convert.ChangeType(Value, Type);
        }

        private static void LoadDefaultSettings()
        {
            Fullscreen = true;
        }
    }
}