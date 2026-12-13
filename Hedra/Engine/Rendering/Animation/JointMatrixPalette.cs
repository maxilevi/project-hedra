using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace Hedra.Engine.Rendering.Animation
{
    // Owned by one model. Traverse the live hierarchy on every update, retaining
    // only queue capacity between frames, never joints removed from the rig.
    internal sealed class JointMatrixPalette
    {
        private Queue<Joint> _queue = new Queue<Joint>();

        internal void Update(Joint Root, Matrix4x4[] Matrices, Matrix4x4 ScaleAndRotation,
            Matrix4x4 TransformationAndPosition)
        {
            // Keep traversal scratch private to this call even if attachment
            // queries and model updates overlap. Retain at most one spare queue.
            var queue = Interlocked.Exchange(ref _queue, null) ?? new Queue<Joint>();
            try
            {
                queue.Enqueue(Root);
                while (queue.Count != 0)
                {
                    var current = queue.Dequeue();
                    var transform = current.AnimatedTransform == new Matrix4x4()
                        ? Matrix4x4.Identity
                        : current.AnimatedTransform;
                    if (current.Index != -1)
                        Matrices[current.Index] = transform * ScaleAndRotation * current.TransformationMatrix *
                                                  TransformationAndPosition;
                    for (var i = 0; i < current.Children.Count; i++) queue.Enqueue(current.Children[i]);
                }
            }
            finally
            {
                // Malformed rigs can throw after siblings have been enqueued.
                // A later update must start empty, just like a fresh local queue.
                queue.Clear();
                Interlocked.CompareExchange(ref _queue, queue, null);
            }
        }
    }
}
