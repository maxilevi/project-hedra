// Frozen frustum oracle before local GJK state optimization.
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Frustum;
using System.Collections.Generic;
using System.Numerics;

namespace HedraTests.Rendering
{
    public class LegacySimplex
    {
        private static readonly List<LegacySimplex> _cache = new List<LegacySimplex>();

        public LegacySimplexVertex A = new LegacySimplexVertex();
        public LegacySimplexVertex B = new LegacySimplexVertex();
        public LegacySimplexVertex C = new LegacySimplexVertex();
        public LegacySimplexVertex D = new LegacySimplexVertex();
        public LegacySimplexType Type;


        public bool Locked { get; private set; }


        public static LegacySimplex Cache
        {
            get
            {
                lock (_cache)
                {
                    for (var i = _cache.Count - 1; i > -1; i--)
                        if (!_cache[i].Locked)
                            return _cache[i];
                }

                var New = new LegacySimplex();
                lock (_cache)
                {
                    _cache.Add(New);
                }

                return New;
            }
        }

        public void Lock()
        {
            Locked = true;
        }

        public void Unlock()
        {
            Locked = false;
        }
    }

    public enum LegacySimplexType
    {
        Point,
        Edge,
        Face,
        Tetrahedron,
        MaxCount
    }

    public struct LegacySimplexVertex
    {
        public Vector3 SupportA;
        public Vector3 SupportB;
        public Vector3 SupportPoint;
    }
}