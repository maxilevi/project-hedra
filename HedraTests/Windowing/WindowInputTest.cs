using System.Numerics;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Input;
using NUnit.Framework;

namespace HedraTests.Windowing
{
    [TestFixture, NonParallelizable]
    public class WindowInputTest
    {
        [Test]
        public void RelativeMotionIsConsumedOnceAcrossSimulationSteps()
        {
            var look = new MouseLookState();
            look.Configure(true, false, false);
            look.Move(new Vector2(600, 400)); // Baseline after the OS changes cursor mode.
            look.Move(new Vector2(605, 398));
            look.Move(new Vector2(608, 399));
            Assert.AreEqual(new Vector2(8, -1), look.ConsumeDelta());
            Assert.AreEqual(Vector2.Zero, look.ConsumeDelta());
        }

        [Test]
        public void EscapeAndFocusLossReleaseUntilAnExplicitResume()
        {
            var look = new MouseLookState();
            look.Configure(true, false, false);
            Assert.IsTrue(look.Captured);
            look.Release();
            look.Configure(true, false, false);
            Assert.IsFalse(look.Captured);
            Assert.IsTrue(look.TryResume());
            look.Configure(true, false, false);
            Assert.IsTrue(look.Captured);
            look.SetFocus(false);
            look.Move(new Vector2(1000, 1000));
            Assert.IsFalse(look.TryResume());
            look.SetFocus(true);
            look.Configure(true, false, false);
            Assert.IsFalse(look.Captured);
            Assert.IsTrue(look.TryResume());
            look.Configure(true, false, false);
            look.Move(new Vector2(10, 10));
            Assert.AreEqual(Vector2.Zero, look.ConsumeDelta(), "Focus changes must discard old motion");
        }

        [Test]
        public void TrackpadOwnsThePointerOnlyWhileLookIsHeldAndGameplayIsActive()
        {
            var look = new MouseLookState();
            look.Configure(true, true, false);
            Assert.IsFalse(look.Captured);
            look.Configure(true, true, true);
            Assert.IsTrue(look.Captured);
            look.Move(Vector2.Zero);
            look.Move(Vector2.One);
            look.Configure(true, true, false);
            Assert.IsFalse(look.Captured);
            Assert.AreEqual(Vector2.Zero, look.ConsumeDelta());
            look.Configure(false, true, true); // Menu, inventory, death, or loading.
            Assert.IsFalse(look.Captured);
        }

        [TestCase(540, .75f)]
        [TestCase(720, 1f)]
        [TestCase(1080, 1.5f)]
        public void TextBitmapUsesTheSameFontScaleAsItsMeasurements(int Height, float UiScale)
        {
            var previousHeight = GameSettings.Height;
            var previousScale = GameSettings.UIScaling;
            try
            {
                var provider = new Hedra.Engine.Rendering.UI.TextProvider();
                GameSettings.Height = Height; GameSettings.UIScaling = UiScale;
                using var actual = provider.BuildText("New World — gjpq", Hedra.Rendering.UI.FontCache.GetNormal(24), SixLabors.ImageSharp.Color.White);
                GameSettings.Height = 1080; GameSettings.UIScaling = 1;
                using var expected = provider.BuildText("New World — gjpq",
                    Hedra.Rendering.UI.FontCache.GetNormal(24 * Height / 1080f * UiScale), SixLabors.ImageSharp.Color.White);
                Assert.AreEqual(expected.Width, actual.Width);
                Assert.AreEqual(expected.Height, actual.Height);
                for (var y = 0; y < actual.Height; ++y)
                for (var x = 0; x < actual.Width; ++x)
                    Assert.AreEqual(expected[x, y], actual[x, y], $"Glyph clipped/scaled differently at {x},{y}");
            }
            finally { GameSettings.Height = previousHeight; GameSettings.UIScaling = previousScale; }
        }

        [TestCase(1280, 720)]
        [TestCase(800, 800)]
        [TestCase(1600, 700)]
        [TestCase(640, 900)]
        public void InterfaceFitsWithoutDistortionAndHitTestsMatchAtAnyPixelDensity(int Width, int Height)
        {
            var previousWidth = GameSettings.Width;
            var previousHeight = GameSettings.Height;
            var previousSurfaceWidth = GameSettings.SurfaceWidth;
            var previousSurfaceHeight = GameSettings.SurfaceHeight;
            try
            {
                GameSettings.Width = 1920; GameSettings.Height = 1080;
                GameSettings.SurfaceWidth = Width; GameSettings.SurfaceHeight = Height;
                var surface = new Vector2(Width, Height);
                var scale = InterfaceViewport.Scale;
                Assert.LessOrEqual(scale.X, 1.00001f); Assert.LessOrEqual(scale.Y, 1.00001f);
                Assert.AreEqual(1920f / 1080, scale.X * Width / (scale.Y * Height), .00001f);
                var button = new Vector2(-.45f, -.3f);
                // Pixel density never enters logical input coordinates.
                var position = (button * scale + Vector2.One) * surface / 2;
                Assert.Less(Vector2.Distance(button, InterfaceViewport.ToInterface(position, surface)), .00001f);
                Assert.AreEqual(Vector2.Zero, InterfaceViewport.ToInterface(surface / 2, surface));
                Assert.AreEqual(button * scale, Hedra.Engine.Rendering.UI.GUITexture.Adjust(button));
            }
            finally
            {
                GameSettings.Width = previousWidth; GameSettings.Height = previousHeight;
                GameSettings.SurfaceWidth = previousSurfaceWidth; GameSettings.SurfaceHeight = previousSurfaceHeight;
            }
        }
    }
}
