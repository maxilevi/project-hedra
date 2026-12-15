using System;
using System.Numerics;

namespace Hedra.Numerics
{
    public static class QuaternionMath
    {
        /// <summary>
        ///     Transform a quaternion into the euler rotation (X = pitch, Y = yaw, Z = roll) that
        ///     <see cref="FromEuler" /> maps back to the same orientation.
        /// </summary>
        /// <param name="Quaternion">Quaternion to take the angles from.</param>
        /// <returns>Euler angles in degrees.</returns>
        public static Vector3 ToEuler(Quaternion Quaternion)
        {
            // Inverse of Quaternion.CreateFromYawPitchRoll, i.e. q = qYaw(Y) * qPitch(X) * qRoll(Z).
            // The previous implementation returned axis * angle, which only matches for rotations
            // around a single principal axis and broke every combined (tilted) rotation.
            var q = Quaternion;
            var lengthSquared = q.LengthSquared();
            if (lengthSquared < 1e-12f) return Vector3.Zero;
            if (Math.Abs(lengthSquared - 1f) > 1e-4f) q = Quaternion.Normalize(q);

            var sinPitch = 2f * (q.W * q.X - q.Y * q.Z);
            float pitch, yaw, roll;
            if (Math.Abs(sinPitch) >= 0.99999f)
            {
                // Gimbal lock: yaw and roll share an axis, fold everything into yaw.
                pitch = (float)(Math.PI / 2) * Math.Sign(sinPitch);
                yaw = (float)Math.Atan2(-2f * (q.X * q.Z - q.W * q.Y), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
                roll = 0f;
            }
            else
            {
                pitch = (float)Math.Asin(sinPitch);
                yaw = (float)Math.Atan2(2f * (q.X * q.Z + q.W * q.Y), 1f - 2f * (q.X * q.X + q.Y * q.Y));
                roll = (float)Math.Atan2(2f * (q.X * q.Y + q.W * q.Z), 1f - 2f * (q.X * q.X + q.Z * q.Z));
            }

            return new Vector3(pitch, yaw, roll) * Mathf.Degree;
        }

        /// <summary>
        ///     Transform an euler rotation (X,Y,Z) into a Quaternion.
        /// </summary>
        /// <param name="Euler">Euler rotation. In radians.</param>
        /// <returns>A quaternion representation of the euler angles</returns>
        public static Quaternion FromEuler(Vector3 Euler)
        {
            return Quaternion.CreateFromYawPitchRoll(Euler.Y, Euler.X, Euler.Z);
        }
    }
}
