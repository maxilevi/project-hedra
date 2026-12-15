using System;
using Hedra.AISystem;
using Hedra.Engine.Player;
using Hedra.Engine.SkillSystem;
using Hedra.EntitySystem;

namespace Hedra.AnimationEvents
{
    public abstract class AnimationEvent : IDisposable
    {
        protected AnimationEvent(ISkilledAnimableEntity Parent)
        {
            this.Parent = Parent;
        }

        public ISkilledAnimableEntity Parent { get; set; }
        public bool Disposed { get; protected set; }

        public virtual void Dispose()
        {
            Disposed = true;
        }

        public virtual void Build()
        {
        }

        /* Area attacks hit the other side only: a wild mob's slam must not damage other wild mobs (gorillas were
         * killing boars, skeletons and each other around the player), and a player's companion must not damage
         * the player. */
        protected bool IsAreaTarget(IEntity Entity)
        {
            return Entity != Parent && !Entity.IsDead && IsPlayerSide(Entity) != IsPlayerSide(Parent);
        }

        private static bool IsPlayerSide(IEntity Entity, int Depth = 0)
        {
            if (Entity is IPlayer || Entity.IsFriendly) return true;
            var owner = Entity.SearchComponent<MinionAIComponent>()?.Owner;
            return owner != null && owner != Entity && Depth < 4 && IsPlayerSide(owner, Depth + 1);
        }
    }
}