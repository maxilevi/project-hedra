using System;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace Hedra.Engine.Management
{
    public class DistributedExecuter
    {
        public const int ExecutionsPerFrame = 8;
        // Jobs are GPU uploads on the render thread: stop starting new ones once
        // a frame has spent this long, so a burst of chunks cannot stall a frame.
        private static readonly long FrameBudgetTicks = Stopwatch.Frequency * 4 / 1000;
        private static readonly ConcurrentQueue<Action> _jobs;

        static DistributedExecuter()
        {
            _jobs = new ConcurrentQueue<Action>();
        }

        public static void Update()
        {
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < ExecutionsPerFrame; i++)
            {
                if (_jobs.IsEmpty) return;
                if (i > 0 && Stopwatch.GetTimestamp() - start > FrameBudgetTicks) return;
                var result = _jobs.TryDequeue(out var job);
                if (result)
                    job.Invoke();
            }
        }

        public static int Pending => _jobs.Count;

        public static void Execute(Action Job)
        {
            _jobs.Enqueue(Job);
        }
    }
}