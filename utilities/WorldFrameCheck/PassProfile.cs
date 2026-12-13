using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Hedra.Engine.Rendering.Effects;
using Hedra.Game;
using Silk.NET.OpenGL;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private static void ProfilePasses(GL Gl, MainFBO Frame, string Validation, uint Screen,
            RedirectingGl Forwarding, Action Draw)
        {
            GameSettings.SSAO = true;
            GameSettings.Bloom = GameSettings.FXAA = false;
            for (var i = 0; i < 8; i++) Draw();
            var expected = Read(Gl, Screen);
            var commands = Forwarding.CaptureCommands(Draw);
            var labels = new Dictionary<int, string> {
                [Frame.Ssao.DepthPassShader.ShaderId] = "SSAO depth copy",
                [Frame.Ssao.FirstPassShader.ShaderId] = "SSAO kernel",
                [Frame.Ssao.PerspectivePassShader.ShaderId] = "SSAO perspective kernel",
                [Frame.Ssao.SecondPassShader.ShaderId] = "SSAO filter and composition",
                [MainFBO.DefaultShader.ShaderId] = "Color copy",
            };
            var pieces = new List<(Action State, Action Draw, uint Query, int Program, string Method)>();
            var pending = new List<(MethodInfo Method, object[] Args)>();
            int program = 0;
            foreach (var command in commands)
            {
                if (command.Method.Name == "UseProgram") program = Convert.ToInt32(command.Args[0]);
                var draw = command.Method.Name.StartsWith("DrawArrays", StringComparison.Ordinal) ||
                    command.Method.Name.StartsWith("DrawElements", StringComparison.Ordinal) || command.Method.Name == "MultiDrawElements";
                if (!draw) { pending.Add(command); continue; }
                pieces.Add((Forwarding.Replay(pending), Forwarding.Replay(new[] { command }), Gl.GenQuery(), program, command.Method.Name));
                pending.Clear();
            }
            var tail = Forwarding.Replay(pending);
            var times = pieces.Select(_ => new double[21]).ToArray();
            for (var sample = -8; sample < 21; sample++)
            {
                foreach (var piece in pieces)
                {
                    piece.State(); Gl.BeginQuery(QueryTarget.TimeElapsed, piece.Query);
                    piece.Draw(); Gl.EndQuery(QueryTarget.TimeElapsed);
                }
                tail(); Gl.Finish();
                for (var i = 0; i < pieces.Count; i++)
                {
                    Gl.GetQueryObject(pieces[i].Query, QueryObjectParameterName.QueryResult, out ulong ns);
                    if (sample >= 0) times[i][sample] = ns / 1_000_000.0;
                }
            }
            Require(expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Per-pass profiling changed the image");
            Require(Gl.GetError() == GLEnum.NoError, "Per-pass profiling produced a GL error");
            var reports = pieces.Select((piece, i) => {
                Array.Sort(times[i]);
                return new { label = labels.TryGetValue(piece.Program, out var label) ? label : "Scene program " + piece.Program,
                    piece.Program, piece.Method, gpuMs = times[i][10] };
            }).ToArray();
            foreach (var report in reports) Console.WriteLine("WORLD_PASS " + JsonSerializer.Serialize(report));
            File.WriteAllText(Path.Combine(Validation, "world-pass-profile.json"), JsonSerializer.Serialize(new {
                width = Width, height = Height, runtime = Environment.Version.ToString(), samples = 21,
                identicalImageFloats = true, reports,
                scope = "Windowless fixed dry terrain/pine scene, SSAO enabled. Query per draw can change driver scheduling; use for cost attribution, not gameplay FPS or whole-frame timing. State submission is outside each draw query."
            }, new JsonSerializerOptions { WriteIndented = true }));
            foreach (var piece in pieces) Gl.DeleteQuery(piece.Query);
            Console.WriteLine("WORLD_PASS_PROFILE_PASS draws=" + pieces.Count);
        }
    }
}
