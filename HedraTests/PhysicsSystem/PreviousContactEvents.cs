using System.Collections.Generic;
using BulletSharp;
using Hedra.Engine.Bullet;
using Hedra.Framework;
namespace HedraTests.PhysicsSystem
{
    // Frozen immediate pre-routing collision event loop.
    internal sealed class PreviousContactEvents
    {
        public CollisionDispatcher Dispatcher;
        public OnContactEvent OnCollision, OnSeparation;
        private HashSet<Pair<CollisionObject, CollisionObject>> _currentPairs = new();
        private HashSet<Pair<CollisionObject, CollisionObject>> _pairsLastUpdate = new();
        public void Clear() { _currentPairs.Clear(); _pairsLastUpdate.Clear(); }
        public void Scan()
        {
            _currentPairs.Clear();
            for (var i = 0; i < Dispatcher.NumManifolds; ++i)
            {
                var manifold = Dispatcher.GetManifoldByIndexInternal(i);
                if (manifold.NumContacts <= 0) continue;

                var pair = new Pair<CollisionObject, CollisionObject>(manifold.Body0, manifold.Body1);
                _currentPairs.Add(pair);
                if (!_pairsLastUpdate.Contains(pair)) OnCollision?.Invoke(pair.One, pair.Two);
            }

            foreach (var pair in _pairsLastUpdate)
                if (!_currentPairs.Contains(pair))
                    OnSeparation?.Invoke(pair.One, pair.Two);

            /* Switch the references to avoid copying data */
            var temp = _pairsLastUpdate;
            _pairsLastUpdate = _currentPairs;
            _currentPairs = temp;
        }

    }
}
