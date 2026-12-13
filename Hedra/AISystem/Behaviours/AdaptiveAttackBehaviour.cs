using System;
using System.Buffers;
using Hedra.Core;
using Hedra.Engine;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.ModuleSystem.Templates;
using Hedra.EntitySystem;
using Hedra.Numerics;

namespace Hedra.AISystem.Behaviours
{
    public class AdaptiveAttackBehaviour : AttackBehaviour
    {
        private readonly AttackObject[] _attacks;
        private readonly Timer _cooldownTimer;

        public AdaptiveAttackBehaviour(IEntity Parent, AttackAnimationTemplate[] Templates) : base(Parent)
        {
            if (!(Parent.Model is QuadrupedModel))
                throw new ArgumentException("Adaptive attack behaviour can only be used with quadruped models.");
            _attacks = CreateAttacks(Templates);
            _cooldownTimer = new Timer(Parent.AttackCooldown)
            {
                AutoReset = false
            };
        }

        private bool HasTarget => Target != null;

        public override void Update()
        {
            HandleFollowing();
            if (HasTarget) UpdateTargeted();
            else UpdateAttackState(Span<int>.Empty, false);
        }

        private void UpdateTargeted()
        {
            var capacity = _attacks.Length;
            int[] rented = null;
            // Each invocation owns its selection, including reentrant updates.
            Span<int> available = capacity <= 64 ? stackalloc int[capacity] : (rented = ArrayPool<int>.Shared.Rent(capacity));
            try
            {
                var count = 0;
                for (var i = 0; i < capacity; i++)
                {
                    var attack = _attacks[i];
                    if (!attack.InCooldown && Parent.IsNear(Target, attack.Range)) available[count++] = i;
                }
                UpdateAttackState(available.Slice(0, count), true);
            }
            finally { if (rented != null) ArrayPool<int>.Shared.Return(rented); }
        }

        private void UpdateAttackState(Span<int> Available, bool HasAvailable)
        {
            if (!Parent.Model.IsAttacking && HasTarget && Parent.Distance(Target) > GetLowestRange(Available, HasAvailable))
                Follow.Update();
            else if (!Parent.Model.IsAttacking && HasTarget) Parent.LookAt(Target);
            if (CanAttack(Available, HasAvailable))
            {
                FollowTimer.Reset();
                var selected = SelectAttack(Available);
                if (selected != -1) DoAttack(selected);
            }
            UpdateCooldowns();
        }

        private float GetLowestRange(ReadOnlySpan<int> Attacks, bool HasAvailable)
        {
            if (!HasAvailable) throw new NullReferenceException();
            if (Attacks.Length == 0) return 24;
            var minimum = _attacks[Attacks[0]].Range;
            if (float.IsNaN(minimum)) return minimum;
            for (var i = 1; i < Attacks.Length; i++)
            {
                var range = _attacks[Attacks[i]].Range;
                if (float.IsNaN(range)) return range;
                if (range < minimum) minimum = range;
            }
            return minimum;
        }

        private bool CanAttack(ReadOnlySpan<int> Attacks, bool HasAvailable)
        {
            if (!HasTarget) return false;
            if (!HasAvailable) throw new ArgumentNullException("source");
            for (var i = 0; i < Attacks.Length; i++)
            {
                var attack = _attacks[Attacks[i]];
                if (!attack.InCooldown && Parent.IsNear(Target, attack.Range)) return _cooldownTimer.Ready;
            }
            return false;
        }

        private int SelectAttack(Span<int> AvailableAttacks)
        {
            var shuffleRng = Utils.Rng;
            var n = AvailableAttacks.Length;
            while (n > 1)
            {
                n--;
                var k = shuffleRng.Next(n + 1);
                var value = AvailableAttacks[k];
                AvailableAttacks[k] = AvailableAttacks[n];
                AvailableAttacks[n] = value;
            }
            var rng = Utils.Rng.NextFloat();
            for (var i = 0; i < AvailableAttacks.Length; ++i)
            {
                if (rng < _attacks[AvailableAttacks[i]].Chance) return AvailableAttacks[i];
                rng -= _attacks[AvailableAttacks[i]].Chance;
            }
            return -1;
        }

        private void DoAttack(int Index)
        {
            var asQuadruped = (QuadrupedModel)Parent.Model;
            asQuadruped.Attack(asQuadruped.AttackAnimations[Index], _attacks[Index].Range);
            _attacks[Index].ResetCooldown();
            _cooldownTimer.Reset();
        }

        private static AttackObject[] CreateAttacks(params AttackAnimationTemplate[] Templates)
        {
            var attacks = new AttackObject[Templates.Length];
            for (var i = 0; i < Templates.Length; ++i)
                attacks[i] = new AttackObject
                {
                    Chance = Templates[i].Chance,
                    MaxCooldown = Templates[i].Cooldown,
                    Range = Templates[i].Range
                };
            return attacks;
        }

        private void UpdateCooldowns()
        {
            _cooldownTimer.Tick();
            for (var i = 0; i < _attacks.Length; ++i) _attacks[i].Cooldown -= Time.Frametime;
        }

        private class AttackObject
        {
            public float Chance { get; set; }
            public float Range { get; set; }
            public float MaxCooldown { get; set; }
            public float Cooldown { get; set; }
            public bool InCooldown => Cooldown > 0;

            public void ResetCooldown()
            {
                Cooldown = MaxCooldown;
            }
        }
    }
}
