using System;
using System.Numerics;

namespace Hedra.Engine.Rendering.Core
{
    // Optional capability: existing/custom providers retain scalar uploads.
    public interface IMatrixArrayGLProvider
    {
        void UniformMatrix4x4Array(int Location, bool Transpose, ReadOnlySpan<Matrix4x4> Uniform);
    }
}
