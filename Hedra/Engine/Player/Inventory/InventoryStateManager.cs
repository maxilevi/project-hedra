using System;
using System.Collections;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.Management;
using Hedra.Input;
using Hedra.Numerics;

namespace Hedra.Engine.Player.Inventory
{
    public delegate void OnStateChangeEventHandler(bool State);

    public class InventoryStateManager : StateManager
    {
        private const float ExitSpeed = 16f;
        private const float ExitTimeout = 1.5f;
        private const float Epsilon = 0.01f;
        private const float FocusSpeed = 16f;
        private const float FocusPitch = 0f;
        private const float FocusDistance = 10f;
        private static readonly Vector3 FocusHeight = Vector3.UnitY * 4;
        private bool _isExiting;

        public InventoryStateManager(IPlayer Player)
        {
            RegisterStateItem(() => Player.View.TargetPitch, O => Player.View.TargetPitch = (float)O);
            RegisterStateItem(() => Player.View.CameraHeight, O => Player.View.CameraHeight = (Vector3)O);
            RegisterStateItem(() => Player.View.TargetDistance, O => Player.View.TargetDistance = (float)O);
            RegisterStateItem(() => Player.View.TargetYaw, O => Player.View.TargetYaw = (float)O, IsAngle: true);
            RegisterStateItem(() => Player.View.LockMouse, O => Player.View.LockMouse = (bool)O);
            RegisterStateItem(() => Cursor.Show, O => Cursor.Show = (bool)O);
            RegisterStateItem(() => Player.Movement.CaptureMovement, O => Player.Movement.CaptureMovement = (bool)O);
            RegisterStateItem(() => Player.View.CaptureMovement, O => Player.View.CaptureMovement = (bool)O);
            RegisterStateItem(() => Player.View.PositionDelegate, O => Player.View.PositionDelegate = (Func<Vector3>)O,
                true);
            RegisterStateItem(() => Player.IsSitting, O => Player.IsSitting = (bool)O, true);
        }

        public event OnStateChangeEventHandler OnStateChange;

        /// <summary>
        ///     Eases the camera towards the "look at the character" framing used by the full screen interfaces.
        /// </summary>
        public static void FocusCamera(IPlayer Player, float HeightSpeed = FocusSpeed)
        {
            var view = Player.View;
            var factor = Mathf.SmoothFactor(FocusSpeed, Time.IndependentDeltaTime);
            view.TargetPitch = Mathf.Lerp(view.TargetPitch, FocusPitch, factor);
            view.TargetDistance = Mathf.Lerp(view.TargetDistance, FocusDistance, factor);
            // Shortest arc: TargetYaw lives in (-2PI, 2PI) while Atan2 is in (-PI, PI], so a plain
            // lerp could rotate the long way around the character.
            var faceYaw = (float)Math.Atan2(-Player.Orientation.Z, -Player.Orientation.X);
            view.TargetYaw = Mathf.LerpAngle(view.TargetYaw, faceYaw, factor);
            view.CameraHeight = Mathf.Lerp(view.CameraHeight, FocusHeight,
                Mathf.SmoothFactor(HeightSpeed, Time.IndependentDeltaTime));
        }

        public override void ReleaseState()
        {
            if (!_state) throw new InvalidOperationException("Cannot release an empty state.");
            if (_isExiting) return;
            TaskScheduler.Concurrent(LerpState);
        }

        public override void CaptureState()
        {
            base.CaptureState();
            OnStateChange?.Invoke(_state);
        }

        private IEnumerator LerpState()
        {
            _isExiting = true;
            foreach (var cacheItem in _cache)
                if (cacheItem.Key.ReleaseFirst)
                    cacheItem.Key.Setter.Invoke(cacheItem.Value);

            var elapsed = 0f;
            while (_state && elapsed < ExitTimeout)
            {
                // Independent time: the camera must still settle if the game gets paused mid-transition.
                var factor = Mathf.SmoothFactor(ExitSpeed, Time.IndependentDeltaTime);
                var finishedLerp = true;
                foreach (var cacheItem in _cache)
                {
                    var item = cacheItem.Key;
                    if (cacheItem.Value is float target)
                    {
                        var current = (float)item.Getter.Invoke();
                        var next = item.IsAngle
                            ? Mathf.LerpAngle(current, target, factor)
                            : Mathf.Lerp(current, target, factor);
                        item.Setter.Invoke(next);
                        var remaining = item.IsAngle ? Mathf.DeltaAngle(next, target) : target - next;
                        finishedLerp &= Math.Abs(remaining) < Epsilon;
                    }
                    else if (cacheItem.Value is Vector3 targetVector)
                    {
                        var next = Mathf.Lerp((Vector3)item.Getter.Invoke(), targetVector, factor);
                        item.Setter.Invoke(next);
                        finishedLerp &= (targetVector - next).Length() < Epsilon;
                    }
                }

                if (finishedLerp) break;
                elapsed += Time.IndependentDeltaTime;
                yield return null;
            }

            foreach (var cacheItem in _cache)
            {
                var item = cacheItem.Key;
                if (item.IsAngle && cacheItem.Value is float angle)
                {
                    // Land on the turn the camera is already on, otherwise the restored value can be
                    // 2*PI away from the current one and the camera would spin around to reach it.
                    var current = (float)item.Getter.Invoke();
                    item.Setter.Invoke(current + Mathf.DeltaAngle(current, angle));
                }
                else
                {
                    item.Setter.Invoke(cacheItem.Value);
                }
            }

            _cache.Clear();
            _state = false;
            OnStateChange?.Invoke(_state);
            _isExiting = false;
        }
    }
}
