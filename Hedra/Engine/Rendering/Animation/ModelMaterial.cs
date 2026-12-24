using System.Numerics;

namespace Hedra.Engine.Rendering.Animation
{
    /// <summary>How the surface of an animated model reacts to light. Every amount goes from zero to one.</summary>
    public readonly struct ModelMaterial
    {
        public static readonly ModelMaterial Default = new ModelMaterial(.06f, 0f, 0f, Vector4.Zero);

        /* Glints, as on shells and wet skin. */
        public readonly float Shine;
        /* See-through, wobbling jelly. */
        public readonly float Gel;
        /* Shines by itself along the outline. */
        public readonly float Glow;
        /* Linear colour that replaces the model's own by the amount in W. */
        public readonly Vector4 Color;

        public ModelMaterial(float Shine, float Gel, float Glow, Vector4 Color)
        {
            this.Shine = Shine;
            this.Gel = Gel;
            this.Glow = Glow;
            this.Color = Color;
        }
    }
}
