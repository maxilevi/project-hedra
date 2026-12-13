using System;
using System.Collections.Generic;
using System.Reflection;
using BulletSharp;
using Hedra.Engine.Bullet;
using Hedra.Framework;
namespace HedraTests.PhysicsSystem
{
    // Frozen immediate pre-scan loop; routing calls use the same production router.
    internal sealed class PreviousRoutedContactEvents
    {
        public CollisionDispatcher Dispatcher;
        public OnContactEvent OnCollision, OnSeparation;
        private HashSet<Pair<CollisionObject, CollisionObject>> _currentPairs = new();
        private HashSet<Pair<CollisionObject, CollisionObject>> _pairsLastUpdate = new();
        private static class ContactEventRouter
        {
            private static readonly Action<OnContactEvent, CollisionObject, CollisionObject> Dispatch =
                (Action<OnContactEvent, CollisionObject, CollisionObject>)typeof(BulletPhysics).Assembly
                    .GetType("Hedra.Engine.Bullet.ContactEventRouter", true).GetMethod("Invoke",
                        BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(
                            typeof(Action<OnContactEvent, CollisionObject, CollisionObject>));
            internal static void Invoke(OnContactEvent Handlers, CollisionObject A, CollisionObject B) => Dispatch(Handlers, A, B);
        }
        public void Scan()
        {
            _currentPairs.Clear();
            for (var i = 0; i < Dispatcher.NumManifolds; ++i)
            {
                var manifold = Dispatcher.GetManifoldByIndexInternal(i);
                if (manifold.NumContacts <= 0) continue;

                var pair = new Pair<CollisionObject, CollisionObject>(manifold.Body0, manifold.Body1);
                _currentPairs.Add(pair);
                if (!_pairsLastUpdate.Contains(pair)) ContactEventRouter.Invoke(OnCollision, pair.One, pair.Two);
            }

            foreach (var pair in _pairsLastUpdate)
                if (!_currentPairs.Contains(pair))
                    ContactEventRouter.Invoke(OnSeparation, pair.One, pair.Two);

            /* Switch the references to avoid copying data */
            var temp = _pairsLastUpdate;
            _pairsLastUpdate = _currentPairs;
            _currentPairs = temp;
        }

    }
}
