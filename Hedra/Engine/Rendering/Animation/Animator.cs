using System;
/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 23/03/2017
 * Time: 07:23 p.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hedra.Core;
using Hedra.Framework;
using Hedra.Game;

namespace Hedra.Engine.Rendering.Animation
{
    public class Animator
    {
        public static JointName ArmatureJointName = new JointName("Armature");
        private readonly Joint _rootJoint;
        private float _blendingAnimationTime;
        private JointName[] _blendJoints;
        private Dictionary<JointName, JointTransform> _currentBlendPose;
        private readonly Dictionary<JointName, JointTransform> _currentPose;
        private readonly ObjectPool<KeyFrame[]> _framePool;
        private Dictionary<JointName, JointTransform> _pose;
        private readonly JointName[] _poseKeys;
        private readonly PoseTransition _transition;
        private readonly Func<JointName, bool> _needsSmoothing;
        private readonly bool _isHumanoid;
        private readonly Dictionary<KeyFrame[], JointName[]> _blendJointsCache = new();
        private readonly HashSet<JointName> _blendedNow = new();
        private Animation _interrupted;
        private float _interruptedTime;

        public Animator(Joint RootJoint)
        {
            _rootJoint = RootJoint;
            _framePool = new ObjectPool<KeyFrame[]>(() => new KeyFrame[2]);
            _currentPose = new Dictionary<JointName, JointTransform>();
            _currentBlendPose = new Dictionary<JointName, JointTransform>();
            _pose = new Dictionary<JointName, JointTransform>();
            SetupDictionaries(_rootJoint);
            // This private pose is initialized from the skeleton once. Animation
            // keyframes may have extra curves, but never add keys to this pose.
            _poseKeys = new JointName[_pose.Count];
            _pose.Keys.CopyTo(_poseKeys, 0);
            _transition = new PoseTransition(_poseKeys);
            _needsSmoothing = NeedsSmoothing;
            _isHumanoid = _pose.ContainsKey(new JointName("Chest")) && _pose.ContainsKey(new JointName("Hand_L"));
        }

        public float AnimationTime { get; private set; }
        public float AnimationSpeed { get; set; } = 1f;
        public bool Stop { get; set; }

        public Animation AnimationPlaying { get; private set; }

        public Animation BlendingAnimation { get; private set; }

        private void SetupDictionaries(Joint Root)
        {
            void DoSetup(Joint Node)
            {
                _currentBlendPose.Add(Node.Name, JointTransform.Default);
                _currentPose.Add(Node.Name, JointTransform.Default);
                _pose.Add(Node.Name, JointTransform.Default);

                for (var i = 0; i < Node.Children.Count; i++) DoSetup(Node.Children[i]);
            }
            
            _currentBlendPose.Add(ArmatureJointName, JointTransform.Default);
            _currentPose.Add(ArmatureJointName, JointTransform.Default);
            _pose.Add(ArmatureJointName, JointTransform.Default);
            
            DoSetup(Root);
        }

        public void Reset()
        {
            // Skills reset the model when they end. Remember where the walk was so it goes on from the same step.
            if (AnimationPlaying != null)
            {
                _interrupted = AnimationPlaying;
                _interruptedTime = AnimationTime;
            }
            AnimationPlaying = null;
            EndBlending();
        }

        public void ResetBlending()
        {
            if (BlendingAnimation == null) return;
            BlendingAnimation.Reset();
            EndBlending();
        }

        private void EndBlending()
        {
            BlendingAnimation = null;
            _blendedNow.Clear();
            _transition.Begin(PoseTransition.Relaxed);
        }

        public void PlayAnimation(Animation Animation)
        {
            AnimationPlaying = Animation;
            AnimationPlaying.Reset();
            AnimationTime = Animation == _interrupted && Animation.Loop ? _interruptedTime : 0;
            _interrupted = null;
            _transition.Begin(Animation.Loop ? PoseTransition.Relaxed : PoseTransition.Quick);
        }

        public void BlendAnimation(Animation Animation)
        {
            if (!_blendJointsCache.TryGetValue(Animation.KeyFrames, out _blendJoints))
                _blendJointsCache[Animation.KeyFrames] = _blendJoints = CalculateJointsToBlend(Animation);
            _blendedNow.Clear();
            _blendedNow.UnionWith(_blendJoints);
            BlendingAnimation = Animation;
            BlendingAnimation.Reset();
            _blendingAnimationTime = 0;
            _transition.Begin(Animation.Loop ? PoseTransition.Relaxed : PoseTransition.Quick);
        }

        public bool Update()
        {
            if (AnimationPlaying == null || Stop) return false;

            var animationPose = CalculateCurrentAnimationPose(_currentPose);
            var interpolated = _transition.Apply(_pose, animationPose, Time.IndependentDeltaTime, _needsSmoothing);
            if (interpolated)
            {
                ApplyPoseToJoints(_pose, _rootJoint, Matrix4x4.Identity);
            }
            IncreaseAnimationTime();
            return interpolated;
        }

        /* Clips that only have a few hand-made keys turn sharply at each of them. */
        private bool NeedsSmoothing(JointName Joint)
        {
            return (_blendedNow.Contains(Joint) ? BlendingAnimation : AnimationPlaying)?.IsSparse ?? true;
        }

        private void IncreaseAnimationTime()
        {
            if (Stop || GameSettings.Paused && !GameManager.InStartMenu) return;

            if (AnimationPlaying != null)
            {
                AnimationTime += Time.IndependentDeltaTime * AnimationPlaying.Speed * AnimationSpeed;
                AnimationPlaying.DispatchEvents(Progress(AnimationTime, AnimationPlaying.Length));
                if (AnimationTime > AnimationPlaying.Length)
                {
                    AnimationPlaying.Reset();
                    // A single-keyframe animation has Length 0; x % 0 is NaN and would
                    // freeze the animation and its events forever.
                    if (AnimationPlaying.Loop)
                        AnimationTime = AnimationPlaying.Length > 0 ? AnimationTime % AnimationPlaying.Length : 0;
                    else AnimationPlaying = null;
                }
            }

            if (BlendingAnimation == null) return;
            _blendingAnimationTime += Time.IndependentDeltaTime * BlendingAnimation.Speed * AnimationSpeed;
            BlendingAnimation.DispatchEvents(Progress(_blendingAnimationTime, BlendingAnimation.Length));
            if (_blendingAnimationTime > BlendingAnimation.Length)
            {
                BlendingAnimation.Reset();
                // Held poses such as the attack stance stay until whoever started them moves on.
                if (BlendingAnimation.Loop && BlendingAnimation.Length > 0)
                    _blendingAnimationTime %= BlendingAnimation.Length;
                else
                    EndBlending();
            }
        }

        /**
         * This method returns the current animation pose of the entity. It returns
         * the desired local-space transforms for all the joints in a map, indexed
         * by the name of the joint that they correspond to.
         * 
         * The pose is calculated based on the previous and next keyframes in the
         * current animation. Each keyframe provides the desired pose at a certain
         * time in the animation, so the animated pose for the current time can be
         * calculated by interpolating between the previous and next keyframe.
         * 
         * This method first finds the preious and next keyframe, calculates how far
         * between the two the current animation is, and then calculated the pose
         * for the current animation time by interpolating between the transforms at
         * those keyframes.
         * 
         * @return The current pose as a map of the desired local-space transforms
         * for all the joints. The transforms are indexed by the name ID of
         * the joint that they should be applied to.
         */
        private Dictionary<JointName, JointTransform> CalculateCurrentAnimationPose(
            Dictionary<JointName, JointTransform> Pose)
        {
            var currentFrames = _framePool.GetObject();
            GetPreviousAndNextFrames(AnimationPlaying, AnimationTime, currentFrames);
            var currentProgression = CalculateProgression(currentFrames[0], currentFrames[1], AnimationTime);
            var pose = InterpolateJointPosesFromKeyframes(currentFrames[0], currentFrames[1], currentProgression,
                ref Pose);
            _framePool.PutObject(currentFrames);

            if (BlendingAnimation != null)
            {
                var blendingFrames = _framePool.GetObject();
                GetPreviousAndNextFrames(BlendingAnimation, _blendingAnimationTime, blendingFrames);
                var blendingProgression =
                    CalculateProgression(blendingFrames[0], blendingFrames[1], _blendingAnimationTime);
                var blendingPose = InterpolateJointPosesFromKeyframes(blendingFrames[0], blendingFrames[1],
                    blendingProgression, ref _currentBlendPose);
                _framePool.PutObject(blendingFrames);
                for (var i = 0; i < _blendJoints.Length; i++) pose[_blendJoints[i]] = blendingPose[_blendJoints[i]];
            }

            return pose;
        }

        /**
         * This is the method where the animator calculates and sets those all-
         * important "joint transforms" that I talked about so much in the tutorial.
         * 
         * This method applies the current pose to a given joint, and all of its
         * descendants. It does this by getting the desired local-transform for the
         * current joint, before applying it to the joint. Before applying the
         * transformations it needs to be converted from local-space to model-space
         * (so that they are relative to the model's origin, rather than relative to
         * the parent joint). This can be done by multiplying the local-transform of
         * the joint with the model-space transform of the parent joint.
         * 
         * The same thing is then done to all the child joints.
         * 
         * Finally the inverse of the joint's bind transform is multiplied with the
         * model-space transform of the joint. This basically "subtracts" the
         * joint's original bind (no animation applied) transform from the desired
         * pose transform. The result of this is then the transform required to move
         * the joint from its original model-space transform to it's desired
         * model-space posed transform. This is the transform that needs to be
         * loaded up to the vertex shader and used to transform the vertices into
         * the current pose.
         * 
         * @param currentPose
         * - a map of the local-space transforms for all the joints for
         * the desired pose. The map is indexed by the name of the joint
         * which the transform corresponds to.
         * @param joint
         * - the current joint which the pose should be applied to.
         * @param parentTransform
         * - the desired model-space transform of the parent joint for
         * the pose.
         */
        private void ApplyPoseToJoints(Dictionary<JointName, JointTransform> CurrentPose, Joint Root,
            Matrix4x4 ParentTransform)
        {
            ApplyJointPose(CurrentPose, Root, ParentTransform);
            var armature = CurrentPose[ArmatureJointName];
            ArmatureScaleMatrix = Matrix4x4.CreateScale(armature.Scale);
            ArmatureRotationMatrix = Matrix4x4.CreateFromQuaternion(armature.Rotation);
            ArmatureTranslationMatrix = Matrix4x4.CreateTranslation(armature.Position);
        }

        private static void ApplyJointPose(Dictionary<JointName, JointTransform> CurrentPose, Joint Node,
            Matrix4x4 ParentTransform)
        {
            // No dictionary entries are added during application. Updating the
            // stored transform also retains its existing local-matrix cache.
            ref var local = ref CollectionsMarshal.GetValueRefOrNullRef(CurrentPose, Node.Name);
            if (Unsafe.IsNullRef(ref local)) throw new KeyNotFoundException();
            var current = local.LocalTransform * ParentTransform;
            for (var i = 0; i < Node.Children.Count; i++) ApplyJointPose(CurrentPose, Node.Children[i], current);
            Node.AnimatedTransform = Node.InverseBindTransform * current;
        }

        public Matrix4x4 ArmatureScaleMatrix { get; private set; } = Matrix4x4.Identity;

        public Matrix4x4 ArmatureRotationMatrix { get; private set; } = Matrix4x4.Identity;
        
        public Matrix4x4 ArmatureTranslationMatrix { get; private set; } = Matrix4x4.Identity;
        /**
         * Finds the previous keyframe in the animation and the next keyframe in the
         * animation, and returns them in an array of length 2. If there is no
         * previous frame (perhaps current animation time is 0.5 and the first
         * keyframe is at time 1.5) then the first keyframe is used as both the
         * previous and next keyframe. The last keyframe is used for both next and
         * previous if there is no next keyframe.
         * 
         * @return The previous and next keyframes, in an array which therefore will
         * always have a length of 2.
         */
        private static void GetPreviousAndNextFrames(Animation Animation, float Time, KeyFrame[] CurrentFrames)
        {
            var allFrames = Animation.KeyFrames;
            var previousFrame = allFrames[0];
            var nextFrame = allFrames[0];
            for (var i = 1; i < allFrames.Length; i++)
            {
                nextFrame = allFrames[i];
                if (nextFrame.TimeStamp > Time) break;
                previousFrame = allFrames[i];
            }

            ;
            CurrentFrames[0] = previousFrame;
            CurrentFrames[1] = nextFrame;
        }

        private static float CalculateProgression(KeyFrame PreviousFrame, KeyFrame NextFrame, float Time)
        {
            if (PreviousFrame == NextFrame) return 0.5f;

            var totalTime = NextFrame.TimeStamp - PreviousFrame.TimeStamp;
            // Keyframes sharing a timestamp would divide by zero and feed NaN into the slerp.
            if (totalTime <= 0) return 1f;
            var currentTime = Time - PreviousFrame.TimeStamp;
            return Math.Clamp(currentTime / totalTime, 0f, 1f);
        }

        private static float Progress(float Time, float Length)
        {
            return Length > 0 ? Time / Length : 1f;
        }

        private Dictionary<JointName, JointTransform> InterpolateJointPosesFromKeyframes(KeyFrame PreviousFrame,
            KeyFrame NextFrame, float Progression, ref Dictionary<JointName, JointTransform> Pose)
        {
            foreach (var pair in PreviousFrame.Pose)
            {
                var previousTransform = pair.Value;
                var nextTransform = NextFrame.Pose[pair.Key];
                var currentTransform = JointTransform.Interpolate(in previousTransform, in nextTransform, Progression);
                Pose[pair.Key] = currentTransform;
            }

            return Pose;
        }

        /* The joints an action takes over from the animation below it: the ones it moves, plus the whole upper body
         * of humanoids. An arm that is held still during a swing is still part of the swing. */
        private JointName[] CalculateJointsToBlend(Animation Animation)
        {
            var first = Animation.KeyFrames[0].Pose;
            var joints = new HashSet<JointName>();
            for (var i = 0; i < Animation.KeyFrames.Length; i++)
                foreach (var pair in Animation.KeyFrames[i].Pose)
                {
                    var isUpperBody = _isHumanoid && !IsLowerBody(pair.Key);
                    if (isUpperBody || first.TryGetValue(pair.Key, out var start) && HasMoved(in start, pair.Value))
                        joints.Add(pair.Key);
                }

            var result = new JointName[joints.Count];
            joints.CopyTo(result);
            return result;
        }

        private static bool HasMoved(in JointTransform A, in JointTransform B)
        {
            const float minimumDistance = .01f;
            const float maximumCosine = .99999f; // About half a degree.
            return (A.Position - B.Position).LengthSquared() > minimumDistance * minimumDistance ||
                   Math.Abs(Quaternion.Dot(A.Rotation, B.Rotation)) < maximumCosine;
        }

        private static bool IsLowerBody(JointName Joint)
        {
            var name = Joint.Name;
            return name == ArmatureJointName.Name || name.StartsWith("Root") || name.StartsWith("Leg") ||
                   name.StartsWith("Calf") || name.StartsWith("Foot");
        }
    }
}
