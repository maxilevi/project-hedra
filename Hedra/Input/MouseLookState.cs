using System.Numerics;

namespace Hedra.Input
{
    // OS cursor ownership and relative motion are independent of simulation ticks.
    public sealed class MouseLookState
    {
        private Vector2 _position;
        private Vector2 _delta;
        private bool _hasPosition;
        private bool _released;
        private bool _active;
        private bool _trackpad;
        public bool Focused { get; private set; } = true;
        public bool Captured { get; private set; }

        public void Configure(bool Active, bool Trackpad, bool LookHeld)
        {
            _active = Active;
            _trackpad = Trackpad;
            SetCaptured(Active && Focused && !_released && (!Trackpad || LookHeld));
        }

        public void SetFocus(bool Value)
        {
            Focused = Value;
            if (!Value) Release();
        }

        public void Release()
        {
            _released = true;
            SetCaptured(false);
        }

        public void Resume()
        {
            _released = false;
        }

        public bool TryResume()
        {
            if (!_released || !_active || !Focused || _trackpad) return false;
            Resume();
            return true; // The click that resumes camera control must not attack.
        }

        public void Move(Vector2 Position)
        {
            if (Captured && _hasPosition) _delta += Position - _position;
            _position = Position;
            _hasPosition = true;
        }

        public Vector2 ConsumeDelta()
        {
            var delta = _delta;
            _delta = Vector2.Zero;
            return delta;
        }

        private void SetCaptured(bool Value)
        {
            if (Captured == Value) return;
            Captured = Value;
            _hasPosition = false;
            _delta = Vector2.Zero;
        }
    }
}
