using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using Hedra.Engine.Events;
using Hedra.Engine.IO;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Silk.NET.GLFW;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using HedraCursor = Hedra.Input.Cursor;
using MouseButton = Silk.NET.Input.MouseButton;

namespace Hedra.Engine.Loader
{
    public abstract class HedraWindow : IEventProvider, IHedraWindow
    {

        private Vector2D<int> _windowedSize;
        private long _framebufferSize;

        /// <summary>
        ///     Latest framebuffer size reported by the window system. Safe to read from the
        ///     loader thread (the splash screen draws before RenderFrame starts tracking
        ///     GameSettings.DeviceWidth/Height), unlike querying GLFW off the main thread.
        /// </summary>
        public Vector2D<int> LatestFramebufferSize
        {
            get
            {
                var packed = Interlocked.Read(ref _framebufferSize);
                return new Vector2D<int>((int)(packed >> 32), (int)(packed & 0xFFFFFFFF));
            }
        }

        private void StoreFramebufferSize(Vector2D<int> Size)
        {
            Interlocked.Exchange(ref _framebufferSize, ((long)Size.X << 32) | (uint)Size.Y);
        }
        private Vector2D<int> _windowedPosition;
        private readonly HashSet<Key> _pressedKeys = new HashSet<Key>();
        private readonly HashSet<MouseButton> _pressedButtons = new HashSet<MouseButton>();
        private readonly HashSet<MouseButton> _resumeButtons = new HashSet<MouseButton>();
        private Vector2 _mousePosition;
        private IMouse _mouse;

        protected HedraWindow(int Width, int Height, IMonitor Monitor, ContextProfile Profile, ContextFlags Flags,
            APIVersion Version)
        {
            var options = new WindowOptions
            {
                API = new GraphicsAPI(ContextAPI.OpenGL, Profile, Flags, Version),
                Size = new Vector2D<int>(Width, Height),
                ShouldSwapAutomatically = true,
                IsVisible = true,
                Title = "Project Hedra",
                VSync = false,
                WindowBorder = WindowBorder.Resizable,
                WindowState = WindowState.Normal,
            };
            Window = Monitor.CreateWindow(options);
            Window.Load += () =>
            {
                StoreFramebufferSize(Window.FramebufferSize);
                Load();
            };
            Window.FramebufferResize += StoreFramebufferSize;
            Window.Render += RenderFrame;
            Window.Update += UpdateFrame;
            Window.Resize += size =>
            {
                if (Window.WindowState == WindowState.Normal && size.X > 0 && size.Y > 0)
                {
                    _windowedSize = size;
                    GameSettings.WindowWidth = size.X;
                    GameSettings.WindowHeight = size.Y;
                }
                Resize(size);
            };
            Window.Move += position =>
            {
                if (Window.WindowState == WindowState.Normal) _windowedPosition = position;
            };
            Window.FocusChanged += focused =>
            {
                HedraCursor.SetFocus(focused);
                if (!focused)
                {
                    var keys = new List<Key>(_pressedKeys);
                    var buttons = new List<MouseButton>(_pressedButtons);
                    _pressedKeys.Clear();
                    _pressedButtons.Clear();
                    _resumeButtons.Clear();
                    foreach (var key in keys) KeyUp?.Invoke(new KeyboardKeyEventArgs(key, 0));
                    foreach (var button in buttons)
                        MouseUp?.Invoke(new MouseButtonEventArgs(button, InputAction.Release, _mousePosition));
                }
                FocusChanged(focused);
            };
            Window.Closing += () =>
            {
                HedraCursor.Release();
                Unload();
            };
            Window.Initialize();
            _windowedSize = Window.Size;
            _windowedPosition = Window.Position;

            var input = Window.CreateInput();
            var keyboard = input.Keyboards[0];
            keyboard.KeyDown += ProcessKeyDown;
            input.Keyboards[0].KeyUp += ProcessKeyUp;

            _mouse = input.Mice[0];
            _mouse.MouseMove += (_, point) =>
            {
                _mousePosition = point;
                HedraCursor.Move(point);
                MouseMove?.Invoke(new MouseMoveEventArgs(point));
            };
            _mouse.MouseDown += (_, button) =>
            {
                if (HedraCursor.TryResume())
                {
                    _resumeButtons.Add(button);
                    return;
                }
                _pressedButtons.Add(button);
                MouseDown?.Invoke(new MouseButtonEventArgs(button, InputAction.Press, _mouse.Position));
            };
            _mouse.MouseUp += (_, button) =>
            {
                _pressedButtons.Remove(button);
                if (_resumeButtons.Remove(button)) return;
                MouseUp?.Invoke(new MouseButtonEventArgs(button, InputAction.Release, _mouse.Position));
            };
            _mouse.Scroll += (_, Wheel) => MouseWheel?.Invoke(new MouseWheelEventArgs(Wheel.X, Wheel.Y));
            HedraCursor.Mouse = _mouse;

            unsafe
            {
                HedraCursor.SetFocus(GlfwProvider.GLFW.Value.GetWindowAttrib(
                    (WindowHandle*)Window.Handle, WindowAttributeGetter.Focused));
                GlfwProvider.GLFW.Value.SetCharCallback(
                    (WindowHandle*)Window.Handle,
                    (_, Codepoint) => CharWritten?.Invoke(char.ConvertFromUtf32((int)Codepoint))
                );
            }
        }

        public IWindow Window { get; }

        public event Action<MouseButtonEventArgs> MouseUp;
        public event Action<MouseButtonEventArgs> MouseDown;
        public event Action<MouseWheelEventArgs> MouseWheel;
        public event Action<MouseMoveEventArgs> MouseMove;
        public event Action<KeyboardKeyEventArgs> KeyDown;
        public event Action<KeyboardKeyEventArgs> KeyUp;
        public event Action<string> CharWritten;

        public void Run()
        {
            Window.IsVisible = true;
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
            Load();
            Window.Run();
        }

        public int Width
        {
            get => Window.Size.X;
            set => Window.Size = new Vector2D<int>(value, Window.Size.Y);
        }

        public int Height
        {
            get => Window.Size.Y;
            set => Window.Size = new Vector2D<int>(Window.Size.X, value);
        }

        public double TargetFramerate
        {
            get => Window.FramesPerSecond;
            set  {
                Window.FramesPerSecond = value;
                Window.UpdatesPerSecond = value;
            }
        }

        public bool IsExiting => Window.Handle == IntPtr.Zero || Window.IsClosing;

        public bool VSync
        {
            get => Window.VSync;
            set => Window.VSync = value;
        }

        public WindowState WindowState
        {
            get => Window.WindowState;
            set => Window.WindowState = value;
        }

        public bool Exists => !IsExiting;

        public string Title
        {
            get => Window.Title;
            set => Window.Title = value;
        }

        public void Close()
        {
            Window.Close();
        }

        public bool Fullscreen
        {
            get => Window.WindowState == WindowState.Fullscreen;
            set
            {
                if (value == Fullscreen) return;
                HedraCursor.Release();
                if (value)
                {
                    if (Window.WindowState == WindowState.Normal)
                    {
                        _windowedSize = Window.Size;
                        _windowedPosition = Window.Position;
                    }
                    Window.WindowState = WindowState.Fullscreen;
                }
                else
                {
                    var size = _windowedSize;
                    var position = _windowedPosition;
                    Window.WindowState = WindowState.Normal;
                    Window.Size = size;
                    Window.Position = position;
                }
            }
        }

        public bool CursorVisible
        {
            get => _mouse == null || _mouse.Cursor.CursorMode == CursorMode.Normal;
            set
            {
                HedraCursor.Show = value;
                if (value) HedraCursor.Release();
            }
        }

        protected abstract void RenderFrame(double Delta);
        protected abstract void UpdateFrame(double Delta);
        protected abstract void Unload();
        protected abstract void FocusChanged(bool IsFocused);
        protected abstract void Load();
        protected abstract void Resize(Vector2D<int> Size);

        private void ProcessKeyDown(IKeyboard Keyboard, Key Key, int Mods)
        {
            _pressedKeys.Add(Key);
            if (Key == Key.Escape) HedraCursor.Release();
            KeyDown?.Invoke(new KeyboardKeyEventArgs(Key, (KeyModifiers)Mods));
        }

        private void ProcessKeyUp(IKeyboard Keyboard, Key Key, int Mods)
        {
            _pressedKeys.Remove(Key);
            KeyUp?.Invoke(new KeyboardKeyEventArgs(Key, (KeyModifiers)Mods));
        }

        public void Dispose()
        {
            Window.Close();
        }
    }
}