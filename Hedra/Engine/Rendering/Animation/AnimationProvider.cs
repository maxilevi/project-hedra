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
using System.Text;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Animation.ColladaParser;
using Hedra.Numerics;

namespace Hedra.Engine.Rendering.Animation
{
    /// <summary>
    ///     Description of AnimationLoader.
    /// </summary>
    public class AnimationProvider : IAnimationProvider
    {
        private readonly Dictionary<string, (float Length, KeyFrame[] Frames)> _animationCache;

        public AnimationProvider()
        {
            _animationCache = new Dictionary<string, (float, KeyFrame[])>();
        }

        public void EmptyCache()
        {
            lock (_animationCache)
            {
                _animationCache.Clear();
            }
        }

        public Animation LoadAnimation(string ColladaFile)
        {
            /* Nothing writes to the keyframes, so every character playing a clip shares them. */
            lock (_animationCache)
            {
                if (!_animationCache.TryGetValue(ColladaFile, out var clip))
                {
                    var fileContents = Encoding.ASCII.GetString(AssetManager.ReadPath(ColladaFile));
                    var data = ColladaLoader.LoadColladaAnimation(fileContents);
                    clip.Length = data.LengthSeconds;
                    clip.Frames = new KeyFrame[data.KeyFrames.Length];
                    for (var i = 0; i < clip.Frames.Length; i++) clip.Frames[i] = CreateKeyFrame(data.KeyFrames[i]);
                    _animationCache.Add(ColladaFile, clip);
                }

                return new Animation(clip.Length, clip.Frames);
            }
        }

        private static KeyFrame CreateKeyFrame(KeyFrameData Data)
        {
            var dic = new Dictionary<JointName, JointTransform>();

            for (var i = 0; i < Data.JointTransforms.Count; i++)
            {
                var jointTransform = CreateTransform(Data.JointTransforms[i]);
                dic.Add(Data.JointTransforms[i].JointNameId, jointTransform);
            }

            dic[Animator.ArmatureJointName] =
                new JointTransform(Data.ArmatureScale, Data.ArmaturePosition, QuaternionMath.FromEuler(Data.ArmatureRotation * Mathf.Radian));

            return new KeyFrame(Data.Time, dic);
        }

        private static JointTransform CreateTransform(JointTransformData Data)
        {
            var mat4 = Data.JointLocalTransform;
            var translation = new Vector3(mat4.M41, mat4.M42, mat4.M43);
            var scale = mat4.ExtractScale();
            var rotation = Extensions.FromMatrixExt(mat4);
            return new JointTransform(scale, translation, rotation);
        }
    }
}