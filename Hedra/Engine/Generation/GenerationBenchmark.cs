using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Linq;
using System.Threading;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.IO;
using Hedra.Engine.Management;
using Hedra.Engine.EntitySystem;
using Hedra.EntitySystem;
using Hedra.Engine.Player;
using Hedra.Game;

namespace Hedra.Engine.Generation
{
    // Opt-in real gameplay benchmark. Loads a save without ever writing it back.
    // The camera/player stay in place; normal generation, collisions and GPU uploads run.
    public static class GenerationBenchmark
    {
        private static readonly string CharacterPath = Environment.GetEnvironmentVariable("HEDRA_GENERATION_BENCHMARK");
        private static readonly Stopwatch Clock = new();
        private static readonly Stopwatch HoldClock = new();
        private static readonly int HoldSeconds = int.TryParse(Environment.GetEnvironmentVariable("HEDRA_GENERATION_HOLD_SECONDS"), out var seconds)
            ? Math.Max(0, seconds) : 0;
        // Optional folder for one frame capture during the hold, to check rendering changes visually.
        private static readonly string ScreenshotFolder = Environment.GetEnvironmentVariable("HEDRA_BENCHMARK_SCREENSHOT");
        private static bool _screenshotTaken;
        private static readonly List<Vector2> Targets = new();
        private static Vector3 _position;
        private static double _lastReport;
        private static double _lastTimeline;
        private static readonly bool Timeline = Environment.GetEnvironmentVariable("HEDRA_GEN_TIMELINE") == "1";
        private static bool _started;
        private static bool _finished;
        private static bool _spawnReported;
        private static TimeSpan _cpuStart;
        private static long _busyStart;
        public static bool Enabled => !string.IsNullOrEmpty(CharacterPath);
        /* HEDRA_PHYSICS_MOBS=N spawns N hostile mobs around the player once the area is ready and times the
         * frames that follow; the player is kept alive so the mobs keep chasing and fighting. */
        private static readonly int PhysicsMobs =
            int.TryParse(Environment.GetEnvironmentVariable("HEDRA_PHYSICS_MOBS"), out var mobs) ? mobs : 0;
        private static int _physicsFrames;
        private static bool _physicsReported;

        public static void Update()
        {
            if (!Enabled) return;
            if (_finished)
            {
                if (!_screenshotTaken && !string.IsNullOrEmpty(ScreenshotFolder) && HoldClock.Elapsed.TotalSeconds >= Math.Min(10, HoldSeconds / 2.0))
                {
                    _screenshotTaken = true;
                    System.IO.Directory.CreateDirectory(ScreenshotFolder);
                    Log.WriteLine($"GEN_SCREENSHOT file={Recorder.SaveScreenshot(ScreenshotFolder.TrimEnd('/') + "/")}");
                }
                if (PhysicsMobs > 0) UpdatePhysicsLoad();
                if (AimBenchmark.Enabled) AimBenchmark.Update();
                if (LooksBenchmark.Enabled) LooksBenchmark.Update();
                if (GameSettings.FarViewDistance > 0 && HoldClock.Elapsed.TotalSeconds - _lastFarLog >= 2)
                {
                    _lastFarLog = HoldClock.Elapsed.TotalSeconds;
                    Log.WriteLine($"FAR_TERRAIN t={HoldClock.Elapsed.TotalSeconds:F0} tiles={Rendering.FarTerrain.TileCount} trees={Rendering.FarTerrain.TreeCount} landmarks={Rendering.FarTerrain.LandmarkCount} radius={Rendering.FarTerrain.Radius:F0} inner={Rendering.FarTerrain.InnerRadius:F0}");
                }
                if (HoldClock.Elapsed.TotalSeconds >= HoldSeconds) Engine.Program.GameWindow.Close();
                return;
            }
            if (!_started)
            {
                _started = true;
                GenerationMetrics.Report(Line => Log.WriteLine($"STARTUP {Line}"));
                GenerationMetrics.Reset();
                LogMemory("GEN_MEMORY_START");
                Clock.Start();
                _cpuStart = ProcessCpuTime();
                _busyStart = Interlocked.Read(ref Worker.BusyTicks);
                /* HEDRA_GENERATION_RADIUS overrides the view distance for this run without touching settings. */
                if (int.TryParse(Environment.GetEnvironmentVariable("HEDRA_GENERATION_RADIUS"), out var radiusOverride))
                    GameSettings.ChunkLoaderRadius = Math.Clamp(radiusOverride, GeneralSettings.MinLoadingRadius,
                        GeneralSettings.MaxLoadingRadius);
                if (int.TryParse(Environment.GetEnvironmentVariable("HEDRA_FAR_VIEW_DISTANCE"), out var farOverride))
                    GameSettings.FarViewDistance = farOverride;
                GameManager.LoadCharacter(DataManager.LoadPlayer(CharacterPath));
                _position = LocalPlayer.Instance.Position;
                /* HEDRA_BENCHMARK_LIFT raises the frozen character, for screenshots over the terrain. */
                if (float.TryParse(Environment.GetEnvironmentVariable("HEDRA_BENCHMARK_LIFT"), out var lift))
                    _position += Vector3.UnitY * lift;
                /* HEDRA_BENCHMARK_MOVE="x,z" moves it by that many units, to look at another place. */
                var move = Environment.GetEnvironmentVariable("HEDRA_BENCHMARK_MOVE")?.Split(',');
                if (move?.Length == 2 && float.TryParse(move[0], out var moveX) && float.TryParse(move[1], out var moveZ))
                {
                    _position += new Vector3(moveX, 0, moveZ);
                    /* Over the ground there, not the ground at the save. */
                    _position.Y += World.GetRegion(_position).Generation.GetMaxHeight(_position.X, _position.Z) * Chunk.BlockSize -
                                   LocalPlayer.Instance.Position.Y;
                }
                var center = World.ToChunkSpace(_position);
                // Leave a two-chunk dependency border inside the unchanged loader radius.
                var radius = Math.Max(1, GameSettings.ChunkLoaderRadius / 2 - 2);
                for (var x = -radius; x <= radius; ++x)
                for (var z = -radius; z <= radius; ++z)
                    if (x * x + z * z <= radius * radius)
                        Targets.Add(center + new Vector2(x, z) * Chunk.Width);
                Log.WriteLine($"GEN_STARTUP process_ms={(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0}");
                Log.WriteLine($"GEN_START seed={World.Seed} center={center} radius={GameSettings.ChunkLoaderRadius} targets={Targets.Count} processors={Environment.ProcessorCount}");
            }

            var player = LocalPlayer.Instance;
            player.Position = _position;
            player.Physics.UsePhysics = false;
            /* HEDRA_BENCHMARK_PITCH tilts the camera, for screenshots of the landscape ahead. */
            if (float.TryParse(Environment.GetEnvironmentVariable("HEDRA_BENCHMARK_PITCH"), out var pitch))
            {
                player.View.Pitch = pitch;
                player.View.TargetPitch = pitch;
            }
            player.Physics.ResetVelocity();
            var ready = 0;
            var generated = 0;
            foreach (var target in Targets)
            {
                var chunk = World.GetChunkByOffset(target);
                if (chunk?.IsGenerated == true) ++generated;
                if (IsReady(chunk)) ++ready;
            }

            if (!_spawnReported)
            {
                var center = World.ToChunkSpace(_position);
                var spawnReady = true;
                for (var x = -1; x <= 1; ++x)
                for (var z = -1; z <= 1; ++z)
                    spawnReady &= IsReady(World.GetChunkByOffset(center + new Vector2(x, z) * Chunk.Width));
                if (spawnReady)
                {
                    _spawnReported = true;
                    Log.WriteLine($"GEN_SPAWN elapsed_ms={Clock.Elapsed.TotalMilliseconds:F2} chunks=9");
                }
            }

            if (Timeline && Clock.Elapsed.TotalSeconds - _lastTimeline >= 0.25)
            {
                _lastTimeline = Clock.Elapsed.TotalSeconds;
                Log.WriteLine($"GEN_TIMELINE ms={Clock.Elapsed.TotalMilliseconds:F0} generated={generated} uploaded={ready} blocks_queued={World.Builder.BlockQueueCount} meshes_queued={World.Builder.MeshQueueCount} structures_queued={World.Builder.StructureQueueCount} uploads_queued={DistributedExecuter.Pending} cpu_ms={ProcessCpuTime().TotalMilliseconds:F0}");
            }

            if (Clock.Elapsed.TotalSeconds - _lastReport >= 5)
            {
                _lastReport = Clock.Elapsed.TotalSeconds;
                Log.WriteLine($"GEN_PROGRESS elapsed_ms={Clock.Elapsed.TotalMilliseconds:F2} generated={generated} uploaded={ready} targets={Targets.Count} blocks_queued={World.Builder.BlockQueueCount} meshes_queued={World.Builder.MeshQueueCount} uploads_queued={DistributedExecuter.Pending}");
                LogMemory("GEN_MEMORY");
            }

            var structuresReady = World.Builder.PendingStructureBuilds == 0 &&
                World.StructureHandler.StructureItems.All(s => s.Built || s.Disposed);
            if ((ready == Targets.Count && structuresReady) || Clock.Elapsed.TotalSeconds >= 300)
            {
                _finished = true;
                Clock.Stop();
                Log.WriteLine($"GEN_BUFFERS static={Rendering.WorldRenderer.StaticBuffer.Usage} instance={Rendering.WorldRenderer.InstanceBuffer.Usage} water={Rendering.WorldRenderer.WaterBuffer.Usage}");
                Log.WriteLine($"GEN_RESULT status={(ready == Targets.Count && structuresReady ? "complete" : "timeout")} elapsed_ms={Clock.Elapsed.TotalMilliseconds:F2} seed={World.Seed} uploaded={ready} targets={Targets.Count} structures_ready={structuresReady} cpu_ms={(ProcessCpuTime() - _cpuStart).TotalMilliseconds:F0} worker_busy_ms={(Interlocked.Read(ref Worker.BusyTicks) - _busyStart) * 1000.0 / Stopwatch.Frequency:F0}");
                GenerationMetrics.Report();
                LogMemory("GEN_MEMORY_RESULT");
                LogHash();
                HoldClock.Start();
                if (HoldSeconds == 0) Engine.Program.GameWindow.Close();
            }
        }

        private static void UpdatePhysicsLoad()
        {
            var player = LocalPlayer.Instance;
            if (_physicsFrames > 60) _physicsDamage += player.MaxHealth - player.Health;
            player.Health = player.MaxHealth;
            if (_physicsFrames++ == 0)
            {
                /* The benchmark freezes the character at its saved spot, which can be in the air; stand it on the
                 * ground so mobs can reach it. */
                player.Position = new Vector3(player.Position.X,
                    Hedra.Engine.PhysicsSystem.Physics.HeightAtPosition(player.Position.X, player.Position.Z), player.Position.Z);
                var types = new[] { MobType.Wolf, MobType.Boar, MobType.Skeleton, MobType.Gorilla, MobType.Bear };
                var rng = new Random(1234);
                for (var i = 0; i < PhysicsMobs; ++i)
                {
                    var angle = rng.NextDouble() * Math.PI * 2;
                    var distance = 12 + rng.NextDouble() * 23;
                    var position = player.Position + new Vector3((float)(Math.Cos(angle) * distance), 0,
                        (float)(Math.Sin(angle) * distance));
                    var mob = World.SpawnMob(types[i % types.Length], position, rng);
                    if (mob != null) _physicsSpawned.Add(mob);
                    var damage = mob?.SearchComponent<Hedra.Components.DamageComponent>();
                    if (damage != null)
                        damage.OnDeadEvent += A => Log.WriteLine($"PHYS_DEATH {A.Victim.Name} by={A.Damager?.Name ?? "none"} type={A.DamageType} amount={A.Amount:F0}");
                }
                Log.WriteLine($"PHYS_START mobs={PhysicsMobs} bodies={Bullet.BulletPhysics.RigidbodyCount} in_simulation={Bullet.BulletPhysics.ObjectsInSimulation}");
                /* Let spawning settle before measuring. */
                return;
            }
            if (_physicsFrames == 60)
            {
                GenerationMetrics.Reset();
                _physicsClock.Restart();
            }
            if (!_physicsReported && _physicsFrames > 60 && HoldClock.Elapsed.TotalSeconds >= HoldSeconds - 0.5)
            {
                _physicsReported = true;
                var frames = _physicsFrames - 60;
                Log.WriteLine($"PHYS_RESULT frames={frames} seconds={_physicsClock.Elapsed.TotalSeconds:F2} fps={frames / _physicsClock.Elapsed.TotalSeconds:F1} bodies={Bullet.BulletPhysics.RigidbodyCount} in_simulation={Bullet.BulletPhysics.ObjectsInSimulation} entities={World.Entities.Count} player_damage={_physicsDamage:F0} engaged={CountEngaged()}");
                GenerationMetrics.Report(Line => Log.WriteLine($"PHYS {Line}"));
                foreach (var mob in _physicsSpawned)
                {
                    var ai = mob.GetComponents<IComponent<IEntity>>().FirstOrDefault(C => C.GetType().Name.Contains("AI"));
                    Log.WriteLine($"PHYS_MOB {mob.Name} dead={mob.IsDead} disposed={mob.Disposed} distance={(mob.Position - player.Position).Length():F0} dy={mob.Position.Y - player.Position.Y:F0} ai={ai?.GetType().Name} moving={mob.IsMoving} stuck={mob.IsStuck}");
                }
            }
        }

        private static readonly Stopwatch _physicsClock = new Stopwatch();
        private static float _physicsDamage;
        private static double _lastFarLog;
        private static readonly List<IEntity> _physicsSpawned = new List<IEntity>();

        /* Hostile mobs within 12 units of the player, i.e. ones that reached it. */
        private static int CountEngaged()
        {
            var player = LocalPlayer.Instance;
            return World.Entities.Count(E => E != player && !E.IsDead && E.SearchComponent<Hedra.AISystem.HostileAIComponent>() != null
                && new Vector2(E.Position.X - player.Position.X, E.Position.Z - player.Position.Z).LengthSquared() < 12 * 12);
        }

        /* Fingerprint of the generated area, to check that optimizations leave the world unchanged.
         * Blocks are hashed in order; instances and structures may be added in any order, so their
         * hashes are summed. */
        private static void LogHash()
        {
            ulong blocks = 14695981039346656037UL, instances = 0, structures = 0;
            var instanceCount = 0;
            var detail = Environment.GetEnvironmentVariable("HEDRA_GEN_HASH_DETAIL") == "1";
            static ulong Mix(ulong H, ulong V) => (H ^ V) * 1099511628211UL;
            static ulong Float(float V) => (ulong)BitConverter.SingleToInt32Bits(MathF.Round(V * 64f) / 64f);
            foreach (var target in Targets.OrderBy(T => T.X).ThenBy(T => T.Y))
            {
                var chunk = World.GetChunkByOffset(target);
                if (chunk == null || chunk.IsCompressed) { blocks = Mix(blocks, 0xDEAD); continue; }
                for (var i = 0; i < Chunk.BoundsX * Chunk.BoundsY * Chunk.BoundsZ; ++i)
                    blocks = Mix(blocks, chunk[i]._bits);
                ulong chunkInstances = 0;
                foreach (var instance in chunk.Mesh.InstanceElements.Concat(chunk.Mesh.LodAffectedInstanceElements))
                {
                    var m = instance.TransMatrix;
                    var h = Mix(Mix(Mix(14695981039346656037UL, Float(m.M41)), Float(m.M42)), Float(m.M43));
                    h = Mix(Mix(Mix(h, Float(m.M11)), Float(m.M22)), Float(m.M33));
                    instances += h;
                    instanceCount++;
                    chunkInstances += h;
                }
                if (detail) Log.WriteLine($"GEN_HASH_CHUNK {target} instances={chunkInstances:x16} count={chunk.Mesh.InstanceElements.Length}+{chunk.Mesh.LodAffectedInstanceElements.Length}");
            }
            var structureCount = 0;
            foreach (var structure in World.StructureHandler.StructureItems)
            {
                var p = structure.Position;
                if (detail) Log.WriteLine($"GEN_HASH_STRUCTURE {structure.Design.GetType().Name} {p}");
                var name = 14695981039346656037UL;
                foreach (var c in structure.Design.GetType().Name) name = Mix(name, c);
                structures += Mix(Mix(Mix(name, Float(p.X)), Float(p.Y)), Float(p.Z));
                structureCount++;
            }
            Log.WriteLine($"GEN_HASH blocks={blocks:x16} instances={instances:x16} instance_count={instanceCount} structures={structures:x16} structure_count={structureCount}");
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RUsage
        {
            public long UserSeconds; public long UserMicroseconds;
            public long SystemSeconds; public long SystemMicroseconds;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValArray, SizeConst = 14)]
            public long[] Rest;
        }

        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "getrusage")]
        private static extern int GetRUsage(int Who, out RUsage Usage);

        /* Process.TotalProcessorTime under-reports on macOS; ask the kernel directly. */
        private static TimeSpan ProcessCpuTime()
        {
            if (OperatingSystem.IsWindows()) return Process.GetCurrentProcess().TotalProcessorTime;
            if (GetRUsage(0, out var usage) != 0) return TimeSpan.Zero;
            var micro = (usage.UserSeconds + usage.SystemSeconds) * 1000000L + (int)usage.UserMicroseconds + (int)usage.SystemMicroseconds;
            return TimeSpan.FromTicks(micro * 10);
        }

        private static void LogMemory(string Label)
        {
            var info = GC.GetGCMemoryInfo();
            var chunks = World.Chunks;
            var expanded = chunks.Count(C => !C.IsCompressed);
            Log.WriteLine($"{Label} working_set_mb={Environment.WorkingSet / 1048576} managed_heap_mb={GC.GetTotalMemory(false) / 1048576} " +
                          $"gc_committed_mb={info.TotalCommittedBytes / 1048576} gc_heap_mb={info.HeapSizeBytes / 1048576} " +
                          $"gen0={GC.CollectionCount(0)} gen1={GC.CollectionCount(1)} gen2={GC.CollectionCount(2)} " +
                          $"chunks={chunks.Count} expanded_block_arrays={expanded} block_arrays_mb={chunks.Sum(C => (long)C.MemoryUsed) / 1048576} " +
                          $"full_block_arrays_mb={expanded * Chunk.BoundsX * Chunk.BoundsY * Chunk.BoundsZ * 2 / 1048576}");
        }

        private static bool IsReady(Chunk Chunk) => Chunk != null && !Chunk.Disposed && Chunk.IsGenerated
            && Chunk.BuildedWithStructures && Chunk.BuildedCompletely && !Chunk.NeedsRebuilding
            && !Chunk.IsBuilding && Chunk.UploadedLod == Chunk.Lod && Chunk.Mesh.IsBuilded;
    }
}
