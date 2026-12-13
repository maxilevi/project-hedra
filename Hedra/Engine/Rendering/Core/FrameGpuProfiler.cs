using System;
using System.Collections.Generic;
using System.Diagnostics;
using Hedra.Engine.IO;
using Hedra.Game;
using Silk.NET.OpenGL;

namespace Hedra.Engine.Rendering.Core
{
    // Opt-in attribution only: sparse, asynchronous queries never wait for the GPU.
    internal static class FrameGpuProfiler
    {
        private static readonly bool Enabled = Environment.GetEnvironmentVariable("HEDRA_GPU_PROFILE") == "1";
        private static readonly Queue<(uint Query, string Label)> Pending = new();
        private static readonly Stack<uint> Available = new();
        private static readonly Dictionary<string, List<double>> Samples = new();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static GL _gl;
        private static uint _query;
        private static string _label;
        private static int _frame;
        private static bool _sampling;

        public static void BeginFrame()
        {
            if (!Enabled || Renderer.Provider is not GLProvider provider) return;
            _gl = provider.NativeApi;
            Drain();
            _sampling = ++_frame % 30 == 0 && Pending.Count < 128;
            Mark("screen-clear");
        }

        public static void BeginUpdate()
        {
            if (!Enabled || Renderer.Provider is not GLProvider provider) return;
            _gl = provider.NativeApi;
            Drain();
            _sampling = (_frame + 1) % 30 == 0 && Pending.Count < 128;
            Mark("update-gpu-work");
        }

        public static void EndUpdate()
        {
            if (!Enabled || _gl == null) return;
            EndSegment(); _sampling = false;
            Drain();
        }

        public static void Mark(string Label)
        {
            if (!Enabled || !_sampling) return;
            EndSegment();
            _query = Available.Count == 0 ? _gl.GenQuery() : Available.Pop();
            _label = Label;
            _gl.BeginQuery(QueryTarget.TimeElapsed, _query);
        }

        private static void EndSegment()
        {
            if (_query == 0) return;
            _gl.EndQuery(QueryTarget.TimeElapsed);
            Pending.Enqueue((_query, _label));
            _query = 0;
        }

        public static void EndFrame()
        {
            if (!Enabled || _gl == null) return;
            EndSegment(); _sampling = false;
            Drain();
            if (Clock.Elapsed.TotalSeconds < 5) return;
            foreach (var pair in Samples)
            {
                if (pair.Value.Count == 0) continue;
                pair.Value.Sort();
                Log.WriteLine($"GPU_STAGE name={pair.Key} median_ms={pair.Value[pair.Value.Count / 2]:F4} samples={pair.Value.Count} render={GameSettings.RenderWidth}x{GameSettings.RenderHeight} surface={GameSettings.SurfaceWidth}x{GameSettings.SurfaceHeight} paused={GameSettings.Paused}");
                pair.Value.Clear();
            }
            Clock.Restart();
        }

        private static void Drain()
        {
            while (Pending.Count != 0)
            {
                var next = Pending.Peek();
                _gl.GetQueryObject(next.Query, QueryObjectParameterName.QueryResultAvailable, out uint ready);
                if (ready == 0) break;
                _gl.GetQueryObject(next.Query, QueryObjectParameterName.QueryResult, out ulong ns);
                Pending.Dequeue(); Available.Push(next.Query);
                if (!Samples.TryGetValue(next.Label, out var values)) Samples.Add(next.Label, values = new List<double>());
                if (values.Count < 1024) values.Add(ns / 1_000_000.0);
            }
        }

        public static void Dispose()
        {
            if (!Enabled || _gl == null) return;
            EndSegment(); _sampling = false;
            foreach (var next in Pending) _gl.DeleteQuery(next.Query);
            foreach (var query in Available) _gl.DeleteQuery(query);
            Pending.Clear(); Available.Clear(); Samples.Clear();
            _gl = null;
        }
    }
}
