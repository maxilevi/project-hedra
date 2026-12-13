using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BulletSharp;

namespace Hedra.Engine.Bullet
{
    internal static class ContactEventRouter
    {
        // Weak keys let removed multicast delegates and their actors be collected.
        private static readonly ConditionalWeakTable<OnContactEvent, Routes> Cache = new();

        internal static void Invoke(OnContactEvent Handlers, CollisionObject Body0, CollisionObject Body1)
        {
            if (Handlers == null) return;
            var routes = Cache.GetValue(Handlers, static handlers => new Routes(handlers));
            if (routes.Sensors.Count == 0)
            {
                Handlers(Body0, Body1);
                return;
            }
            var a = routes.Head(Body0);
            var b = ReferenceEquals(Body0, Body1) ? int.MaxValue : routes.Head(Body1);
            var g = routes.GlobalHead;
            // Each chain follows original invocation-list indices. Merge only
            // the general callbacks and the two sensors involved in this contact.
            while (g != int.MaxValue || a != int.MaxValue || b != int.MaxValue)
            {
                var next = Math.Min(g, Math.Min(a, b));
                var entry = routes.Entries[next];
                if (next == g) g = entry.Next;
                else if (next == a) a = entry.Next;
                else b = entry.Next;
                entry.Handler(Body0, Body1);
            }
        }

        private readonly struct Entry
        {
            internal readonly int Next;
            internal readonly OnContactEvent Handler;
            internal Entry(int Next, OnContactEvent Handler) { this.Next = Next; this.Handler = Handler; }
        }

        private sealed class Routes
        {
            internal readonly Entry[] Entries;
            internal readonly Dictionary<CollisionObject, int> Sensors;
            internal readonly int GlobalHead;

            internal int Head(CollisionObject Body) =>
                Body != null && Sensors.TryGetValue(Body, out var head) ? head : int.MaxValue;

            internal Routes(OnContactEvent Handlers)
            {
                var callbacks = Handlers.GetInvocationList();
                Entries = new Entry[callbacks.Length];
                Sensors = new Dictionary<CollisionObject, int>(callbacks.Length, ReferenceEqualityComparer.Instance);
                var globalHead = int.MaxValue;
                for (var i = callbacks.Length - 1; i >= 0; i--)
                {
                    var handler = (OnContactEvent)callbacks[i];
                    var sensor = (handler.Target as PhysicsComponent)?.SensorForContactHandler(handler);
                    if (sensor == null)
                    {
                        Entries[i] = new Entry(globalHead, handler);
                        globalHead = i;
                    }
                    else
                    {
                        Entries[i] = new Entry(Head(sensor), handler);
                        Sensors[sensor] = i;
                    }
                }
                GlobalHead = globalHead;
            }
        }
    }
}
