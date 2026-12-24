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

        // Whole-frame GPU time: one query around every frame's rendering. Stage queries
        // split the GPU's work, so this mode only runs when they are off.
        private static readonly bool FrameEnabled = !Enabled && Environment.GetEnvironmentVariable("HEDRA_GPU_FRAME") == "1";
        private static readonly Queue<uint> FramePending = new();
        private static readonly Stack<uint> FrameAvailable = new();
        private static readonly List<double> FrameSamples = new();
        private static uint _frameQuery;

        // CPU time between stage marks, for the same labels.
        private static readonly bool CpuEnabled = Environment.GetEnvironmentVariable("HEDRA_CPU_PROFILE") == "1";
        private static readonly Dictionary<string, long> CpuTicks = new();
        private static readonly Stopwatch CpuClock = Stopwatch.StartNew();
        private static string _cpuLabel;
        private static long _cpuStart;
        private static int _cpuFrames;

        private static void CpuMark(string Label)
        {
            var now = Stopwatch.GetTimestamp();
            if (_cpuLabel != null)
            {
                CpuTicks.TryGetValue(_cpuLabel, out var ticks);
                CpuTicks[_cpuLabel] = ticks + now - _cpuStart;
            }
            _cpuLabel = Label;
            _cpuStart = now;
        }

        private static void CpuEndFrame()
        {
            CpuMark(null);
            _cpuFrames++;
            if (CpuClock.Elapsed.TotalSeconds < 5) return;
            var parts = new List<string>();
            foreach (var pair in CpuTicks)
                parts.Add($"{pair.Key}={pair.Value * 1000.0 / Stopwatch.Frequency / _cpuFrames:F3}");
            Log.WriteLine($"CPU_STAGE frames={_cpuFrames} paused={GameSettings.Paused} {string.Join(" ", parts)}");
            CpuTicks.Clear();
            _cpuFrames = 0;
            CpuClock.Restart();
        }

        public static void BeginFrame()
        {
            if (CpuEnabled) CpuMark("frame-start");
            if (FrameEnabled && Renderer.Provider is GLProvider frameProvider)
            {
                _gl = frameProvider.NativeApi;
                DrainFrames();
                _frameQuery = FrameAvailable.Count == 0 ? _gl.GenQuery() : FrameAvailable.Pop();
                _gl.BeginQuery(QueryTarget.TimeElapsed, _frameQuery);
                return;
            }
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
            if (CpuEnabled) CpuMark(null);
            if (!Enabled || _gl == null) return;
            EndSegment(); _sampling = false;
            Drain();
        }

        public static void Mark(string Label)
        {
            if (CpuEnabled) CpuMark(Label);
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

        private static void DrainFrames()
        {
            while (FramePending.Count != 0)
            {
                var next = FramePending.Peek();
                _gl.GetQueryObject(next, QueryObjectParameterName.QueryResultAvailable, out uint ready);
                if (ready == 0) break;
                _gl.GetQueryObject(next, QueryObjectParameterName.QueryResult, out ulong ns);
                FramePending.Dequeue(); FrameAvailable.Push(next);
                FrameSamples.Add(ns / 1_000_000.0);
            }
        }

        public static void EndFrame()
        {
            if (CpuEnabled) CpuEndFrame();
            if (FrameEnabled && _frameQuery != 0)
            {
                _gl.EndQuery(QueryTarget.TimeElapsed);
                FramePending.Enqueue(_frameQuery);
                _frameQuery = 0;
                if (Clock.Elapsed.TotalSeconds < 5 || FrameSamples.Count == 0) return;
                FrameSamples.Sort();
                Log.WriteLine($"GPU_FRAME median_ms={FrameSamples[FrameSamples.Count / 2]:F3} p90_ms={FrameSamples[FrameSamples.Count * 9 / 10]:F3} samples={FrameSamples.Count} paused={GameSettings.Paused}");
                FrameSamples.Clear();
                Clock.Restart();
                return;
            }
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
