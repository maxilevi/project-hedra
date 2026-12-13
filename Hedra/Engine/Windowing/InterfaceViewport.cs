using System;
using System.Numerics;
using Hedra.Game;

namespace Hedra.Engine.Windowing
{
    public static class InterfaceViewport
    {
        // Fit the design canvas inside the logical window without stretching it.
        // Pixel density affects rasterization, never normalized UI positions or hit testing.
        public static Vector2 Scale => Fit(new Vector2(GameSettings.Width, GameSettings.Height),
            new Vector2(GameSettings.SurfaceWidth, GameSettings.SurfaceHeight));

        public static Vector2 Fit(Vector2 Design, Vector2 Surface)
        {
            if (Design.X <= 0 || Design.Y <= 0 || Surface.X <= 0 || Surface.Y <= 0) return Vector2.One;
            var factor = Math.Min(Surface.X / Design.X, Surface.Y / Design.Y);
            return Design * factor / Surface;
        }

        public static Vector2 ToInterface(Vector2 Position, Vector2 Surface)
        {
            if (Surface.X <= 0 || Surface.Y <= 0) return Vector2.Zero;
            return (Position * 2 / Surface - Vector2.One) / Scale;
        }
    }
}
