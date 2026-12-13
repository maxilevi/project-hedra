using System.Collections.Generic;
using System.Linq;

namespace Hedra.Engine.EnvironmentSystem
{
    // Keep shutdown independent of SkyManager's initializer: a menu-only session
    // must not create sky assets after the asset provider has been disposed.
    internal static class SkyResources
    {
        private static readonly HashSet<Sky> Active = new HashSet<Sky>();
        internal static void Register(Sky Sky) => Active.Add(Sky);
        internal static void Unregister(Sky Sky) => Active.Remove(Sky);
        internal static void Dispose()
        {
            foreach (var sky in Active.ToArray()) sky.Dispose();
        }
    }
}
