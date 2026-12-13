using System;
using System.Reflection;
using BulletSharp;

namespace Hedra.Engine.Bullet
{
    internal sealed class BulletContactReader
    {
        private static readonly Bindings NativeBindings = Bindings.TryCreate();
        private readonly Dispatcher _dispatcher;
        private readonly IntPtr _native;

        internal BulletContactReader(Dispatcher Dispatcher)
        {
            _dispatcher = Dispatcher;
            if (NativeBindings != null) _native = (IntPtr)NativeBindings.NativeField.GetValue(Dispatcher);
        }

        internal bool IsDirect => NativeBindings != null;

        internal bool TryGetBodies(int Index, out CollisionObject Body0, out CollisionObject Body1)
        {
            if (NativeBindings == null) return ReadManaged(Index, out Body0, out Body1);
            // Use the exact bindings and managed-object resolver used by the
            // bundled wrapper. No native layout assumptions or borrowed buffers.
            var manifold = NativeBindings.Manifold(_native, Index);
            if (NativeBindings.Contacts(manifold) <= 0) { Body0 = Body1 = null; return false; }
            Body0 = NativeBindings.Managed(NativeBindings.Body0(manifold));
            Body1 = NativeBindings.Managed(NativeBindings.Body1(manifold));
            return true;
        }

        internal bool ReadManaged(int Index, out CollisionObject Body0, out CollisionObject Body1)
        {
            var manifold = _dispatcher.GetManifoldByIndexInternal(Index);
            if (manifold.NumContacts <= 0) { Body0 = Body1 = null; return false; }
            Body0 = manifold.Body0; Body1 = manifold.Body1;
            return true;
        }

        private sealed class Bindings
        {
            internal FieldInfo NativeField;
            internal Func<IntPtr, int, IntPtr> Manifold;
            internal Func<IntPtr, int> Contacts;
            internal Func<IntPtr, IntPtr> Body0, Body1;
            internal Func<IntPtr, CollisionObject> Managed;

            internal static Bindings TryCreate()
            {
                try
                {
                    var native = typeof(Dispatcher).Assembly.GetType("BulletSharp.UnsafeNativeMethods");
                    var field = typeof(Dispatcher).GetField("Native", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (native == null || field?.FieldType != typeof(IntPtr)) return null;
                    T Bind<T>(string Name) where T : Delegate =>
                        (T)native.GetMethod(Name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                            ?.CreateDelegate(typeof(T));
                    var result = new Bindings {
                        NativeField = field,
                        Manifold = Bind<Func<IntPtr, int, IntPtr>>("btDispatcher_getManifoldByIndexInternal"),
                        Contacts = Bind<Func<IntPtr, int>>("btPersistentManifold_getNumContacts"),
                        Body0 = Bind<Func<IntPtr, IntPtr>>("btPersistentManifold_getBody0"),
                        Body1 = Bind<Func<IntPtr, IntPtr>>("btPersistentManifold_getBody1"),
                        Managed = (Func<IntPtr, CollisionObject>)typeof(CollisionObject)
                            .GetMethod("GetManaged", BindingFlags.Static | BindingFlags.NonPublic)
                            ?.CreateDelegate(typeof(Func<IntPtr, CollisionObject>))
                    };
                    return result.Manifold != null && result.Contacts != null && result.Body0 != null &&
                           result.Body1 != null && result.Managed != null ? result : null;
                }
                catch (ArgumentException) { return null; }
                catch (AmbiguousMatchException) { return null; }
                catch (MemberAccessException) { return null; }
                catch (NotSupportedException) { return null; }
            }
        }
    }
}
