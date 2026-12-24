using System;
using System.Numerics;
using Hedra.Engine.Rendering.Animation;

namespace Hedra.Engine.ModuleSystem.Templates
{
    public class MaterialTemplate
    {
        public float Shine { get; set; }
        public float Gel { get; set; }
        public float Glow { get; set; }
        /* Optional hexadecimal colours such as "4FD13A"; each creature gets one of them. */
        public string[] Colors { get; set; }

        public ModelMaterial Build(Random Rng)
        {
            var color = Colors == null || Colors.Length == 0
                ? Vector4.Zero
                : new Vector4(ParseColor(Colors[Rng.Next(0, Colors.Length)]), 1f);
            return new ModelMaterial(Shine, Gel, Glow, color);
        }

        public static Vector3 ParseColor(string Hexadecimal)
        {
            var value = Convert.ToInt32(Hexadecimal.TrimStart('#'), 16);
            return new Vector3(ToLinear(value >> 16 & 255), ToLinear(value >> 8 & 255), ToLinear(value & 255));
        }

        private static float ToLinear(int Channel)
        {
            var c = Channel / 255f;
            return c <= .04045f ? c / 12.92f : (float)Math.Pow((c + .055f) / 1.055f, 2.4f);
        }
    }
}
