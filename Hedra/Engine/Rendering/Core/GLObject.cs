using System;
using System.Collections.Generic;
using System.Linq;
using Hedra.Engine.Management;

namespace Hedra.Engine.Rendering.Core
{
    public abstract class GLObject<T> : IDisposable, IdentifiableObject where T : class, IdentifiableObject
    {
        private static readonly Dictionary<uint, T> Indexed;
        private static readonly List<T> Elements;
        private static readonly object SyncRoot;
        private bool _disposed;

        static GLObject()
        {
            Elements = new List<T>();
            Indexed = new Dictionary<uint, T>();
            SyncRoot = new object();
        }

        protected GLObject()
        {
            lock (SyncRoot)
            {
                Elements.Add(this as T);
            }
        }

        public static int Alive
        {
            get
            {
                lock (SyncRoot)
                {
                    return Elements.Count;
                }
            }
        }

        public abstract uint Id { get; }

        public virtual void Dispose()
        {
            _disposed = true;
            lock (SyncRoot)
            {
                Elements.Remove(this as T);
                Indexed.Remove(Id);
            }
        }

        public static T GetById(uint Id)
        {
            if (Id == 0) return null;
            lock (SyncRoot)
            {
                if (!Indexed.ContainsKey(Id))
                    Indexed.Add(Id, Elements.First(O => O.Id == Id));
                //Elements.Remove(Indexed[Id]);
                return Indexed[Id];
            }
        }

        ~GLObject()
        {
            if (_disposed) return;
            // Finalizers run on the GC thread where there is no GL context, and the
            // overridden Dispose methods (FBO, UBO, VAO, VBO) issue GL calls and touch
            // render-thread state. Hand the object back to the render thread instead.
            var window = Program.GameWindow;
            if (window == null || window.IsExiting) return;
            Executer.ExecuteOnMainThread(Dispose);
        }
    }
}