using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Xml.Linq;
using BulletSharp;
using Hedra.Engine.Bullet;
using Hedra.Engine.Game;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Geometry;
using Hedra.Framework;
using HedraTests.Rendering;
using BulletVector = BulletSharp.Math.Vector3;

// Run a copy of this DLL beside a cloned self-contained app, using that app's
// runtimeconfig/deps. This never calls the game's Main or creates a window.
if (args.Length != 2) throw new ArgumentException("Expected bundle MacOS directory and repository source root");
var bundle = Path.GetFullPath(args[0]); var source = Path.GetFullPath(args[1]);
var expectedRuntime = int.Parse(Environment.GetEnvironmentVariable("HEDRA_EXPECT_RUNTIME_MAJOR") ?? "6");
Require(Environment.Version.Major == expectedRuntime, $"Expected .NET {expectedRuntime}, got {Environment.Version}");
Require(Path.GetFullPath(typeof(BulletPhysics).Assembly.Location) == Path.Combine(bundle, "Hedra.dll"), "Game assembly must come from the bundle");
foreach (var name in new[] { "Bullet.BulletContactReader", "Bullet.CollisionPair", "Bullet.ContactEventRouter",
    "Bullet.NavigationRayCallback", "Rendering.Geometry.MeshAppearanceOperations", "Rendering.Geometry.NativeMeshBounds",
    "Rendering.NativeIndexOffsets", "Rendering.Animation.JointMatrixPalette", "BiomeSystem.VoronoiQuery", "WorldBuilding.GroundworkIndex",
    "Generation.ChunkSystem.CollisionTriangleBatch" })
    Require(typeof(BulletPhysics).Assembly.GetType("Hedra.Engine." + name) != null, "Missing optimized type " + name);
Require(typeof(Hedra.Engine.Rendering.Animation.JointTransform).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
    .Any(method => method.Name == "Interpolate" && method.GetParameters()[0].ParameterType.IsByRef),
    "Missing reference-based animation interpolation");
GameLoader.LoadArchitectureSpecificFilesIfNecessary(bundle);
CheckAppearance(); CheckIndexOffsets(); CheckPhysics(); CheckShaders(); CheckScripting();
Console.WriteLine($"BUNDLE_CHECK runtime={Environment.Version} assembly={typeof(BulletPhysics).Assembly.Location} window_created=false passed=true");

static void Require(bool Condition, string Message)
{
    if (!Condition) throw new InvalidOperationException(Message);
}

void CheckScripting()
{
    var engine = IronPython.Hosting.Python.CreateEngine();
    engine.Runtime.LoadAssembly(typeof(Vector3).Assembly);
    engine.Runtime.LoadAssembly(typeof(BulletPhysics).Assembly);
    var scope = engine.CreateScope();
    engine.Execute("from System.Numerics import Vector3\nfrom Hedra.Engine.Generation import BlockType\nvector = Vector3(1, 2, 3)\nblock = int(BlockType.Water)\ndef add(value):\n    return value + 1\nanswer = add(41)\n", scope);
    Require(scope.GetVariable<Vector3>("vector") == new Vector3(1, 2, 3) &&
        scope.GetVariable<int>("block") == 4 && scope.GetVariable<int>("answer") == 42,
        "Packaged Python execution / CLR interop failed");
    var scripts = Directory.GetFiles(Path.Combine(bundle, "Scripts"), "*.py", SearchOption.AllDirectories);
    Require(scripts.Length > 0, "No packaged Python scripts");
    foreach (var script in scripts) engine.CreateScriptSourceFromFile(script).Compile();
    Console.WriteLine($"BUNDLE_SCRIPTING_CHECK compiled={scripts.Length} execution_and_clr_interop=true game_initialization=false");
    engine.Runtime.Shutdown();
}

static void Same<T>(IList<T> A, IList<T> B) where T : unmanaged
{
    Require(A.Count == B.Count, "Stream count mismatch");
    for (var i = 0; i < A.Count; i++)
    {
        var a = A[i]; var b = B[i];
        Require(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a, 1))
            .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b, 1))), $"Stream bits mismatch {typeof(T).Name}[{i}]");
    }
}

static void CheckAppearance()
{
    using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 4, 128);
    var random = new Random(19); var checks = 0;
    foreach (var native in new[] { false, true })
    foreach (var exceptional in new[] { false, true })
    foreach (var direction in new[] { Vector3.UnitY, new Vector3(.3f, -1, .7f), new Vector3(float.NaN, 1, 0) })
    for (var operation = 0; operation < 4; operation++)
    {
        float Value() => exceptional ? BitConverter.Int32BitsToSingle(unchecked((int)random.NextInt64(0, 1L << 32))) : (float)random.NextDouble();
        var v = Enumerable.Range(0, 127).Select(_ => new Vector3(Value(), Value(), Value())).ToArray();
        var c = Enumerable.Range(0, 127).Select(i => i % 3 == 0 ? AssetManager.ColorCode1 : new Vector4(Value(), Value(), Value(), 1)).ToArray();
        var e = Enumerable.Range(0, 127).Select(_ => Value()).ToArray();
        IList<T> Copy<T>(T[] Values) where T : unmanaged => native ? new NativeList<T>(arena, Values) : Values.ToList();
        var av = Copy(v); var bv = Copy(v); var ac = Copy(c); var bc = Copy(c); var ae = Copy(e); var be = Copy(e);
        switch (operation)
        {
            case 0: PreviousMeshAppearance.PaintMesh(ac, new Vector4(-0f, .4f, .7f, 1)); MeshOperations.PaintMesh(bc, new Vector4(-0f, .4f, .7f, 1)); break;
            case 1: PreviousMeshAppearance.ColorMesh(ac, AssetManager.ColorCode1, new Vector4(.2f)); MeshOperations.ColorMesh(bc, AssetManager.ColorCode1, new Vector4(.2f)); break;
            case 2: PreviousMeshAppearance.GraduateColor(av, ac, direction); MeshOperations.GraduateColor(bv, bc, direction); break;
            case 3: PreviousMeshAppearance.AddWindValues(av, ac, ae, AssetManager.ColorCode1); MeshOperations.AddWindValues(bv, bc, be, AssetManager.ColorCode1); break;
        }
        Same(av, bv); Same(ac, bc); Same(ae, be); checks++;
        for (var warm = 0; warm < 4; warm++) MeshOperations.AddWindValues(bv, bc, be, AssetManager.ColorCode1);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var repeat = 0; repeat < 16; repeat++) MeshOperations.AddWindValues(bv, bc, be, AssetManager.ColorCode1);
        var used = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Require(used == 0, "Packaged wind kernel allocated " + used + " bytes");
        (av as IDisposable)?.Dispose(); (bv as IDisposable)?.Dispose(); (ac as IDisposable)?.Dispose();
        (bc as IDisposable)?.Dispose(); (ae as IDisposable)?.Dispose(); (be as IDisposable)?.Dispose();
    }
    Require(arena.IsEmpty, "Appearance native buffers leaked");
    Console.WriteLine($"BUNDLE_APPEARANCE_CHECK cases={checks} identical_bits=true warm_wind_bytes=0");
}

static void CheckIndexOffsets()
{
    using var arena = new HeapAllocator(Allocator.Kilobyte * 64);
    var values = new NativeArray<uint>(arena, 17);
    try
    {
        for (var i = 0; i < values.Length; i++) values[i] = (uint)i;
        var apply = (Action<NativeArray<uint>, uint>)typeof(BulletPhysics).Assembly.GetType("Hedra.Engine.Rendering.NativeIndexOffsets", true)
            .GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(Action<NativeArray<uint>, uint>));
        apply(values, uint.MaxValue - 3);
        for (var i = 0; i < values.Length; i++) Require(values[i] == unchecked((uint)i + uint.MaxValue - 3), "Index rebase/wrap mismatch");
        Console.WriteLine($"BUNDLE_INDEX_CHECK values={values.Length} wrap_and_simd_tail=true simd={Vector.IsHardwareAccelerated} width={Vector<uint>.Count}");
    }
    finally { values.Dispose(); }
}

static FieldInfo PhysicsField(string Name) => typeof(BulletPhysics).GetField(Name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
static FieldInfo ComponentField(string Name) => typeof(PhysicsComponent).GetField(Name, BindingFlags.Instance | BindingFlags.NonPublic);

static void CheckPhysics()
{
    BulletPhysics.Load();
    var world = (DiscreteDynamicsWorld)PhysicsField("_dynamicsWorld").GetValue(null);
    var dispatcher = (CollisionDispatcher)PhysicsField("_dispatcher").GetValue(null);
    var reader = PhysicsField("_contactReader").GetValue(null);
    Require((bool)reader.GetType().GetProperty("IsDirect", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(reader), "Direct Bullet bindings unavailable on bundled runtime");
    using (var shape = new BoxShape(1))
    using (var motionA = new DefaultMotionState())
    using (var motionB = new DefaultMotionState())
    using (var infoA = new RigidBodyConstructionInfo(1, motionA, shape))
    using (var infoB = new RigidBodyConstructionInfo(1, motionB, shape))
    using (var a = new RigidBody(infoA))
    using (var b = new RigidBody(infoB))
    {
        a.CollisionFlags = b.CollisionFlags = CollisionFlags.NoContactResponse;
        a.ActivationState = b.ActivationState = ActivationState.DisableDeactivation;
        world.AddRigidBody(a); world.AddRigidBody(b); world.PerformDiscreteCollisionDetection();
        Require(dispatcher.NumManifolds > 0, "No native contact generated");
        var read = (ReadBodies)reader.GetType().GetMethod("TryGetBodies", BindingFlags.Instance | BindingFlags.NonPublic)
            .CreateDelegate(typeof(ReadBodies), reader);
        Require(read(0, out var first, out var second), "Native contact was skipped");
        Require(ReferenceEquals(first, a) && ReferenceEquals(second, b) || ReferenceEquals(first, b) && ReferenceEquals(second, a), "Native managed-body identity changed");
        var component = (PhysicsComponent)FormatterServices.GetUninitializedObject(typeof(PhysicsComponent));
        ComponentField("_sensor").SetValue(component, a); ComponentField("_body").SetValue(component, a);
        OnContactEvent Handler(string Name) => (OnContactEvent)typeof(PhysicsComponent).GetMethod(Name, BindingFlags.Instance | BindingFlags.NonPublic)
            .CreateDelegate(typeof(OnContactEvent), component);
        var collision = Handler("OnCollision"); var separation = Handler("OnSeparation");
        ComponentField("_collisionHandler").SetValue(component, collision); ComponentField("_separationHandler").SetValue(component, separation);
        var entered = 0; var exited = 0;
        OnContactEvent onEnter = (x, y) => { entered++; Require((int)ComponentField("_sensorContacts").GetValue(component) == 1, "Sensor routing/order mismatch on entry"); };
        OnContactEvent onExit = (x, y) => { exited++; Require((int)ComponentField("_sensorContacts").GetValue(component) == 0, "Sensor routing/order mismatch on exit"); };
        BulletPhysics.OnCollision += collision; BulletPhysics.OnCollision += onEnter;
        BulletPhysics.OnSeparation += separation; BulletPhysics.OnSeparation += onExit;
        var scan = (Action)typeof(BulletPhysics).GetMethod("CheckForCollisionEvents", BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(Action));
        scan(); scan(); Require(entered == 1 && exited == 0, "Persistent contact event count mismatch");
        world.RemoveRigidBody(b); scan(); Require(entered == 1 && exited == 1, "Separation event count mismatch");
        BulletPhysics.OnCollision -= collision; BulletPhysics.OnCollision -= onEnter;
        BulletPhysics.OnSeparation -= separation; BulletPhysics.OnSeparation -= onExit;
        world.RemoveRigidBody(a);
    }
    world.DebugDrawer.Dispose(); world.Dispose(); dispatcher.Dispose();
    ((DbvtBroadphase)PhysicsField("_broadphase").GetValue(null)).Dispose();
    Console.WriteLine("BUNDLE_PHYSICS_CHECK direct_bindings=true managed_identity=true sensor_order=true enter_stay_exit=true");
}

void CheckShaders()
{
    var assets = new CompressedAssetProvider(); assets.ReloadShaderSources(); var count = 0;
    string Normalize(string Text) => string.Join("\n", Text.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()));
    var project = XDocument.Load(Path.Combine(source, "Hedra", "Hedra.csproj"));
    var shaders = project.Descendants().Where(item => item.Name.LocalName is "None" or "Content")
        .Where(item => item.Elements().Any(value => value.Name.LocalName == "CopyToOutputDirectory" && value.Value is "PreserveNewest" or "Always"))
        .Select(item => ((string)item.Attribute("Update") ?? (string)item.Attribute("Include") ?? "").Replace('\\', '/'))
        .Where(path => path.StartsWith("Shaders/", StringComparison.Ordinal)).Distinct().ToArray();
    Require(shaders.Length > 0, "No packaged shader entries found in project");
    foreach (var path in shaders)
    {
        var file = Path.Combine(source, "Hedra", path);
        Require(Normalize(File.ReadAllText(file)) == Normalize(assets.ReadShader(path)), "Packed shader differs: " + path);
        count++;
    }
    Console.WriteLine($"BUNDLE_SHADER_CHECK files={count} source_matches_archive=true");
}

delegate bool ReadBodies(int Index, out CollisionObject Body0, out CollisionObject Body1);
