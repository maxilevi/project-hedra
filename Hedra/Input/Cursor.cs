using System.Numerics;
using Hedra.Game;
using Silk.NET.Input;

namespace Hedra.Input
{
    public static class Cursor
    {
        private static bool _show = true;
        private static bool _lookHeld;
        private static readonly MouseLookState Look = new MouseLookState();
        public static IMouse Mouse { get; set; }
        public static bool Focused => Look.Focused;

        public static bool Show
        {
            get => _show;
            set
            {
                if (value == _show) return;
                _show = value;
                if (value) Release();
                else Look.Resume();
            }
        }

        public static Vector2 Position => Mouse?.Position ?? Vector2.Zero;

        public static Vector2 ReadLookDelta(bool Active, bool LookHeld)
        {
            if (Active && GameSettings.TrackpadMode && LookHeld && !_lookHeld) Look.Resume();
            _lookHeld = LookHeld;
            Look.Configure(Active && !Show, GameSettings.TrackpadMode, LookHeld);
            ApplyMode();
            return Look.ConsumeDelta();
        }

        public static void Move(Vector2 Position) => Look.Move(Position);

        public static void SetFocus(bool Focused)
        {
            Look.SetFocus(Focused);
            ApplyMode();
        }

        public static void Release()
        {
            Look.Release();
            ApplyMode();
        }

        public static bool TryResume() => !Show && Look.TryResume();

        private static void ApplyMode()
        {
            if (Mouse == null) return;
            var mode = Look.Captured ? CursorMode.Disabled : CursorMode.Normal;
            if (Mouse.Cursor.CursorMode != mode) Mouse.Cursor.CursorMode = mode;
        }

        public static void Center()
        {
            // Menus can be opened after focus has already moved to another app.
            if (!Focused || Mouse == null || GameSettings.TrackpadMode) return;
            Mouse.Position = new Vector2(GameSettings.SurfaceWidth / 2, GameSettings.SurfaceHeight / 2);
        }
    }
}
