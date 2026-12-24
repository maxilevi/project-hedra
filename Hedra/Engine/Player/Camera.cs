using System;
using System.Numerics;
using BulletSharp;
using Hedra.Core;
using Hedra.Engine.Bullet;
using Hedra.Engine.Events;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Input;
using Hedra.Localization;
using Hedra.Numerics;
using Hedra.WeaponSystem;

namespace Hedra.Engine.Player
{
    public class Camera : EventListener, ICamera
    {
        private const float DefaultDistance = DefaultMaxDistance;
        public const float DefaultMaxDistance = 24f;
        public const float DefaultMinDistance = 2.0f;
        public const float DefaultMaxPitch = 1.5f;
        public const float DefaultMinPitch = -2f;
        private const float DistanceBuffer = 1.75f;
        public static Vector3 DefaultCameraHeight = Vector3.UnitY * 8.0f;
        public static Func<Vector3> DefaultDelegate;

        private const float AimDistance = .55f;
        private const float AimFieldOfView = .82f;
        private const float AimSensitivity = .65f;
        private const float ShoulderOffset = 3.25f;

        private readonly ClosestRayResultCallback _callback;
        private readonly IPlayer _player;
        private Vector3 _interpolatedPosition;
        private Vector3 _interpolatedZoomOut;
        private Vector3 _lastDelegateValue;
        private Vector2 _lastMousePosition;
        private float _previousAlpha = -1f;
        private Vector3 _targetZoomOut;
        private float _wheelDelta;
        private float _aim;
        private float _shoulder;
        private float _kick;
        /* Two-finger trackpad swipes, accumulated between frames and applied like mouse motion. */
        private Vector2 _swipeDelta;
        /* Scroll units to equivalent cursor pixels for camera turning. */
        private const float SwipeToPixels = 6f;
        private float _xDelta;
        private float _yDelta;

        public Camera(IPlayer Player)
        {
            _player = Player;
            var src = BulletSharp.Math.Vector3.Zero;
            var dst = BulletSharp.Math.Vector3.Zero;
            _callback = new ClosestRayResultCallback(ref src, ref dst);
            Reset();
        }

        private Vector3 LookAtPoint => new Vector3(Forward.X, Pitch, Forward.Z);

        private Vector3 CameraLookAtPosition => _interpolatedPosition + CameraOrientation + CameraHeight + ViewOffset;

        /* Moves the eye and what it looks at together, so the view direction stays the same. */
        private Vector3 ViewOffset => Right * _shoulder - LookAtPoint * _kick;

        public bool Aiming { get; set; }

        public void Kick(float Strength)
        {
            _kick = Math.Max(_kick, Strength);
        }

        private Vector3 CameraOrientation => GetCameraOrientation();

        public float TargetPitch { get; set; }
        public float TargetYaw { get; set; }
        public float MaxDistance { get; set; }
        public float MinDistance { get; set; }
        public float MaxPitch { get; set; }
        public float MinPitch { get; set; }
        public float Distance { get; set; }
        public float WheelSpeed { get; set; }
        public bool CaptureMovement { get; set; }
        public float AddedDistance { get; set; }
        public bool LockMouse { get; set; }
        public bool AllowClipping { get; set; }
        public Matrix4x4 ModelViewMatrix { get; private set; }
        public Func<Vector3> PositionDelegate { get; set; }
        public float Pitch { get; set; }
        public float Yaw { get; set; }
        public float StackedYaw { get; private set; }

        public void Reset()
        {
            if (DefaultDelegate == null) DefaultDelegate = () => _player.Model.ModelPosition;
            PositionDelegate = DefaultDelegate;
            WheelSpeed = 1;
            CaptureMovement = true;
            LockMouse = true;
            MaxDistance = DefaultMaxDistance;
            MinDistance = DefaultMinDistance;
            MaxPitch = DefaultMaxPitch;
            MinPitch = DefaultMinPitch;
            CameraHeight = DefaultCameraHeight;
        }

        public void Update()
        {
            Interpolate();
            UpdateAim();
            ClampYaw();

            var canLook = !GameSettings.Paused && !GameManager.IsLoading && !GameManager.InStartMenu &&
                          !_player.IsDead && !GameSettings.ContinousMove && LockMouse && CaptureMovement;
            var delta = Cursor.ReadLookDelta(canLook, GameSettings.TrackpadMode &&
                (GameManager.Keyboard?[Controls.CameraLook] ?? false));
            /* Swiping moves the view the way dragging the scene would (natural scrolling is already applied). */
            delta -= _swipeDelta * SwipeToPixels;
            _swipeDelta = Vector2.Zero;
            _xDelta = delta.X;
            _yDelta = delta.Y;
            if (canLook) ManageRotations();

            bool ShouldMove(out float NewDistance)
            {
                return IsColliding(GetCameraEyePosition(), out NewDistance) ||
                       IsColliding(GetCameraEyePosition(Distance + DistanceBuffer), out NewDistance);
            }

            var entered = false;
            while (!GameManager.IsLoading && !GameManager.InStartMenu && TargetDistance > MinDistance &&
                   ShouldMove(out var newDistance))
            {
                TargetDistance -= Time.IndependentDeltaTime;
                Distance -= Time.IndependentDeltaTime;
                entered = true;
            }

            /* Widen the view a little while sprinting so speed is felt, easing in and out. */
            var kick = _player.IsSprinting && _player.IsMoving && !GameManager.InStartMenu ? 7f : 0f;
            Culling.FieldOfViewKick = Mathf.Lerp(Culling.FieldOfViewKick, kick,
                Math.Min(1f, Time.IndependentDeltaTime * 6f));

            BuildCameraMatrix();
            Culling.BuildFrustum(ModelViewMatrix);
        }


        private void UpdateAim()
        {
            var delta = Time.IndependentDeltaTime;
            var aiming = Aiming && !_player.IsDead && !GameManager.InStartMenu && !GameManager.IsLoading;
            _aim = Mathf.Lerp(_aim, aiming ? 1f : 0f, Mathf.SmoothFactor(9f, delta));
            if (_aim < .001f) _aim = 0f;
            _kick = Mathf.Lerp(_kick, 0f, Mathf.SmoothFactor(12f, delta));
            /* Stay behind the character when a wall is in the way of the shoulder. */
            var shoulder = _aim > 0f && IsShoulderFree() ? ShoulderOffset * _aim : 0f;
            _shoulder = Mathf.Lerp(_shoulder, shoulder, Mathf.SmoothFactor(14f, delta));
            Culling.FieldOfViewScale = Mathf.Lerp(1f, AimFieldOfView, _aim);
        }

        private bool IsShoulderFree()
        {
            var center = _interpolatedPosition + CameraHeight;
            return !Aim.Raycast(center, center + Right * (ShoulderOffset + DistanceBuffer), out _);
        }

        public void BuildCameraMatrix()
        {
            var shake = HitFeedback.ShakeOffset(Right, Vector3.UnitY);
            ModelViewMatrix = Matrix4x4.CreateLookAt(CameraEyePosition + shake, CameraLookAtPosition + shake,
                Vector3.UnitY);
        }

        public float TargetDistance { get; set; } = DefaultDistance;

        public Vector3 LookingDirection => LookAtPoint.NormalizedFast();

        public Vector3 Forward => new Vector3((float)Math.Cos(Yaw), 0, (float)Math.Sin(Yaw));

        public Vector3 Backward => -Forward;

        public Vector3 Right => new Vector3((float)Math.Cos(Yaw + Math.PI / 2), 0, (float)Math.Sin(Yaw + Math.PI / 2));

        public Vector3 Left => -Right;

        public Vector3 CameraHeight { get; set; }

        public Vector3 CameraEyePosition => GetCameraEyePosition();

        public Vector3 CrossDirection
        {
            get
            {
                var lookingDir = new Vector4(0f, 0f, -1.0f, 1.0f);
                lookingDir = Vector4.Transform(lookingDir, Culling.ProjectionMatrix.Inverted());
                lookingDir = new Vector4(lookingDir.X, lookingDir.Y, -1f, 0f);
                lookingDir = Vector4.Transform(lookingDir, Culling.ModelViewMatrix.Inverted());
                return lookingDir.Xyz().NormalizedFast();
            }
        }

        private void ManageRotations()
        {
            var sensibility = GameSettings.MouseSensibility * Mathf.Lerp(1f, AimSensitivity, _aim);
            TargetYaw += _xDelta * sensibility * 0.0025f;
            StackedYaw += _xDelta * sensibility * 0.0025f;

            var possiblePitch = (!GameSettings.InvertMouse ? -_yDelta : _yDelta) * sensibility *
                                0.0025f;
            TargetPitch = Mathf.Clamp(TargetPitch + possiblePitch, MinPitch, MaxPitch);
            if (Math.Abs(TargetPitch - MinPitch) < 0.005f)
            {
                //TargetPitch += Time.IndependentDeltaTime * 4f;
                //Pitch += Time.IndependentDeltaTime * 8f;
                //TargetDistance = Math.Max(TargetDistance - Time.IndependentDeltaTime * 16f, MinDistance);
                //Distance = Math.Max(Distance - Time.IndependentDeltaTime * 24f, MinDistance);
            }
        }

        private void Interpolate()
        {
            _targetZoomOut = _player.IsMoving && !_player.IsUnderwater ? _player.Orientation * 2.0f : Vector3.Zero;
            if (DefaultDelegate == PositionDelegate)
                _targetZoomOut += _player.IsJumping ? Vector3.UnitY * 2f : Vector3.Zero;
            _interpolatedZoomOut = Mathf.Lerp(_interpolatedZoomOut, _targetZoomOut,
                Mathf.SmoothFactor(2f, Time.DeltaTime));
            _interpolatedPosition = PositionDelegate() - _interpolatedZoomOut;
            // Unclamped "dt * speed" lerps overshoot on frame hitches (e.g. the frame a menu is built),
            // which is what made the camera jerk when opening interfaces.
            var rotationFactor = Mathf.SmoothFactor(16f, Time.IndependentDeltaTime);
            Pitch = GameSettings.SmoothCamera ? Mathf.Lerp(Pitch, TargetPitch, rotationFactor) : TargetPitch;
            // Follow the shortest arc so a TargetYaw that differs by a multiple of 2*PI
            // (wrapping, restored interface state) does not spin the camera a full turn.
            Yaw = GameSettings.SmoothCamera
                ? Mathf.LerpAngle(Yaw, TargetYaw, rotationFactor)
                : TargetYaw;
            Distance = Mathf.Lerp(Distance, TargetDistance + AddedDistance * Time.TimeScale,
                Mathf.SmoothFactor(3f, Time.IndependentDeltaTime));
        }

        private void ClampYaw()
        {
            const float tau = (float)(Math.PI * 2f);
            if (TargetYaw > tau) TargetYaw -= tau;
            if (TargetYaw < -tau) TargetYaw += tau;

            // Keep the smoothed yaw on the same turn as its target so the two never drift apart by 2*PI.
            Yaw = TargetYaw - Mathf.DeltaAngle(Yaw, TargetYaw);
        }

        public override void OnMouseWheel(object Sender, MouseWheelEventArgs E)
        {
            if (GameSettings.Paused || GameManager.IsLoading || GameManager.InStartMenu ||
                !CaptureMovement || !LockMouse || !Cursor.Focused || _player.IsDead) return;

            if (GameSettings.TrackpadMode && !IsZoomModifierHeld())
            {
                _swipeDelta += new Vector2(E.OffsetX, E.OffsetY);
                return;
            }

            var delta = E.OffsetY;
            var newDistance = TargetDistance - delta * WheelSpeed;
            if (IsColliding(GetCameraEyePosition(newDistance), out _) ||
                IsColliding(GetCameraEyePosition(newDistance + DistanceBuffer), out _)) return;

            TargetDistance -= delta * WheelSpeed;
            TargetDistance = Mathf.Clamp(TargetDistance, 1.5f, MaxDistance);
            _wheelDelta = E.OffsetY;
        }

        private static bool IsZoomModifierHeld()
        {
            var keyboard = GameManager.Keyboard;
            return keyboard != null && keyboard[Controls.CameraZoom];
        }

        private Vector3 GetCameraOrientation(float CameraDistance)
        {
            return CameraDistance * Mathf.Lerp(1f, AimDistance, _aim) * LookAtPoint;
        }

        private Vector3 GetCameraOrientation()
        {
            return GetCameraOrientation(Distance);
        }

        private Vector3 GetCameraEyePosition(float CameraDistance)
        {
            return _interpolatedPosition - GetCameraOrientation(CameraDistance) + CameraHeight + ViewOffset;
        }

        private Vector3 GetCameraEyePosition()
        {
            return _interpolatedPosition - GetCameraOrientation() + CameraHeight + ViewOffset;
        }

        private bool IsColliding(Vector3 Position, out float NewDistance)
        {
            NewDistance = 0;
            if (AllowClipping) return false;
            BulletPhysics.ResetCallback(_callback);
            _callback.CollisionFilterMask = (int)(CollisionFilterGroups.StaticFilter | BulletPhysics.TerrainFilter);
            var src = Position.Compatible();
            var dst = _player.Position.Compatible() + BulletSharp.Math.Vector3.UnitY;
            _callback.RayFromWorld = dst;
            _callback.RayToWorld = src;
            BulletPhysics.Raycast(ref dst, ref src, _callback);
            NewDistance = (dst - _callback.HitPointWorld).Compatible().LengthFast();
            return _callback.HasHit;
        }
    }
}