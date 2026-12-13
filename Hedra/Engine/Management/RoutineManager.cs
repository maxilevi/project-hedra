using System;
using System.Collections;
using System.Collections.Generic;
using Hedra.Core;

namespace Hedra.Engine.Management
{
    public static class RoutineManager
    {
        private static readonly List<IEnumerator> Routines;
        private static readonly List<IEnumerator> RoutinesToAdd;
        private static readonly List<int> Completed;
        private static readonly object Lock;
        private static readonly object ToAddLock;

        static RoutineManager()
        {
            Routines = new List<IEnumerator>();
            RoutinesToAdd = new List<IEnumerator>();
            Completed = new List<int>();
            ToAddLock = new object();
            Lock = new object();
        }

        public static int Count
        {
            get
            {
                lock (Lock)
                {
                    RemoveCompleted();
                    return RoutinesToAdd.Count + Routines.Count;
                }
            }
        }

        public static void StartRoutine(Func<IEnumerator> Func)
        {
            lock (ToAddLock)
            {
                RoutinesToAdd.Add(Func());
            }
        }

        public static void StartRoutine(Func<object[], IEnumerator> Func, params object[] Param)
        {
            lock (ToAddLock)
            {
                RoutinesToAdd.Add(Func(Param));
            }
        }

        public static void Update()
        {
            lock (Lock)
            {
                // Reentrant updates must observe the same list as immediate
                // removal. Unprocessed indices precede every pending hole.
                RemoveCompleted();
                lock (ToAddLock)
                {
                    for (var i = 0; i < RoutinesToAdd.Count; ++i) Routines.Add(RoutinesToAdd[i]);
                    RoutinesToAdd.Clear();
                }

                try
                {
                    for (var i = Routines.Count - 1; i > -1; i--)
                    {
                        var start = Generation.GenerationMetrics.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                        var passed = Routines[i].MoveNext();
                        if (start != 0)
                        {
                            var ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                            if (ms > 100) IO.Log.WriteLine($"GEN_ROUTINE name={Routines[i].GetType().FullName} elapsed_ms={ms:F2}");
                        }
                        if (!passed)
                        {
                            // A callback can clear/reenter the scheduler. Retain
                            // RemoveAt's index validation for that case.
                            if ((uint)i >= (uint)Routines.Count || i == Routines.Count - 1) Routines.RemoveAt(i);
                            else
                            {
                                Routines[i] = null;
                                Completed.Add(i);
                            }
                        }
                    }
                }
                finally { RemoveCompleted(); }
            }
        }

        private static void RemoveCompleted()
        {
            if (Completed.Count == 0) return;
            // Reverse traversal records descending indices. Copy surviving
            // suffix entries once, retaining their original execution order.
            var hole = Completed.Count - 1;
            var write = Completed[hole];
            if (Completed[0] - write + 1 == Completed.Count)
            {
                Routines.RemoveRange(write, Completed.Count);
            }
            else
            {
                for (var read = write; read < Routines.Count; read++)
                {
                    if (hole >= 0 && read == Completed[hole]) hole--;
                    else Routines[write++] = Routines[read];
                }
                Routines.RemoveRange(write, Routines.Count - write);
            }
            Completed.Clear();
        }

        public static IEnumerator WaitForSeconds(float Seconds)
        {
            var passedTime = 0f;
            while (passedTime < Seconds)
            {
                passedTime += Time.DeltaTime;
                yield return null;
            }
        }

        public static void Clear()
        {
            lock (Lock)
            {
                Routines.Clear();
                Completed.Clear();
            }

            lock (ToAddLock)
            {
                RoutinesToAdd.Clear();
            }
        }
    }
}
