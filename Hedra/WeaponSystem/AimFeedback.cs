using System;

namespace Hedra.WeaponSystem
{
    public enum HitStrength
    {
        Normal,
        Critical,
        Kill
    }

    /// <summary>What the crosshair has to show about the player's own shots.</summary>
    public static class AimFeedback
    {
        /* Same limit the golden damage numbers use. */
        private const float CriticalDamage = 1.85f;
        public static event Action Shot;
        public static event Action<HitStrength> Hit;

        public static void ReportShot()
        {
            Shot?.Invoke();
        }

        public static void ReportHit(float Damage, float BaseDamage, bool Killed)
        {
            Hit?.Invoke(Killed ? HitStrength.Kill
                : Damage > BaseDamage * CriticalDamage ? HitStrength.Critical
                : HitStrength.Normal);
        }
    }
}
