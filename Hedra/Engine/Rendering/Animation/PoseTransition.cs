using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Hedra.Engine.Rendering.Animation
{
    /// <summary>
    ///     Carries a displayed pose from one animation into the next. When the animation changes, the difference between
    ///     what was on screen and the new animation is kept as an offset that dies out on a critically damped spring
    ///     started with the speed the joints had. The new clip plays at full strength right away, so nothing snaps,
    ///     nothing lags behind, and a transition can be interrupted by another at any moment.
    /// </summary>
    internal sealed class PoseTransition
    {
        /// <summary>Half-life in seconds of the difference. For attacks and skills, which must feel immediate.</summary>
        public const float Quick = .045f;

        /// <summary>Same, for getting back to a stance, idling or walking.</summary>
        public const float Relaxed = .085f;

        private const float SparseClipSmoothing = 16f;
        private const float MaximumTurnSpeed = 12f;
        private const float MaximumMoveSpeed = 12f;
        private const float Negligible = 1e-4f;

        private readonly JointName[] _joints;
        private readonly JointState[] _states;
        private float _halfLife = Relaxed;
        private bool _hasPose;
        private bool _pending;

        public PoseTransition(JointName[] Joints)
        {
            _joints = Joints;
            _states = new JointState[Joints.Length];
        }

        public void Begin(float HalfLife)
        {
            // An action that starts on the same frame another one ends wins.
            _halfLife = _pending ? Math.Min(_halfLife, HalfLife) : HalfLife;
            _pending = true;
        }

        /// <summary>Moves Displayed towards Target. Returns whether the pose changed.</summary>
        public bool Apply(Dictionary<JointName, JointTransform> Displayed, Dictionary<JointName, JointTransform> Target,
            float DeltaTime, Func<JointName, bool> NeedsSmoothing)
        {
            var changed = false;
            var smoothing = Math.Clamp(DeltaTime * SparseClipSmoothing, 0f, 1f);
            var starting = _pending && _hasPose;
            for (var i = 0; i < _joints.Length; ++i)
            {
                ref var displayed = ref CollectionsMarshal.GetValueRefOrNullRef(Displayed, _joints[i]);
                ref var target = ref CollectionsMarshal.GetValueRefOrNullRef(Target, _joints[i]);
                ref var state = ref _states[i];

                if (_pending || !_hasPose || !NeedsSmoothing(_joints[i])) state.Clip = target;
                else if (!state.Clip.Equals(in target))
                    state.Clip = JointTransform.Interpolate(in state.Clip, in target, smoothing);

                if (starting)
                {
                    state.Turn = ToVector(displayed.Rotation * Quaternion.Inverse(state.Clip.Rotation));
                    state.Move = displayed.Position - state.Clip.Position;
                    state.Stretch = displayed.Scale - state.Clip.Scale;
                    state.TurnSpeed = Limit(state.ShownTurnSpeed, MaximumTurnSpeed);
                    state.MoveSpeed = Limit(state.ShownMoveSpeed, MaximumMoveSpeed);
                    state.StretchSpeed = Vector3.Zero;
                    state.Active = true;
                }

                var next = state.Clip;
                if (state.Active)
                {
                    Decay(ref state.Turn, ref state.TurnSpeed, DeltaTime);
                    Decay(ref state.Move, ref state.MoveSpeed, DeltaTime);
                    Decay(ref state.Stretch, ref state.StretchSpeed, DeltaTime);
                    state.Active = !(IsNegligible(state.Turn, state.TurnSpeed) &&
                                     IsNegligible(state.Move, state.MoveSpeed) &&
                                     IsNegligible(state.Stretch, state.StretchSpeed));
                    if (state.Active)
                        next = new JointTransform(state.Clip.Scale + state.Stretch, state.Clip.Position + state.Move,
                            Quaternion.Normalize(ToQuaternion(state.Turn) * state.Clip.Rotation));
                }

                if (DeltaTime > 0 && _hasPose)
                {
                    state.ShownTurnSpeed =
                        ToVector(next.Rotation * Quaternion.Inverse(displayed.Rotation)) / DeltaTime;
                    state.ShownMoveSpeed = (next.Position - displayed.Position) / DeltaTime;
                }

                if (displayed.Equals(in next)) continue;
                displayed = next;
                changed = true;
            }

            _pending = false;
            _hasPose = true;
            return changed;
        }

        /* Exact solution of a critically damped spring, so it looks the same at any frame rate. */
        private void Decay(ref Vector3 Offset, ref Vector3 Speed, float DeltaTime)
        {
            var damping = 2f * .69314718f / _halfLife;
            var push = Speed + Offset * damping;
            var falloff = MathF.Exp(-damping * DeltaTime);
            Offset = falloff * (Offset + push * DeltaTime);
            Speed = falloff * (Speed - push * damping * DeltaTime);
        }

        private static bool IsNegligible(Vector3 Offset, Vector3 Speed)
        {
            return Offset.LengthSquared() < Negligible * Negligible && Speed.LengthSquared() < Negligible;
        }

        private static Vector3 Limit(Vector3 Value, float Maximum)
        {
            var length = Value.Length();
            return length > Maximum ? Value * (Maximum / length) : Value;
        }

        /* Rotation as axis * angle, always the short way round. */
        private static Vector3 ToVector(Quaternion Rotation)
        {
            if (Rotation.W < 0) Rotation = -Rotation;
            var axis = new Vector3(Rotation.X, Rotation.Y, Rotation.Z);
            var sine = axis.Length();
            return sine < 1e-7f ? axis * 2f : axis * (2f * MathF.Atan2(sine, Rotation.W) / sine);
        }

        private static Quaternion ToQuaternion(Vector3 Turn)
        {
            var angle = Turn.Length();
            if (angle < 1e-7f) return new Quaternion(Turn * .5f, 1f);
            return new Quaternion(Turn * (MathF.Sin(angle * .5f) / angle), MathF.Cos(angle * .5f));
        }

        private struct JointState
        {
            public JointTransform Clip;
            public Vector3 Turn, TurnSpeed, ShownTurnSpeed;
            public Vector3 Move, MoveSpeed, ShownMoveSpeed;
            public Vector3 Stretch, StretchSpeed;
            public bool Active;
        }
    }
}
