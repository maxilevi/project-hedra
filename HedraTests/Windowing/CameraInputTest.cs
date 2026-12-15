using System.Numerics;
using Hedra.Engine.Events;
using Hedra.Engine.Game;
using Hedra.Engine.Input;
using Hedra.Engine.Player;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Input;
using Hedra.Localization;
using Moq;
using NUnit.Framework;
using Silk.NET.Input;

namespace HedraTests.Windowing
{
    [TestFixture, NonParallelizable]
    public class CameraInputTest : BaseTest
    {
        [Test]
        public void TrackpadLookRotatesWhileHeldOrSwipingAndZoomKeyScrollZooms()
        {
            var previousMouse = Cursor.Mouse;
            var previousShow = Cursor.Show;
            var previousTrackpad = GameSettings.TrackpadMode;
            var previousPaused = GameSettings.Paused;
            var cursor = new Mock<ICursor>(); cursor.SetupAllProperties();
            var mouse = new Mock<IMouse>(); mouse.SetupGet(m => m.Cursor).Returns(cursor.Object);
            var player = new Mock<IPlayer>();
            var camera = new Camera(player.Object) { AllowClipping = true, PositionDelegate = () => Vector3.Zero };
            player.SetupGet(p => p.View).Returns(camera);
            using var keyboard = new KeyboardManager();
            var game = new Mock<IGameProvider>();
            game.SetupGet(g => g.Keyboard).Returns(keyboard);
            game.SetupGet(g => g.Player).Returns(player.Object);
            GameManager.Provider = game.Object;
            try
            {
                Cursor.Mouse = mouse.Object; Cursor.Show = true; Cursor.SetFocus(true); Cursor.Show = false;
                GameSettings.TrackpadMode = true; GameSettings.Paused = false;
                camera.Update();
                Cursor.Move(new Vector2(200, 200)); Cursor.Move(new Vector2(230, 210)); camera.Update();
                Assert.AreEqual(0, camera.TargetYaw);
                Assert.AreEqual(CursorMode.Normal, cursor.Object.CursorMode);
                EventDispatcher.OnKeyDown(new KeyboardKeyEventArgs(Controls.CameraLook, 0));
                camera.Update();
                Cursor.Move(new Vector2(230, 210)); Cursor.Move(new Vector2(242, 214)); camera.Update();
                Assert.Greater(camera.TargetYaw, 0);
                var yaw = camera.TargetYaw;
                camera.Update();
                Assert.AreEqual(yaw, camera.TargetYaw, "A second simulation tick repeated pointer motion");
                EventDispatcher.OnKeyUp(new KeyboardKeyEventArgs(Controls.CameraLook, 0)); camera.Update();
                Cursor.Move(new Vector2(400, 400)); camera.Update();
                Assert.AreEqual(yaw, camera.TargetYaw);
                Assert.AreEqual(CursorMode.Normal, cursor.Object.CursorMode);
                var distance = camera.TargetDistance;
                camera.OnMouseWheel(null, new MouseWheelEventArgs(-2, 0)); camera.Update();
                Assert.Greater(camera.TargetYaw, yaw, "A two-finger swipe did not turn the camera");
                Assert.AreEqual(distance, camera.TargetDistance, "A two-finger swipe zoomed");
                yaw = camera.TargetYaw;
                camera.Update();
                Assert.AreEqual(yaw, camera.TargetYaw, "A second simulation tick repeated the swipe");
                EventDispatcher.OnKeyDown(new KeyboardKeyEventArgs(Controls.CameraZoom, 0));
                camera.OnMouseWheel(null, new MouseWheelEventArgs(0, .125f)); camera.Update();
                Assert.AreEqual(distance - .125f, camera.TargetDistance, .00001f);
                Assert.AreEqual(yaw, camera.TargetYaw, "Zooming turned the camera");
                GameSettings.Paused = true;
                camera.OnMouseWheel(null, new MouseWheelEventArgs(0, 1));
                Assert.AreEqual(distance - .125f, camera.TargetDistance, .00001f, "Menu scrolling moved the camera");
                GameSettings.Paused = false; Cursor.SetFocus(false);
                camera.OnMouseWheel(null, new MouseWheelEventArgs(0, 1));
                Assert.AreEqual(distance - .125f, camera.TargetDistance, .00001f, "Unfocused scrolling moved the camera");
                EventDispatcher.OnKeyUp(new KeyboardKeyEventArgs(Controls.CameraZoom, 0));
            }
            finally
            {
                camera.Dispose();
                Cursor.Show = true; Cursor.SetFocus(true); Cursor.Mouse = previousMouse; Cursor.Show = previousShow;
                GameSettings.TrackpadMode = previousTrackpad; GameSettings.Paused = previousPaused;
            }
        }
    }
}
