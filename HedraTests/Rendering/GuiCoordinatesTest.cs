using System.Numerics;
using Hedra.Engine.Rendering.UI;
using Hedra.Game;
using Hedra.Numerics;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class GuiCoordinatesTest
    {
        [TestCase(1920, 1080, 1920, 1080)]
        [TestCase(1800, 1169, 3600, 2338)]
        [TestCase(1229, 768, 2458, 1536)]
        [TestCase(800, 600, 1200, 900)]
        [TestCase(801, 607, 1920, 1080)]
        public void RenderedUiAndPointerUseTheSameNormalizedPosition(int Width, int Height, int PixelsX, int PixelsY)
        {
            var previousSurface = new Vector2(GameSettings.SurfaceWidth, GameSettings.SurfaceHeight);
            var previousDevice = new Vector2(GameSettings.DeviceWidth, GameSettings.DeviceHeight);
            var previousDesign = new Vector2(GameSettings.Width, GameSettings.Height);
            try
            {
                GameSettings.SurfaceWidth = Width; GameSettings.SurfaceHeight = Height;
                GameSettings.Width = Width; GameSettings.Height = Height;
                GameSettings.DeviceWidth = PixelsX; GameSettings.DeviceHeight = PixelsY;
                foreach (var position in new[] { Vector2.Zero, Vector2.One, -Vector2.One,
                    new Vector2(.75f, -.9f), new Vector2(-.63f, .27f) })
                {
                    var rendered = GUITexture.Adjust(position);
                    var pointer = new Vector2((position.X + 1) * Width / 2, (1 - position.Y) * Height / 2);
                    var hit = Mathf.ToNormalizedDeviceCoordinates(pointer, new Vector2(Width, Height));
                    Assert.AreEqual(position, rendered, "Framebuffer density must not shift UI geometry");
                    Assert.That(hit.X, Is.EqualTo(rendered.X).Within(.000001));
                    Assert.That(-hit.Y, Is.EqualTo(rendered.Y).Within(.000001));
                }
            }
            finally
            {
                GameSettings.SurfaceWidth = previousSurface.X; GameSettings.SurfaceHeight = previousSurface.Y;
                GameSettings.DeviceWidth = (int)previousDevice.X; GameSettings.DeviceHeight = (int)previousDevice.Y;
                GameSettings.Width = (int)previousDesign.X; GameSettings.Height = (int)previousDesign.Y;
            }
        }
    }
}
