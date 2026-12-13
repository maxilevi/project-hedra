# Project Hedra
![](https://github.com/maxilevi/project-hedra/actions/workflows/main.yml/badge.svg)
![](https://github.com/maxilevi/project-hedra/actions/workflows/deploy.yml/badge.svg)

(Submodules will be open sourced soon!)

[Project Hedra](https://store.steampowered.com/app/1009960/) is an ambitious open-world, low-poly RPG. Choose your class, explore endless procedurally generated worlds, unlock different skills and complete procedurally generated quests.

![](https://cdn.akamai.steamstatic.com/steam/apps/1009960/ss_4d11007f15cd0b1b5fd10e5c3464281b020d58ad.jpg?t=1675777899)

More screenshots at ([Screenshots](#Screenshots))

## Timeline/Context

I started this project when I was in highschool (around 15 yo) in order to learn how OpenGL worked. 

The scope creep quickly arrived and after a few years it turned into a fullfledged 3D game and game engine. The codebase has around 250k LOC and the game has first class support for Linux and Windows.

## Features

The million lines of code are not in vain. The game and engine are both full features :)

### Game Features
* Beatiful procedurally generated worlds
* Quests and bosses
* 100+ items with rarities system
* Skills and skill tree system with N+ skills
* 4 different classes with 2 specializations each ()
* Procedurally placed structures generated dynamically
* Fishing, crafting, etc
* Trading and NPCs
* Companions and pets
* Beatiful soundtrack
* Navigation, maps
* Different dimensions
* More stuff I don't recall :)

### Engine Features
* Fully fledged renderer using modern OpenGL
* Skinned mesh rendering 
* Support for loading and playing generic animations
* Collada (.dae) parser
* Static mesh rendering
* Screen space reflections
* Screen space ambient occlusion
* Bloom, FXAA & MSAA
* Modding support
* CI for automatically deploying to a Steam beta branch
* Localization support
* Sound support using OpenAL
* Python scripting support
* Module system for loading data oriented objects
* Steam integration
* Fully fledged UI & controls system (dropdowns, buttons, etc.) written from raw OpenGL
* Dynamic shader system for reloading during runtime
* Frustum culling, occlusion culling,
* Mesh simplification for runtime level of detail (LOD)
* Skybox support
* Shadows
* 3D trails renderering support
* Particle system using object instancing in opengl
* bulletphysics integration
* Chunk system for infinite worlds support
* .ply parsing support
* Dynamic meshing support using MarchingCubes
* Custom implementation of basic C# primitives and allocators (like Lists) for supporting stack allocated lists and minimizing the automatic runtime allocations (and thus the GC).
* 1000+ plus test cases
* Framework for mocking game components and doing integration testing on games
* Image and asset compression for faster loading and smaller size
* Entity component system 
* More stuff I don't recall :)

## Interesting bits

* [WorldRenderer.cs](https://github.com/maxilevi/project-hedra/blob/master/Hedra/Engine/Rendering/WorldRenderer.cs). Renders the entire world in just 3 (actually it depends on how partitioned is the data buffer, but it was designed to be in 3) draw calls (water, terrain, instanced) using glMultiDrawElements.

* [Block.cs](https://github.com/maxilevi/project-hedra/blob/master/Hedra/Engine/Generation/Block.cs). Core component of the world. Read more at https://maxilevi.com/blog/procedural-meshing-hedra

* [Fishing.py](https://github.com/maxilevi/project-hedra/blob/master/Hedra/Scripts/Fishing.py). Written in Python as a mod script using IronPython, directly interacts with the C# API.

* [NativeArray.cs](https://github.com/maxilevi/project-hedra/blob/master/Framework/NativeArray.cs) Implementation of an array primitive using a custom allocator. The same project provides heap based allocators as well as stac based ones using `stackalloc`. The idea was to minimize the automatic heap allocations (and thus avoiding the GC) during the game frames.

## Interesting facts

* The world is fully procedurally generated, there is no world save file. Only the player contents are saved and the world seed. The rest is created at runtime.
* The world is voxel based but an isosurface extraction algorithm called [Marching Cubes](https://en.wikipedia.org/wiki/Marching_cubes) is applied to extract an implicit continous surface from the discrete voxels.
* The name "Hedra" comes from tetrahedra which is the shape used in the original iso surface extraction algorithm I implemented [Marching Tetrahedra](https://en.wikipedia.org/wiki/Marching_tetrahedra)
* The game only supports loading .PLY and .DAE models, both which are in plaintext and the models have no textures. Therefore if you put this into perspective, this means I wrote a bunch of text that reads text and creates interactive images from this. I think this is pretty cool.

## Screenshots

![image](https://cdn.akamai.steamstatic.com/steam/apps/1009960/ss_b36484e33d3c9f18555a3f55d60149d3913ad73a.jpg?t=1675777899)
![image](https://cdn.akamai.steamstatic.com/steam/apps/1009960/ss_e5a785f7eed4f5e1c652b8f7368f12bbf42f151e.jpg?t=1675777899)
![image](https://cdn.akamai.steamstatic.com/steam/apps/1009960/ss_b8abea9f49243d1d4f5145e2627019c76b6ad520.jpg?t=1675777899)
![image](https://cdn.akamai.steamstatic.com/steam/apps/1009960/ss_0e5de5ddf3c8b23d3efc64a1912dd42b2fdea31c.jpg?t=1675777899)

 TODO add more

## Code Structure

### Overall Architecture

The game is a mod to a base engine. The idea of architecturing this way was to force myself to maintain the mod API up to date, therefore encouraging access to make mods.

#### Hedra

Basically the entire game. This includes AI logic, components, world generation, module systems, object placement and lots of other stuff.

##### Hedra.Engine

The core parts of the engine, this defines all the abstractions to the world. It handles rendering, sound, different base systems as well as the general windowing, game loop and platform features. The split was not done at the start so some stuff might still be outside.

#### Framework

Core primitives used in the engine. This includes heap and stack allocators, custom implementations of lists and arrays as well as wrappers to pointers to native and some other useful primitives

#### HedraTests

Test suite that

#### Asset Builder

Command line tool to compress the game assets into convenient binary files. Combines images, models, sound files, shaders into a single binary file with a structure designed for fast data retrieval.

#### Server

Once upong a time Hedra used to support multiplayer. It worked by doing [UDP Hole Punching](https://en.wikipedia.org/wiki/UDP_hole_punching) and having clients communicate P2P, this server was in charge of that. You might also see some networking remnants in the Engine code.

# How to build

The build process is pretty straightforward.
1. Checkout all the submodules
2. Run the build depedencies scripts
3. Compile the C# solution

You can check the GitHub actions workflows for some examples on Linux and Windows.



## macOS

On macOS, install the Xcode command-line tools, CMake, and a .NET SDK (6 or newer),
and initialize the repository submodules. Then run:

```sh
./scripts/build-macos.sh
open ".macos-build/Project Hedra.app"
```

Windowed mode uses a normal resizable window and remembers its size. Toggle
Fullscreen under Options → Graphics; resizing updates the scene aspect, render
buffers, and interface without restarting. The selected resolution caps the scene
rendering size. The interface keeps its proportions at different window shapes
and pixel densities.

Trackpad Mode is enabled by default on macOS and can be changed under Options →
Input. The pointer stays free; hold **V** while moving a finger to look around,
release it to free the pointer, and use two-finger scrolling to zoom. **Z** dodges
without a middle mouse button. Camera Look and Dodge can be remapped in Controls.
Mouse mode captures the pointer during gameplay; **Escape**, menus, and losing
focus release it. A click resumes mouse look after an explicit release.

To check native window resizing, fullscreen round-trips, minimize/restore, cursor
modes, framebuffer replacement, and presentation using a temporary app copy:

```sh
./scripts/check-window-macos.sh
```

The check uses isolated settings and writes captured frames to
`.macos-build/validation/native-window/`. It uses the selected app's bundled runtime;
an optional argument selects a different `.app`.

This builds an optimized, self-contained app with the .NET 6 runtime and native
world-generation and Bullet physics libraries. The build downloads pinned Bullet
sources into `.macos-build`; subsequent builds reuse them. The macOS CMake wrapper
supports Apple Silicon (`arm64`) and Intel (`HEDRA_ARCH=x86_64`); runtime validation
has been performed on Apple Silicon. An Intel runtime has not been tested.

Use the Release app for playing and performance measurements. Debug builds enable
expensive OpenGL validation. To build only the native dependencies, run
`./build-deps-macos.sh`.

An optional .NET 10 profile builds a separate app, preserving the default .NET 6
bundle. Install a .NET 10 SDK, or set `HEDRA_DOTNET` to its `dotnet` executable:

```sh
HEDRA_TARGET_FRAMEWORK=net10.0 ./scripts/build-macos.sh
./scripts/check-macos-bundle.sh ".macos-build/Project Hedra .NET10.app" --regression
```

The build also recognizes an isolated SDK at `.macos-build/dotnet10-sdk/dotnet`.
Validation scripts select the target framework from the chosen app's runtime.
Both profiles support historical heightmap files through a data-only NRBF reader.
The bundle check executes a small Python/CLR interop sample and compiles every
packaged Python script without initializing the game. These checks do not establish
interactive gameplay compatibility or a gameplay FPS target for the new profile.

To validate the packaged assemblies and shaders on the app's bundled runtime
without opening the game:

```sh
./scripts/check-macos-bundle.sh
```

The checker builds validation tools, clones the app into a temporary directory,
and runs them with the bundle's runtime and dependency manifest. The app
itself stays unchanged. CPU checks cover bit-exact mesh appearance, zero warmed
wind allocations, SIMD index offsets/wraparound, direct native Bullet bindings,
body identity and sensor event order. Every shader declared for copying in the
project is compared against its packed source. A separate windowless CGL process
checks the 32 post-processing configurations, effect transitions and frozen blur
using those bundled shaders. This validates packaging/runtime compatibility; it
does not measure playable-world generation, gameplay rendering or FPS. An
optional first argument selects another built `.app` path.

The full regression selection can also run on the packaged runtime:

```sh
./scripts/check-macos-bundle.sh ".macos-build/Project Hedra.app" --regression
```

This adds test-only dependencies to the temporary clone, preserves the packaged
game/runtime assemblies, and runs the checked-in selection from
`utilities/BundleCheck/regression-filter.txt` through NUnit. It requires the saved
native reference libraries used by mesh/noise equivalence checks. Their defaults
are in `.macos-build/validation`; `HEDRA_MESH_BASELINE_NATIVE` and
`HEDRA_NOISE_BASELINE_NATIVE` can select other saved references. The result XML is
written to `.macos-build/validation/bundle-regression-result.xml`, including on
test failure. No game window or normal game loop is started.

Character saves, settings, logs, and crash reports are stored in the user's .NET
application-data directory (`~/.config/Project Hedra` on the tested runtime).
Existing characters in the app's `Characters` directory are copied there on first
launch. Rebuilding the app does not replace these saves. Steam integration remains
optional: this repository does not include a macOS Steamworks native library, so
the macOS app runs offline without Steam achievements or networking.

To record actual render-loop FPS and average CPU frame costs every five seconds:

```sh
HEDRA_PROFILE=1 ".macos-build/Project Hedra.app/Contents/MacOS/Hedra"
```

The measurements are written to `~/.config/Project Hedra/log.txt`. Allow the initial
world load to settle before comparing steady-state gameplay. FPS varies with the
scene, resolution, quality settings, and hardware.

To measure application startup separately from world generation:

```sh
HEDRA_PROFILE_STARTUP=1 ".macos-build/Project Hedra.app/Contents/MacOS/Hedra"
```

`STARTUP_PHASE` records archive extraction, asset setup, model caches, rendering,
player/UI creation, and scripts in milliseconds. Extraction phases are included
in the `assets` phase; do not add nested phases together. `STARTUP_READY` measures
elapsed time from entry into `Main` until initialization finishes, before the
normal game loop resumes. It excludes character selection and playable-world
generation. Startup profiling is disabled by default.

The macOS packaging script also bakes fixed structure connectivity and navigation
sample points into `generation.bin`. Structure transforms, biome colors, terrain,
and placement remain procedural. The runtime checks source fingerprints and uses
the original algorithms if the file is missing or the source model has changed.
To rebuild this cache in an existing bundle:

```sh
".macos-build/Project Hedra.app/Contents/MacOS/Hedra" --bake-generation \
  "$PWD/.macos-build/Project Hedra.app/Contents/MacOS/generation.bin"
```

To measure generation using an existing character without changing its save:

```sh
HEDRA_PROFILE=1 HEDRA_GENERATION_BENCHMARK="$HOME/.config/Project Hedra/Characters/MacTest.db" \
  ".macos-build/Project Hedra.app/Contents/MacOS/Hedra"
```

`GEN_RESULT` reports the time from character loading until the target disk has
finished generation, collision preparation, and GPU uploads at its requested LOD,
and all scheduled structure builds have completed. Application and asset startup
are excluded. Optional `HEDRA_VERIFY_TERRAIN=1`, `HEDRA_VERIFY_MESH_CELLS=1`,
`HEDRA_VERIFY_WAYPOINTS=1`, and `HEDRA_VERIFY_BAKED_ASSETS=1` compare optimized
results with their original algorithms; these checks add substantial work and
should be disabled for timing runs.

CPU meshing can also be tested and timed without starting the game or creating a
graphics context. The headless fixtures use synthetic flat terrain, hills, caves,
water, and mixed materials with real chunk meshing, welding, border detection,
simplification, smoothing, and flattening at LODs 1, 2, 4, and 8:

```sh
HEDRA_MESH_BENCHMARK=1 HEDRA_PROFILE_GENERATION=1 DOTNET_TieredCompilation=0 \
  DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~TerrainMeshingBenchmark'
```

The benchmark reports warmed median CPU times and managed allocations, including
the actual .NET runtime used. It measures the complete CPU terrain mesh path;
GPU uploads and world/asset generation are excluded. Dense traversal with separate
welding and production emission by grid edge/corner are timed in the same process
(`MESH_MODE` identifies these modes and `MESH_NATIVE` records the native library
fingerprint). Set `HEDRA_MESH_TOPOLOGY=0` to time the previous indexed emission
that welds by floating-point position instead.

Production emission batches vertices and indices in pooled staging arrays before
appending to the native arena. Each append resolves its destination after arena
growth. A packed triangle table retains the original edge order with one lookup
per cell. Pure-grass color averages are cached by column and contributing sample
count, preserving the original repeated-add rounding and shading RNG sequence.
For a diagnostic of color sampling alone, set `HEDRA_MESH_COMPONENT_BENCHMARK=1`
and run `TerrainMeshingComponentBenchmark`; its timings exclude simplification,
water processing, and flattening and should not be reported as full mesh times.

Grid-edge identity removes duplicate seams caused by rounding opposite edge
interpolations differently. It keeps the first referenced position and color;
checks compare every unsimplified triangle corner within 0.00002 world units,
verify shading RNG draws, and check continuous height surfaces for interior
cracks before simplification. Water and collision meshes retain exact buffer
comparisons. The native simplification algorithm and its error policy remain the
same. Separate legacy checks retain exact attribute comparisons against dense
traversal, welding against the original managed algorithm, and smoothing against
the original weighting. The water path builds adjacency directly from its unique
triangle stream; general smoothing still deduplicates arbitrary input. Repeated
water builds also verify that all native buffers are released. Zero-density corner
checks span rolling cache planes, emission batches, and native arena relocations:

```sh
DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~TerrainSurfaceMaskTest|FullyQualifiedName~NativeVertexWeldTest|FullyQualifiedName~NativeFlattenEquivalenceTest|FullyQualifiedName~IndexedMarchingCubesTest|FullyQualifiedName~SmoothingEquivalenceTest|FullyQualifiedName~NativeTransformEquivalenceTest|FullyQualifiedName~ChunkMeshBorderDetectorTest|FullyQualifiedName~TopologicalTerrainMeshTest'
```

Terrain sample caches fill contiguous block rows for LOD 1, and water rows at all
LODs. Neighbor lookup and row indexing happen once per row; surface/material bits
accumulate locally before one row write. Each block still checks its source's
readiness. Density decoding, missing-neighbor values, terrain's top clamp and
water's unclamped top samples retain the previous behavior. `TerrainSampleRowsTest`
compares every mesh-stream byte and RNG state for ten shapes at four LODs, plus
packed block samples and masks through Y=255 with missing/unready neighbors.

The combined CPU pipeline probe uses real noise and nine generated neighboring
chunks, regenerating the center for each sample. It measures block generation,
height caching, sparsity, collision meshing, Bullet BVH construction/disposal,
LOD-1 terrain meshing, bounds, mesh optimization and output cleanup:

```sh
HEDRA_CHUNK_PIPELINE_BENCHMARK=1 HEDRA_CHUNK_COMPARE_ROWS=1 \
  DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~ChunkPipelineProfileTest'
```

`CHUNK_PIPELINE` reports the actual runtime, allocations and SHA256 signatures for
static mesh, water mesh, packed blocks and height cache. `CHUNK_PIPELINE_PHASE` reports median
CPU milliseconds. Three warmups precede fifteen alternating reference/current
samples; the reference disables only row sampling. Setup, validation and hashing
are outside timing. Arenas are reused. Use `HEDRA_PROFILE_GENERATION=1` separately
for a finer phase breakdown; keep `HEDRA_VERIFY_MESH_CELLS` disabled when timing.
This probe uses a common biome and fixed palette. It excludes environment and
structure placement, biome transitions, discovery/scheduling, collider publication,
GPU upload/rendering and the game loop; it does not establish playable-world
startup time or gameplay FPS.

Three alternating process runs on Apple M2 Pro, using the actual packaged DLLs
and bundled .NET 6.0.36 / .NET 10.0.13 runtimes, measured terrain meshing at
1.04–1.19× its previous speed and the combined CPU pipeline at 1.01–1.08×.
For the heavier water chunk (seed 43, offset -4096/12288), median .NET 6 times
were 7.306 → 6.125 ms for terrain meshing and 15.725 → 14.445 ms for the pipeline;
.NET 10 measured 6.015 → 5.116 ms and 13.695 → 12.782 ms respectively. All block
and mesh signatures matched, with unchanged managed allocation counts. Both
packaged profiles passed 571 regression checks. The local report is
`.macos-build/validation/headless-chunk-row-comparison.json`; these are incremental
CPU gains, without a verified 10× whole-world speedup or 90 FPS result.

Height-cache construction also scans contiguous packed block rows. Portable
`Vector<ushort>` operations skip groups containing only air/water; pending column
bits preserve the first solid height, including the previous handling of `None`
and other material values. The result is still one new byte array published with
`Volatile.Write`. Unsupported vector widths and unusual bounds/inputs retain the
previous scalar column scan. `ChunkHeightCacheTest` covers material patterns,
scan bands, exceptional inputs and independent published array snapshots.

Set `HEDRA_CHUNK_COMPARE_HEIGHT=1` instead of `HEDRA_CHUNK_COMPARE_ROWS=1` in the
combined probe to compare only the height-cache change. Both variants then keep
the terrain/water sample-row optimization enabled. These flags are mutually
exclusive, and the combined signature also checks the published height bytes.

Three packaged process runs per runtime measured the height-cache phase at
2.35–7.18× its prior speed across the same three chunks, with unchanged managed
allocation counts and matching height/block/mesh signatures. For seed 7 at the
origin, .NET 6 measured 0.293 → 0.041 ms for height caching and 7.171 → 6.912 ms
for the combined CPU pipeline; .NET 10 measured 0.226 → 0.036 ms and
6.440 → 6.249 ms. Combined pipeline speedups ranged from about 1.01–1.04×;
the heavier water chunk improved by less than 1%. These gains are incremental
to the sample-row pass. Both packaged profiles passed 586 checks; the local report
is `.macos-build/validation/headless-chunk-height-comparison.json`.

When changing `hedra-core`, preserve a copy of the previous native library before
rebuilding. Set `HEDRA_MESH_BASELINE_NATIVE` to its absolute path and run
`NativeSimplifierEquivalenceTest` to compare simplified indices against the old
library, including empty, duplicate, and out-of-range border-lock entries,
both legacy and grid-edge inputs, vertex counts near powers of two, and planar
meshes with seam duplicates or
unlocked borders. The planar shortcut requires an exact axis-aligned plane with
no border/seam penalties; other meshes use the full quadric-error calculation.
On ARM64, reverse-edge searches use masked NEON comparisons. The adjacency buffer
includes seven initialized padding entries for safe final-row loads, and masks
exclude entries outside the current row. The manifold edge path retains the
original candidate order and collapse directions; other vertex kinds retain the
general path. Other architectures retain scalar reverse-edge searches.
Water cache checks also include water-filled caves, the top of a chunk, and
missing neighbors. `HEDRA_VERIFY_MESH_CELLS=1` checks cached water cells against
raw block sampling as well as checking terrain samples.

The terrain block generator also has a headless benchmark:

```sh
HEDRA_BLOCK_BENCHMARK=1 HEDRA_PROFILE_GENERATION=1 HEDRA_VERIFY_TERRAIN=0 \
  DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~HeadlessBlockGenerationTest.MeasureRealBlockGeneration'
```

`BLOCK_BENCH` reports warmed median times, managed allocations, and the runtime
for generating all 262,144 blocks in each of three normal-biome chunks. It runs
the real native biome noise, density interpolation, material and water passes,
and block packing. The surrounding world is a fixture with no structures or
landforms and a constant small-frequency world-noise input. Environment placement,
meshing, assets, GPU work, and the game loop are excluded. These measurements do
not establish a whole-world loading speedup or gameplay FPS.

Set `HEDRA_HEADLESS_WORLD_NOISE=1` for the game's real OpenSimplex world-noise
sampling instead of the constant fixture input. `BLOCK_BENCH` labels the mode;
compare runs with the same mode. The fixture saves and restores the global noise
tables. Both generation passes reuse the same per-column small-frequency sample,
and material rules above the water band are resolved once per column.

Correctness tests replay the original generation passes and compare every packed
block, water coordinates, and water/river flags. They cover normal and mushroom
biomes, plus cases with nonzero world noise, plateaus, landforms, and groundworks:

```sh
DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~HeadlessBlockGenerationTest.RealBlockGenerationMatchesReference|FullyQualifiedName~TerrainBlockPackingTest'
```

Chunk groundwork queries use a sparse grid for the exact built-in rounded and
square shapes, whose bounds are immutable. Each candidate still passes the
original intersection predicate, and matches retain registration order, including
duplicates. Custom shapes, custom world coordinate providers, nonfinite bounds,
and shapes spanning more than 256 grid cells retain the scan. Registration and
removal update the grid under the existing groundwork lock; empty buckets are
removed. Landform sampling snapshots its inputs once per chunk and preserves
the original double-precision sum without per-column selector allocations.

The following checks and opt-in benchmark run without a game or graphics context:

```sh
HEDRA_GROUNDWORK_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~GroundworkQueryTest|FullyQualifiedName~LandformSamplingTest'
```

`GROUNDWORK_QUERY_BENCH` compares 128 warmed chunk queries with the original scan
in alternating order. It covers sparse scenes with 32, 512, and 4,096 shapes and
a dense 4,096-shape cluster. It reports query allocations, incremental registration
time/allocations, and the number of matches, so empty-query speedups can be
distinguished from dense results. Registration is measured once and can include
JIT compilation; query medians exclude registration. These timings are separate from terrain
block generation and whole-world loading.

Chunk structure attachment appends ordinary unsimplified instances directly into
their final native streams, avoiding five temporary model buffers and a second
copy. Appended geometry receives the same transforms, color variation, wind
packing, alpha packing, and index offsets. Models needing simplification,
graduated colors, or custom collection/provider behavior retain the preparation
path. In-place packing resolves native pointers once per loop; views are acquired
after arena growth and are not retained across allocations or callbacks.

```sh
HEDRA_STRUCTURE_MESH_BENCHMARK=1 DOTNET_TieredCompilation=0 \
  DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~StructureMeshAssemblyTest'
```

`STRUCTURE_MESH_BENCH` times the complete `AddStructuresMeshes` call on synthetic
grass, tree, prop, and mixed chunks, including input/output stream allocation,
transforms, material/wind processing, merges, and applicable LOD simplification.
Four warmups precede fifteen rotating original/previous/current samples with reusable
arenas; fixture creation and final output disposal are outside timing. Reference
and production code receive the same meshes, transforms, cached colors, and wind
values. Checks compare every byte in all five streams at four LODs and both
quality settings, with small arena steps forcing relocation. Edge cases include
empty wind replacements, arrays/read-only collections, custom cache/world
providers, extreme seeds, nonfinite values, singular transforms, and unchanged
source indices. This headless CPU workload excludes terrain meshing, environment
placement, collisions, GPU upload, drawing, and gameplay FPS.

Mesh color filling/replacement, wind preparation and height shading specialize
exact `List<T>` and `NativeList<T>` streams, including mixed managed/native
streams. Managed writes still use list setters, retaining per-write list versions
and enumerator invalidation. Native views are acquired for each operation and
never held across arena allocations. A single reverse support pass selects both
extrema with the original full dot products, strict ties, zero defaults and
`float.MinValue` sentinels. Shading/wind arithmetic and color matching thresholds
remain unchanged, including nonfinite results. Wind preparation no longer creates
its unused temporary array on this path. Custom/derived collections, arrays and
mismatched stream counts keep the previous interface implementation.

```sh
HEDRA_MESH_APPEARANCE_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~MeshAppearanceTest'
```

`MESH_APPEARANCE_BENCH` compares frozen operations on 16,384 vertices in managed
and native lists. Four warmups precede fifteen alternating samples; eight calls
are averaged, except color replacement uses one call with source colors restored
outside timing so matching vertices remain represented. `MESH_APPEARANCE_PREP_BENCH`
clones real pine/oak/dead-tree assets with all supplied LODs, or the real fern
asset, applies appearance operations, and publishes instance cache keys. A shared
preparation script isolates the primitive changes; correctness checks compare it
with production tree designs. Cloning, wind initialization, palette changes,
height shading, native fern disposal, instance creation and warm cache checks are
timed. Model loading, native arena construction and initial cache population are
outside timing. The benchmark excludes placement/RNG, collisions, chunk mesh
assembly, GPU work and gameplay FPS. It measures mesh appearance preparation,
rather than complete environment or world generation.

Checks compare raw bits in 6,000 finite/nonfinite stream cases across managed,
native, mixed and array inputs; additional cases cover custom access traces,
derived lists, malformed-input exceptions and partial writes, managed list
versions, exceptional scalars, flat meshes, native capacity-tail guards after
arena growth, and zero warmed kernel allocations. Real assets are checked at
eight palettes, including their LOD colors, wind values and unchanged geometry.

World-buffer index rebasing uses a direct native span with `Vector<uint>` blocks
and a scalar tail. It retains the previous full-capacity mutation range and
unsigned wraparound, including repeated calls; zero offsets require no writes.
Buffer placement, upload byte counts, command sorting and draw order stay intact.

```sh
HEDRA_INDEX_UPLOAD_BENCHMARK=1 HEDRA_GL_INDEX_UPLOAD_CHECK=1 \
  DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~IndexOffsetUploadTest'
```

`INDEX_OFFSET_BENCH` isolates rebasing at several capacity sizes, including odd
SIMD tails and a separate zero-offset control. `INDEX_UPLOAD_BENCH` compares full
`WorldBuffer.Update` replacements against a frozen pre-change implementation.
The managed backend copies submitted bytes; the windowless CGL backend includes
native upload completion. A preloaded anchor forces a nonzero base vertex;
fresh inputs are built outside timing. Four warmups precede fifteen alternating
samples. Native allocation/disposal of the large backing buffers, source
generation, drawing and gameplay FPS are excluded. Checks cover unsigned
overflow, neighboring allocations, repeated calls, zero warmed allocations and
eight allocation/replacement scenarios. All four uploaded streams, command
prefixes, and the input's unused index-capacity tail match; native checks read
back actual GPU buffers. `INDEX_PRODUCTION_UPLOAD_BENCH` uses the complete
production builder/optimizer output for hills, caves and water, restoring the
builder's retained index capacity after cloning outside timing. It times
completed native `WorldBuffer.Update` calls and checks all GPU stream bytes.

Chunk upload preparation computes the six static extrema in one reverse native
buffer pass and reads water height in a separate direct pass. Finite axis-dot
comparisons use components/negations while retaining strict ties, selected float
bits, zero defaults and `float.MinValue` sentinels. Nonfinite positions, custom
collections and mismatched color counts use the original support scans. Bounds
translation, water maximum, `ChunkMesh.SetBounds`, and mesh optimization keep
their existing arithmetic and order.

```sh
HEDRA_NATIVE_BOUNDS_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~NativeMeshBoundsTest'
```

`NATIVE_BOUNDS_BENCH` uses production simplified/flattened terrain and water
meshes. It separately times bounds/water-height/`SetBounds`, and those operations
plus current native mesh optimization with a newly allocated scratch arena.
Inputs and cloning are excluded; four warmups precede fifteen alternating
samples. This excludes GPU upload and gameplay FPS. Checks compare float bits for
finite bit-pattern inputs, signed-zero ties, extreme sentinel values and 1,000
nonfinite coordinate combinations. They also compare translated/normalized
`ChunkMesh` bounds at three offsets, custom collection read order, water height
and zero warmed allocations.

Native chunk mesh optimization packs/unpacks interleaved optimizer vertices with
direct buffer loops and copies index buffers in bulk. The native optimizer,
vertex layout, stream counts and final ordering remain unchanged. Only exact
native lists with matching attribute counts and independent position/normal
storage use this path; other cases retain the generic implementation. Pointers
are acquired after scratch allocation and reacquired after the optimizer's
internal remap allocation, including when mesh and scratch share an arena.

```sh
HEDRA_OPTIMIZATION_PACKING_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~NativeOptimizationPackingTest'
```

`OPTIMIZATION_PACKING_BENCH` compares complete `NativeVertexData.Optimize` calls
against the unchanged previous generic wrapper. Inputs come from the production
terrain builder after simplification/flattening, plus a synthetic indexed mesh.
Terrain generation and cloning are outside timing; native remapping, cache,
overdraw and fetch optimization, packing and unpacking remain timed. Four warmups
precede fifteen alternating samples with reusable owner/scratch arenas. This
excludes bounds calculation, GPU upload, rendering and gameplay FPS. Tests compare
every byte in all five output streams at all four LODs, including real water,
unused/duplicate vertices, exceptional attribute values and signed zero. A test
allocator forces relocation by allocating a new buffer before freeing the old
one; both separate and shared scratch arenas are covered. Custom collection
traces, aliased lists, uncolored/empty meshes and scratch cleanup are checked.

Collision terrain batches flat marching-cubes triangles into pooled staging
arrays before bulk native appends. It uses the same edge interpolation and
triangle table as the unbatched path, retaining vertex/index order and all
normal/color bits. Direct emission avoids the intermediate triangle arrays.
The path applies to uncolored solid terrain; rendered meshes and water retain
their existing processing. Completed triangles are flushed even when a missing
neighbor stops the build.

```sh
HEDRA_COLLISION_TERRAIN_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~CollisionTerrainBatchTest'
```

The comparison mode keeps the sample cache and traversal identical and uses
the original `Polygonise`/`Build` path for the unbatched control. Five warmups
precede 21 alternating samples; fixture construction is excluded, while mesh
creation/disposal and optional native submission/BVH creation/disposal are
included. Three runs on the packaged .NET 6.0.36 runtime measured about
1.30–1.37× faster collision meshing, with 616 fewer managed bytes allocated per
mesh. Including Bullet BVH construction, the gain was about 1.05–1.06×. BVH
construction remains most of that combined workload. The benchmark excludes
rigid-body publication, structures, world streaming, rendering, and gameplay FPS.
Checks compare every output stream bit across seven terrain cases and native
arena growth, retain failed-neighbor prefixes, and compare actual Bullet bounds
and 3,072 ray results. `BundleRegressionCheck --measure` also supports explicit
benchmark selections on a staged app's shipped runtime; ordinary regression
selections continue to exclude measurement methods.

Bullet collision meshes copy packed arrays, lists, and native lists directly into
Bullet-owned vertex/index buffers. This removes per-vertex temporary arrays,
flattened lists, and the wrapper's staging arrays. Buffer scalar types and strides
are checked first; custom/derived collections and unsupported layouts keep the
original conversion path. Static collision shapes also combine into exactly
sized arrays without temporary render meshes or clones. Vertex/index order,
duplicates, index offsets, broadphase arithmetic, recentering, and Bullet's
quantized collision tree remain unchanged. The old uncolored accumulator's
`UniqueVertices` call performed no welding.

```sh
HEDRA_BULLET_MESH_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~BulletMeshDataTest'
```

`BULLET_MESH_BENCH` measures real native allocation/copy/disposal, separately from
allocation plus Bullet BVH construction/disposal, on synthetic terrain grids.
`BULLET_STATIC_BENCH` measures combining 1/64/256 small collision meshes, separately
from combination plus recentering, native submission and BVH construction.
Four warmups precede fifteen alternating samples; input generation is excluded.
Neither benchmark includes rigid-body creation, world registration, simulation,
chunk generation, graphics, or gameplay FPS. Frozen previous methods provide the
baseline. Checks read back every native byte, cover unsigned indices and arbitrary
float bits, compare custom collection access traces, preserve independent output
ownership after source arena growth/disposal, and compare combined geometry,
bounds and 1,024 actual Bullet ray queries across terrain/static scenes.

Chunk collision trees are constructed outside the shared physics-world lock.
Publication, replacement, stepping and queries retain that lock; the short
rigid-body constructor also stays serialized because Bullet increments a global
debug ID. Each pending chunk build has a ticket. Removing a chunk invalidates
its ticket, and a newer build supersedes an older one. Completed stale builds
dispose their unpublished bodies instead of restoring removed collision data.
Existing bodies remain available until a replacement is ready to publish.

```sh
HEDRA_CHUNK_COLLISION_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~ChunkCollisionPublicationTest'
```

`CHUNK_COLLISION_BENCH` uses real `AddChunk` calls, native trees, rigid bodies and
world bookkeeping on 1/2/4 dedicated workers. Each worker builds/replaces twelve
chunks of 8,192 triangles per batch; a separate thread periodically makes real
world ray queries. The reference wraps the same current implementation in its
previous whole-call world-lock scope, isolating contention from the earlier
geometry/copy changes. Four warmups precede fifteen alternating samples. Timing
excludes input/thread construction and final cleanup; repeated replacement and
disposal remain timed. Collision bodies stay inactive in this benchmark, so
query latency measures world-lock blocking rather than traversal or simulation.
This does not measure gameplay FPS or whole-world generation time. Checks pause
preparation at a custom collection boundary to verify concurrent queries,
removal, stale/newer builds, failure/retry and pending-ticket cleanup. Separate
checks exercise parallel replacement, body/memory accounting, terrain/static
ray hits and activation in a real Bullet simulation. An additional stress check
steps an active world and makes terrain queries while four workers replace 128
collision meshes.

Collision events route the built-in actor sensor handlers to the bodies involved
in a contact, avoiding a broadcast to every actor. Public observers still receive
every event. A merge of invocation-list indices retains subscription order,
duplicate handlers and callback exception behavior. Each dispatch holds its
original delegate snapshot, including during nested calls or registration
changes. Routes use reference identity for sensors and weak multicast-delegate
keys so removed subscriptions can be collected. Reusing each actor's two bound
sensor delegates also avoids rebuilding delegates for route classification and
unsubscription.

```sh
HEDRA_CONTACT_ROUTING_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~ContactEventRoutingTest'
```

`CONTACT_ROUTING_BENCH` compares the frozen pre-routing event loop with current
production, including the contact-scan improvements below, using 32/128/512
actors in a native Bullet world. Paired actors have overlapping
body/sensor boxes with contact response disabled; alternate positions produce
controlled enter/exit events. Four warmups precede fifteen alternating samples
of sixteen ticks. `persistent_event_scan` is a steady-contact control, while
`contact_churn_scan` times event collection/dispatch after native stepping.
`native_step_and_events` also includes positioning, AABB updates and a complete
native simulation step. `cold_route_churn_scan` changes observers before every
tick and includes route construction, exposing its allocation cost. Delegate
construction/registration and initial body setup are outside timing. The baseline
retains its allocated pairs and manifold wrappers; `CONTACT_SCAN_BENCH` separately
isolates their removal after routing. This synthetic workload
does not establish gameplay frame time or FPS. Correctness checks compare sensor
counters and observer order against ordinary multicast invocation, including
duplicates, own-body exclusion, repeated body arguments, reentrant dispatch,
subscription changes and exceptions. A 120-tick native replay compares complete
event traces before/after sensor disposal, with ordinary and compound shapes;
a GC check verifies weak cache keys.

Contact scanning reads the bundled BulletSharp native bindings directly instead
of constructing a managed manifold wrapper per query. Bindings and the native
dispatcher handle are resolved once at world initialization; body pointers still
pass through BulletSharp's original managed-object resolver. Missing/incompatible
bindings retain the managed getter path. No native library or native structure
layout changes are needed. Contact sets store value pairs with the original
ordered tuple hash and virtual object equality, including reference shortcuts.
The loop keeps reading the live manifold count and dispatches at the same points,
preserving multiple-manifold callback counts and event order.

```sh
HEDRA_CONTACT_SCAN_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~ContactEventRoutingTest&FullyQualifiedName!~MeasureContactRouting'
```

`CONTACT_SCAN_BENCH` uses the same native scenes, alternating samples and timing
boundaries against a frozen immediate pre-scan loop that already routes events.
It measures persistent scanning, enter/exit scanning, and native stepping plus
events independently. Warmed allocations are reported separately from first-use
binding, contact-set growth and route construction. Enable both contact benchmark
variables to compare current production with both earlier stages in one run.
Checks compare direct and fallback managed reads, exact body references, empty
manifolds, compound-shape manifolds, sensor removal, tuple hashes and custom object
equality. These measurements exclude activation/chunk bookkeeping in the full
`BulletPhysics.Update`, rendering and gameplay FPS.

Structure color and wind variation use `RandomDistribution.FirstFloatForSeed`
when only the first value of a freshly seeded generator is needed. Reducing the
existing recurrence to an affine expression modulo `int.MaxValue` avoids rebuilding
the 56-entry state for each instance. It retains signed-seed normalization and the
original double multiplication before conversion to float. Ordinary generator
streams retain their existing implementation.

Biome region selection uses `FirstIntForSeed(seed, exclusiveMaximum)` to replace
two reset/first-integer operations per lookup. It multiplies the original double
sample directly by the integer bound, avoiding float rounding that could change
the selected region. Palette averaging keeps the five existing queries and
their order, returning the shared palette when they agree and allocating only
the interpolation inputs and result when they differ. Four-region averaging
likewise avoids its temporary list. Interpolation arithmetic, spawn-region
selection, region cache keys, and construction remain unchanged.

Each active biome pool also owns a synchronized `VoronoiQuery` cache. Its 1,024
entries store exact input bits and double results; hash collisions replace an
entry. Changes to noise seed, frequency, displacement, or distance mode invalidate
the entries. New positions can reuse the same 25 candidate coordinates while
retaining the original distance arithmetic and candidate tie order. Scattered
queries use the original search until a neighborhood is reused; extreme or
nonfinite inputs retain the original conversion/loop path. The result table
holds 32 KiB of payload per active pool, plus two 25-double candidate arrays and
metadata. Construction is lazy, and subsequent lookups allocate nothing. Public
stateless Voronoi calls retain their original implementation.

```sh
HEDRA_BIOME_QUERY_BENCHMARK=1 DOTNET_TieredCompilation=0 \
  DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~BiomeQueryTest|FullyQualifiedName~VoronoiQueryTest|FullyQualifiedName~FirstRandomSampleTest&FullyQualifiedName!~MeasureFirst'
```

`BIOME_QUERY_BENCH` measures 4,096 nearby or scattered lookups with preloaded
regions, including real Voronoi search and applicable palette interpolation.
`BIOME_MESH_BENCH` measures complete CPU terrain meshing at a real Voronoi
boundary in synthetic material, cave, and water chunks, with already-cached
interior material and cave chunks as controls. It includes color
queries, emission, water processing, normals, and applicable LOD simplification;
it excludes fixture creation, random reset, map clearing, final output disposal,
block generation, model loading, GPU work, and gameplay FPS. Both benchmarks
rotate frozen-original, previous, and current lookup implementations after four
warmups for fifteen samples, with reusable native arenas for meshing. Checks compare
49,200 positions across six seeds, cold region creation, concurrent
reads, world seed changes, palette mutation, nonfinite inputs, and four-region
averaging. Twelve complete mesh pairs at four LODs must preserve every stream
byte and the next random draw.
Direct Voronoi checks compare over 3.5 million double results, including coherent
and scattered coordinates, negative integer boundaries, midpoint ties and their
neighboring doubles, settings changes, signed zero, nonfinite values, cache
replacement, and revision wrap. The allocation check covers 65,536 lookups after
construction.

```sh
HEDRA_FIRST_RANDOM_BENCHMARK=1 HEDRA_STRUCTURE_MESH_BENCHMARK=1 \
  DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~FirstRandomSampleTest|FullyQualifiedName~StructureMeshAssemblyTest|FullyQualifiedName~MathExtensions.RandomTest'
```

`FIRST_RANDOM_BENCH` compares 8,192 seed/reset/first-read operations with direct
first-value calculation, after four warmups and fifteen alternating samples.
It uses the original generator as the reference and reports CPU time and managed
allocations. Tests derive the coefficients from the recurrence, track signed
overflow error terms, check the four exceptional seed boundaries and rounding
extrema, and compare float bits for 327,714 sequential/scattered seed cases.
The integer helper is checked against the original generator for 65,562 seeds
at eight bounds, including zero, one, and `int.MaxValue`, plus first-sample
rounding extrema from the symbolic recurrence.
Complete attachment checks also compare all stream bytes against the original
and the previous builder. These CPU timings do not establish world-loading time
or gameplay FPS.

Particle simulation compacts expired entries in one pass instead of repeatedly
shifting the remaining list. It retains the existing forward-removal successor
timing, particle order, and random-number consumption. Instance snapshots rent
reusable storage; each queued upload owns its snapshot until it completes.
Uploads use an explicit element count so spare rented capacity never reaches the
GPU. Failed uploads keep their snapshot for retry, and completed callbacks become
no-ops if the executor replays them after a later failure. Cleared queued work
becomes collectible.

Clock access caches each thread's registered `TimeProvider` reference in thread
storage. Frequent delta/accumulated-time reads no longer acquire the shared
registration lock. The provider's values stay live; registration, public
cross-thread lookup, missing-provider errors, pause behavior, and accumulated
time are retained. The registry only adds entries, so an existing provider
reference remains valid, including when a managed thread ID is reused.

```sh
HEDRA_TIME_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~TimeAccessTest|FullyQualifiedName~ParticleUpdateTest.CachedClock|FullyQualifiedName~ParticleUpdateTest.MeasureCompleteParticleTickWithCachedClock'
```

`TIME_ACCESS_BENCH` compares 98,304 clock property reads per worker with one,
two, or four persistent workers sharing the registry. Clocks change during the
loop, outputs must match, and warm reads allocate nothing. Wall timings include
the same worker synchronization in both variants. Four warmups precede fifteen
alternating samples. `TIME_PARTICLE_BENCH` isolates the clock change in a full
15,000-particle simulation/packing/upload tick, with six warmups and fifteen
alternating samples on managed and windowless native buffer backends. The frozen
particle reference has the same accepted compaction and buffer-pooling logic,
using the original clock lookup. Checks cover clock identity, live updates,
pausing, accumulation bits, independent threads, reused IDs, and 240 particle
ticks with matching state, random draws, and uploaded bytes. These CPU timings
exclude particle draws and do not establish gameplay FPS.

```sh
HEDRA_PARTICLE_BENCHMARK=1 HEDRA_GL_PARTICLE_BENCHMARK=1 \
  HEDRA_GL_PARTICLE_CHECK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~ParticleUpdateTest'
```

`PARTICLE_BENCH` includes the actual particle update, matrix/color packing,
render-thread queue consumption, and buffer upload. A frozen original particle
system supplies the reference. Synthetic systems contain 1,000 or 15,000 particles
with random rotation enabled and zero, alternating, or all initially expired
lifetimes. Each sample restores the same starting objects and random seed outside
timing. Six warmups precede fifteen alternating single-tick samples. The managed
backend performs no GPU work; the optional macOS CGL backend includes native
buffer submission CPU time, with GPU completion outside timing. No particles are
drawn, and these tests do not measure fill rate, overdraw, or gameplay FPS. Pool
warmup and growing upload backlogs can still allocate. Checks compare particle
state bits, random consumption, and uploaded rows, including delayed worker
snapshots, disposal, cleared queues, upload failures/replays, logical buffer
counts, and actual GPU buffer readback.

Animation and entity component dispatch have separate headless CPU checks:

```sh
HEDRA_ANIMATION_BENCHMARK=1 HEDRA_ENTITY_COMPONENT_BENCHMARK=1 \
  DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~AnimationPerformanceTest|FullyQualifiedName~AnimatorTest|FullyQualifiedName~EntityComponentDispatchTest'
```

`ANIMATION_BENCH` advances 64 synthetic actors with 24 or 64 bones. It includes
keyframe interpolation, smoothing, hierarchy and armature matrices, and animation
time/events. Frames advance continuously; the blend case starts a one-shot blend
and includes its completion. Rig construction, GPU work, model-buffer updates,
physics, and the game loop are excluded. Joint-name equality avoids dictionary
key boxing, fixed pose keys avoid copying large transform dictionaries each
frame, and armature matrices are calculated once per pose. A frozen animator
oracle checks matrix bits, timing, blending, mutable input poses, pauses, resets,
completion, and event order, including zero/negative/nonfinite transforms.

Animated models also retain one empty breadth-first traversal queue for joint
matrix packing. Queue capacity is reused, while joint membership and visit order
are read afresh on every call. Matrix multiplication order and zero-transform
fallback stay unchanged. Exclusive scratch ownership protects overlapping calls;
exceptions clear pending references before a queue is made available again.

Animator interpolation reads large `JointTransform` inputs by reference instead
of copying their cached matrices. The private smoothing poses keep every rig
key registered at construction, allowing their values to be read directly from
the dictionaries. Public by-value interpolation/equality methods and the vector,
quaternion, matrix, timing, and event arithmetic are unchanged.

```sh
HEDRA_ACTOR_ANIMATION_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~ActorAnimationTest'
```

This comparison uses the real wolf and warrior walk clips, fresh independent
rigs, and a frozen immediate-prior animator. Five warmups precede 21 alternating
samples of eight continuous frames. Construction, palette packing, graphics,
physics, and gameplay FPS are excluded. Pose matrix bits, animation time, events,
and live keyframe edits are checked over 240 ticks per rig. Both warmed variants
allocate zero bytes. The improvement is measured separately on the shipped
.NET 6 runtime, whose optimizer behaves differently from the installed .NET 9
runtime. Three packaged-runtime runs measured approximately 1.08× faster
animation: 128 wolf rigs fell from 0.865 to 0.800 ms per tick, and 128 warrior
rigs from 0.484 to 0.447 ms. These are animator-only gains against the immediate
prior implementation, not complete actor-frame speedups.

```sh
HEDRA_JOINT_PALETTE_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~JointMatrixPaletteTest'
```

`JOINT_PALETTE_BENCH` compares the frozen previous packing loop with the production
packer for 128 synthetic actors with 24, 64, or 128 joints. Four warmups precede
fifteen alternating samples of sixteen frames. Packing-only cases use a real
animated pose; combined cases include the same current animator on both sides,
with a separate 64-joint case that keeps blending active throughout timing.
Construction, initial capacity growth, graphics uploads, physics and gameplay FPS
are excluded. Serial warmed packing allocates zero bytes; overlapping calls may
allocate another scratch queue. Checks compare every matrix bit over 256 updates,
mutable topology, helper/shared/duplicate-index joints, exceptional values,
partial writes and recovery after invalid joints, simultaneous calls, and 240
animated ticks including pauses and blend completion.

`ENTITY_COMPONENT_BENCH` measures the two component-dispatch phases for 64
headless entities with lightweight counters. It excludes model, physics, AI, and
UI workload. Component snapshots are reused until membership changes; each active
dispatch keeps its original snapshot while callbacks can change the next phase's
membership. Checks cover registration events, reverse order, duplicate/removal
behavior, reentrant updates, exceptions, concurrent mutation, and release of
removed components. These timings and allocation counts do not establish gameplay
FPS or a whole-entity-update speedup.

Model groups update tint/alpha and propagate ten shared properties without
allocating captured delegates. Each operation reads the existing model-list
snapshot through a span. Registration continues to replace that private list;
the current pass keeps its members and the next pass observes callback changes.
Tint, base-tint, and alpha retain their separate passes, property access order,
per-model time reads, and interpolation arithmetic.

```sh
HEDRA_MODEL_GROUP_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~ModelGroupUpdateTest'
```

`MODEL_GROUP_BENCH` measures production group interpolation and optional position/
rotation propagation for 256 synthetic entities with 0, 1, 4, or 8 model parts.
Four warmups precede fifteen alternating frozen-original/current samples of eight
frames each. Construction and model registration are outside timing. Model parts
have managed property accessors; physics, skeletal animation, actual model
implementations, rendering, and gameplay FPS are excluded. Checks compare value
bits and accessor order across finite/nonfinite inputs, signed zero, pauses,
registration and root changes during callbacks, reentrant setters, null members,
and exceptions after partial writes. For nonempty groups, these changes remove
49,152 bytes per test frame for interpolation alone and 98,304 bytes with both transform setters,
without changing which properties are written.

Component searches keep the first-component fast path and cache later matches
and missing types in an immutable dictionary. Appending components invalidates
cached misses only when the new component matches; removal invalidates results
that reference the actual removed instance. Unrelated membership changes retain
the cache. First-match order, duplicate registrations, interface/base searches,
boxed value types, nullable searches, and registration-event order are preserved.
The first query for an uncached type allocates a replacement dictionary; warmed
queries and unrelated membership changes do not allocate for this search cache.

```sh
HEDRA_ENTITY_SEARCH_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~EntityComponentDispatchTest'
```

`ENTITY_SEARCH_BENCH` compares the original list scan with the cache using 2,048
lookups per synthetic frame over 64 entities,
evenly split between first, middle, last/interface, and missing-type searches.
It covers 8, 24, and 64 components and unrelated add/remove operations every frame
or every eighth frame. `ENTITY_FIRST_SEARCH_BENCH` compares the original list scan
with the cached implementation for first-component hits, with and without churn.
Both report warmed medians of fifteen samples of 128 frames and allocations;
construction, component behavior, physics, AI, rendering, and gameplay FPS are
excluded. Concurrent mutation/search and removed-object collection have checks.

The coroutine scheduler batches completed routines instead of shifting the live
suffix after every completion. Tail removals stay constant time, contiguous
completions use one range removal, and scattered completions use stable compaction.
Pending removals are applied before public count observations and reentrant
updates. Reverse callback order, queued factories, partial progress on exceptions,
clear/reentry behavior, and the existing no-Dispose removal policy have checks
against the frozen previous scheduler.

```sh
HEDRA_COROUTINE_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~CoroutineSchedulingTest|FullyQualifiedName~Handling.CoroutineTest'
```

`COROUTINE_BENCH` covers 256, 2,048 and 8,192 routines: no completions, an older
half completing, interleaved completions, all completing, a newer half completing,
and a single older completion. Registration and one initial yield occur before
timing. `TIMED_COMPONENT_BENCH` also runs the real `EntityComponentManager` timer,
ownership/removal and disposal paths, using up to 128 constructor-free entity
shells, counter components, and an equal number of surviving routines. Five warmups
precede 21 alternating samples. The CLI uses the installed runtime; each record
identifies its actual version.

Three process runs on the packaged Apple Silicon runtimes measured these stress
workloads (medians of warmed run medians):

| Workload | Runtime | Previous | Current |
| --- | --- | ---: | ---: |
| 8,192 routines, older half completes | .NET 6 | 2.274 ms | 0.024 ms |
| 8,192 routines, interleaved completions | .NET 6 | 1.033 ms | 0.083 ms |
| 4,096 timed components complete, 4,096 routines survive | .NET 6 | 2.531 ms | 0.375 ms |
| Same timed-component workload | .NET 10 | 2.458 ms | 0.310 ms |

Both versions allocate zero warmed managed bytes during these measured updates.
The component workload includes registration before timing and actual timer
completion/removal/disposal during timing; it excludes component gameplay effects,
physics, AI, world generation, rendering, and presentation. These are scheduler
stress results, not a whole-game 10× or 90 FPS claim. Both packaged runtime profiles
pass 524 regression checks and the 32 postprocessing configurations.

Adaptive combat AI keeps candidate attack indices in invocation-local storage,
using the stack for up to 64 templates and a returned integer-array lease for
larger sets. Filtering and subsequent range/cooldown checks avoid temporary LINQ
objects and arrays. Idle updates bypass the stack-storage helper. Selection keeps
the original Fisher–Yates calls and weighted chance arithmetic, including rereading
the global random generator after shuffling. Nested updates own separate storage.

```sh
HEDRA_ADAPTIVE_AI_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~AdaptiveAttackSelectionTest'
```

`ADAPTIVE_AI_BENCH` runs 128 actual adaptive behaviors with constructor-free
entity/quadruped shells. It covers 1, 4, 16 and 80 templates, close-target turning,
no targets, and all attacks cooling down. A zero timestep keeps candidate sets
stable and prevents animation dispatch. Five warmups precede 21 alternating
samples of eight updates; construction, validation and disposal are outside timing.
The benchmark excludes animation, navigation, physics, rendering and gameplay FPS.

Three process runs on each packaged runtime measured the four-template targeted
case below (medians of warmed run medians, time per batch of 128 updates):

| Runtime | Previous | Current | Previous allocation | Current allocation |
| --- | ---: | ---: | ---: | ---: |
| .NET 6.0.36 | 0.0302 ms | 0.0108 ms | 38,912 bytes | 0 bytes |
| .NET 10.0.13 | 0.0237 ms | 0.0093 ms | 27,648 bytes | 0 bytes |

The idle control remains allocation-free and below five microseconds for the
128-update batch on both runtimes. Thirty-three added checks cover frozen-update
traces/state, target mutations, exceptions, reentry, the stack/pool boundary,
nonzero timers, floating-point minimum semantics, weighted choices, and random
generator replacement during shuffling. Animation dispatch, attack construction
and cooldown-update bodies are unchanged. Both packaged profiles pass 557
regression checks and the 32 postprocessing configurations. These AI timings do
not establish an overall 10× improvement or 90 FPS in gameplay.

World radius queries reuse entity type selections until registered membership
changes. The public entity collection remains a read-only snapshot; invalidation
and snapshot publication share the registration lock, so a concurrent rebuild
cannot lose an add/remove notification. Each query reads current positions.
Structure candidates are captured in temporary pooled storage because the
structure collection exposes a mutable array. Entries are cleared and returned
even when a position getter throws. Result order, duplicate structures, strict
radius comparisons, and reentrant queries retain the original behavior. Value
type selections are rebuilt to avoid retaining an unboxed copy of a mutable
boxed entity.

```sh
HEDRA_RADIUS_QUERY_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~WorldRadiusQueryTest'
```

`RADIUS_QUERY_BENCH` alternates the original query algorithm and the optimized
query over the same world. It runs 64 queries per synthetic frame, with 512/2,048
entities and 128/512 structures, and reports medians of fifteen samples of 32
frames after warmup. Entity-only, shared-interface, and structure-only searches
are covered; shared-interface matches occur on every eighth entity/structure.
Positions move every frame. Churn cases also add/remove an entity every frame,
including snapshot/type-cache rebuilding in the timings. Both implementations
use the current public entity snapshot getter. Allocations include independently
owned result arrays and exclude construction and initial warmup; query result
counts must match. Regression checks compare complete ordered results, moving
objects, nulls, duplicates, nonfinite radii/positions, registration, public array
edits, nested queries, concurrent membership changes, and object release. This
benchmark excludes AI behavior, physics, rendering, and gameplay FPS.

Target selection, background entity updates, and the local player's entity draw
loop read the built-in world's immutable membership array through an internal
`ReadOnlySpan<IEntity>`. Each call retains its original snapshot across callbacks
and nested calls. Custom world providers still receive a copied snapshot because
their read-only collections may wrap mutable lists. Mob targeting also calls the
explicit empty-ignore overload instead of recursively calling its public method.

```sh
HEDRA_ENTITY_SCAN_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~EntitySnapshotScanTest'
```

`ENTITY_TARGET_BENCH` measures 64 searches per synthetic frame over 128, 512, or
2,048 entities. The frozen baseline is the original protected search algorithm;
the public method's recursion is a separate correctness fix. Scenario 0 accepts
the first candidate in reverse order; scenario 1 scans all out-of-radius entities;
scenario 2 scans all in-radius static entities. Churn cases add/remove an entity
every frame and include membership snapshot rebuilding. `ENTITY_UPDATE_SCAN_BENCH`
calls the real background update dispatch with lightweight entity counters. Both
alternate the original and optimized paths and report fifteen-sample medians of
64 frames after warmup, with allocations. Construction, actual AI/component
work, native physics, rasterization, and gameplay FPS are excluded. Correctness
checks cover targeting flags, strict planar radius, ignores, reverse selection,
membership mutations, reentrancy, pause/loading/range rules, companion/player
exclusions, custom providers, and the actual local-player draw dispatch using
headless dependencies. The draw checks do not measure GPU performance.

Navigation retains breadth-first search and adjacency insertion order. Unshared
graphs use pooled integer queues, parent indices, and visited generations instead
of hashing waypoint positions for every traversed edge. Original waypoint values
are retained for path output, including float bits. Copy shares the complete graph
state; Clone shares neighbor sets as before and uses dictionary searches so that
later alias edits, including neighbors absent from a clone's vertex dictionary,
retain their original behavior. Public vertex/adjacency/path arrays remain owned
by their callers. Nearest-point searches reuse an internal vertex snapshot.

Grid rebuilding registers vertices in the original order, then links them in the
original edge order using indices when cells are unique and Clear left an empty
graph. Collapsed/duplicate cells and custom Clear overrides retain ordinary edge
insertion. Small unshared neighbor sets are reused on Clear; shared sets and large
dense sets are excluded from reuse. Blocked-cell filtering and path tie breaking
remain unchanged.

```sh
HEDRA_NAVIGATION_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~WaypointSearchTest|FullyQualifiedName~WaypointGraphBuilderTest'
```

`NAVIGATION_BENCH` alternates the frozen original graph/grid and the optimized
versions for 32 complete navigation queries per synthetic frame. A query finds
both nearest endpoints, searches the graph, and projects the path to Vector2 as
TraverseBehaviour does. It reports fifteen-sample medians of four frames after
warmup for 16×16 and 32×32 grids. Lifecycle 0 reuses a grid, 1 rebuilds before every
query, 2 constructs a fresh grid and rebuilds every query, 3 clones a graph every
query, 4 reuses a grid with blocked cells, and 5 rebuilds and blocks cells every
query. Initial setup is excluded except for the fresh-grid lifecycle. Rebuild
and blocked cases include topology updates but exclude the native collision
tests that decide which cells to block. Counts must match the frozen oracle.
These CPU timings exclude movement, other AI behavior, rendering and gameplay
FPS. Independent regression checks compare complete path float bits, adjacency
order, disconnected graphs, rebuild/relink sequences, duplicate/collapsed cells,
nonfinite points, public array ownership, copy/clone aliases, custom Clear and
filter callbacks, concurrent read-only searches, and visited-generation rollover.

Graphs containing keys that are unequal to themselves use the dictionary search
path. This matters for NaN coordinates on .NET 6: failed edge insertion retains
the original partial mutation and exception behavior. Invalid grid coordinates
also retain the original one-pass registration/link order on that runtime.
Ordinary finite grids keep indexed rebuilding and search. Both .NET 6 and .NET 9
checks cover these differences and recovery after clearing/rebuilding.

Navigation collision sampling uses a reusable any-hit Bullet callback. It excludes
the querying actor's body and sensor before geometry tests and stops traversal
after the first foreign blocker. The nine vertical probe positions, their order,
live hitbox bounds, collision groups and masks remain unchanged. This avoids
building four native hit arrays and allocating a LINQ predicate/enumerator for
each ray. Other raycast users retain their existing callbacks.

```sh
HEDRA_NAVIGATION_COLLISION_BENCHMARK=1 DOTNET_TieredCompilation=0 \
  DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~NavigationCollisionTest'
```

`NAVIGATION_COLLISION_BENCH` compares a frozen pre-change collision sampler with
the production sampler in the same native Bullet world. Four warmups precede
fifteen alternating samples of four complete 16×16 collision grids. Scenes cover
clear cells, sparse mixed shapes, blocked cells and a localized cluster of 128
overlapping blockers. Scene construction and body activation are outside timing.
Checks compare collision decisions for boxes, spheres, compound shapes and
triangle meshes, moved/resized hitboxes, each individual probe, self/sensor
exclusion, foreign sensors, group/mask combinations, and removal/reuse. These
timings include native ray tests and exclude graph construction/search, physics
stepping, other AI work, rendering and gameplay FPS.

Frustum GJK checks keep their simplex and search direction on the calling stack.
Only Minkowski support points are copied between simplex vertices; the unused
original support-pair fields and the global simplex cache lock are removed from
this path. Simplex updates use direct dispatch instead of delegates. Bounding
box corners are also stored on the stack, so concurrent read-only checks no
longer share mutable simplex/direction or box buffers. Corner ordering, support
tie breaking, arithmetic, and the ten-iteration limit are retained. Matrix
updates still belong to the normal render-pass setup.

```sh
HEDRA_CULLING_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~FrustumCullingTest'
```

`CULLING_BENCH` alternates frozen original and optimized checks over 4,096 boxes
per synthetic frame. It reports fifteen-sample medians of sixteen frames after
warmup and allocations. Cases include mixed, mostly visible, and behind-camera
boxes; translated perspective and orthographic cameras; and moving-camera
matrix rebuilding. Accepted totals must match. Independent checks compare each
decision over changing camera matrices, extreme/nonfinite and inverted bounds,
arbitrary point sets, support ties, empty/null arrays, and concurrent read-only
checks. Corner float bits are compared separately. This CPU benchmark excludes
draw submission, rasterization, GPU time, and gameplay FPS.

Terrain draw batches contain only visible nonzero commands, in their existing
sorted order. Only the prefix returned by `WorldBuffer.BuildCounts` is active;
unused array capacity is ignored. Sparse visibility uses a cached command index
and sorts matches by their existing rank; dense visibility and custom key
comparers retain the membership scan. Uploads invalidate the index, removals
remove both command views, and both discard paths clear command metadata. Scratch
entries are cleared even on failure so removed commands are not retained.
The GL backend pins the offset array directly instead of copying its entire
capacity to the stack. The native API and compatibility draw loop receive the
same active prefix. The normal buffer-balancer loop avoids a per-call closure.

```sh
HEDRA_DRAW_COMMAND_BENCHMARK=1 HEDRA_GL_DRAW_CHECK=1 HEDRA_GL_DRAW_BENCHMARK=1 \
  DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~WorldDrawCommandsTest|FullyQualifiedName~WorldDrawGpuTest'
```

`DRAW_COMMAND_BENCH` measures nine CPU command-building batches per synthetic
frame over 512 or 2,048 registered commands with empty, sparse, half, or full
visibility. The larger case is a stress test beyond the current built-in array
capacity. It alternates the original zero-filled list builder with the compact
builder and reports fifteen-sample medians of 256 frames and allocations after
warmup. `GL_DRAW_COMMAND_BENCH` measures nine prepared batches over 1,024 commands
using the real GLProvider in a macOS windowless CGL context, for native multidraw
and the compatibility draw loop. CPU submission time excludes the completed-query
wait; GL elapsed time is reported separately. Command preparation is excluded
from this native measurement. These are synthetic triangle batches with a simple
shader, not terrain shading, scene rendering, or gameplay FPS.

`HEDRA_GL_DRAW_CHECK=1` compares complete RGBA8 images for 40 combinations of
visibility, depth, blending, and submission path, including reversed command
order and poisoned unused array tails. Another check submits one command with a
million-entry offset capacity, without a large stack copy. CPU checks cover
ordered prefixes, mutable command data, custom key comparison, NaN keys, upload
replacement and resorting, removal/discard, normal/shadow dispatch, small output
arrays, and release of commands after successful and failed builds. Initial
index/scratch creation is outside warmed timings; rebuilding after uploads still
incurs that work when sparse visibility is next used.

Mesh-buffer cache keys copy numeric/vector payloads directly instead of
marshaling and boxing each vertex. Buffer construction computes each key once
for either lookup or creation. SHA256 covers the initialized payload and all
four upload settings; unused capacity in a rented scratch array cannot change
sharing. Bool, char, and custom struct layouts retain the original marshaler.
A reverse key index removes whole-cache scans on a buffer's first update or last
release. Shared buffers retain copy-on-write updates and reference-counted
deletion.

```sh
HEDRA_BUFFER_CACHE_BENCHMARK=1 HEDRA_GL_BUFFER_CACHE_BENCHMARK=1 \
  HEDRA_GL_BUFFER_CACHE_CHECK=1 DOTNET_TieredCompilation=0 \
  DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~BufferCacheTest'
```

`BUFFER_HASH_BENCH` measures keys for empty, 256-vertex, and 16,384-vertex arrays
against the frozen original cache. `BUFFER_LIFECYCLE_BENCH` times first updates
or final releases over 128 or 2,048 cached buffers with a managed no-op backend.
`MESH_BUFFER_BENCH` includes key lookups, misses, actual uploads, sharing, and
release for three synthetic meshes with positions, normals, colors, and indices.
Both versions create ten underlying buffers per batch; index buffers are shared.
It reports CPU time and allocations with a managed backend and, optionally, the
real macOS GL provider in a windowless CGL context. Four warmups precede fifteen
alternating samples of four completed CPU batches. Native GPU completion happens
outside timing. No drawing, rasterization, scene generation, or gameplay FPS is
measured. Checks compare keys against independently marshaled bytes, poison spare
pool capacity, compare mixed lifecycles with the reference, and read back actual
GPU buffer bytes after sharing, copy-on-write, and storage resizing.

Bone matrices use one array upload per actor on providers implementing
`IMatrixArrayGLProvider`; other providers keep individual uniform locations and
scalar uploads. Typed matrix state is retained without boxing during submission.
Diagnostic getters still return independent boxed snapshots, and partial writes
keep untouched array elements. The upload preserves the existing matrix memory
order and transpose flag, using the standard
[OpenGL matrix-array API](https://registry.khronos.org/OpenGL-Refpages/gl4/html/glUniform.xhtml).

```sh
HEDRA_UNIFORM_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~UniformUploadTest'
```

`UNIFORM_BENCH` measures managed submission for 64 actors with 24 or 64 bones,
including allocations and scalar/bulk backend call counts. Its recording backend
does not measure a graphics driver. On macOS, add `HEDRA_GL_UNIFORM_CHECK=1` and
`HEDRA_GL_UNIFORM_BENCHMARK=1` for the real `GLProvider` with a windowless CGL
context. This creates no game or window. Driver readback compares all 1,024 float
values and partial writes against scalar submission; alternating warmed timings
include managed preparation and driver calls. No drawing, rasterization, GPU
frame time, or gameplay FPS is included. Generic arrays, mat3 uploads, inactive
first elements, fallback providers, getter ownership, and oversize errors also
have regression checks.

Shader binds reuse camera uniforms until the renderer's camera matrix version
changes. Each program compares changed matrices by float bits, preserving signed
zero and NaN payloads. Typed values avoid boxing during camera submission.
Explicit shader uniform overrides, provider changes, and shader rebuilds
invalidate the cache; failed initial uploads are retried.

```sh
HEDRA_CAMERA_UNIFORM_BENCHMARK=1 HEDRA_GL_CAMERA_BENCHMARK=1 \
  HEDRA_GL_UNIFORM_CHECK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~UniformUploadTest'
```

`CAMERA_UNIFORM_BENCH` measures 1024 binds per frame over 4 or 16 programs,
grouped by program or interleaved, with constant or changing projection data.
It reports a warmed median of fifteen samples of sixteen frames, allocations,
and recording-backend upload counts. The optional macOS native backend includes
real shader/program driver calls in a windowless CGL context. It performs no
draws and does not measure GPU frame time or gameplay FPS. Native uniform-state
readback, public renderer updates, explicit overrides, reloads, provider switches,
inactive uniforms, and upload failures have separate checks.

Object, animated-model, terrain, and water draw setup uses `Shader.SetUniform`
for individual value uniforms. This path retains typed values without boxing and
skips driver uploads only when their bits and provider are unchanged. Signed zero
and NaN payload changes remain distinct. Legacy indexer writes invalidate the
typed value cache; shader reloads and provider changes also force fresh uploads.
Failures remain dirty and retry. Diagnostic getters return owned boxed snapshots.
The object indexer retains its previous assignment and array-upload behavior.

```sh
HEDRA_VALUE_UNIFORM_BENCHMARK=1 HEDRA_GL_VALUE_UNIFORM_BENCHMARK=1 \
  HEDRA_GL_VALUE_UNIFORM_CHECK=1 DOTNET_TieredCompilation=0 \
  DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~UniformUploadTest'
```

`VALUE_UNIFORM_BENCH` compares the existing object indexer with typed submission
for 1,024 synthetic objects and ten assignments per object: integers, bools,
floats, doubles, vectors, and matrices. Three patterns cover shared values with
two changing frame values, one alternating object flag, and values changing on
each object. Four warmups precede fifteen samples of sixteen frames, alternating
the two paths with caches populated before timing. Managed checks report exact
backend-call counts and allocation sizes. The optional macOS CGL backend measures
managed preparation plus driver CPU submission; it performs no draws and does
not measure GPU frame time or gameplay FPS. Driver readback checks every value
type against the existing indexer, including signed zero and NaN values. Separate
checks cover multi-object/frame sequences, old/new API mixing, snapshots,
provider changes, shader reloads, camera overrides, failures, and type errors.

Light-buffer packing uses stack storage and direct copies of the explicit
32-byte light layout. Typed equality avoids boxing the light and object uniform
buffer structs. Light-list membership and color snapshots share a lock; the
public `Lights` getter still returns an owned array, and background updates read
the current state when their queued render-thread callback runs.

```sh
HEDRA_LIGHT_BENCHMARK=1 HEDRA_GL_LIGHT_CHECK=1 DOTNET_TieredCompilation=0 \
  DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~LightUploadTest'
```

`LIGHT_BENCH` measures the public light-update path with 0 or 32 lights and
changed/unchanged data on a recording backend. `OBJECT_UBO_BENCH` measures 1024
object uniform-buffer updates. Both report managed CPU time, allocations, and
buffer upload counts, excluding driver work and GPU rendering. Frozen packing
and equality oracles cover every light byte, inactive slots, padding, nonfinite
values, object fields, and the original generic UBO equality rules. Checks also
cover concurrent reservations, owned snapshots, removal, and queued updates.
On macOS, `GL_LIGHT_CHECK` reads the actual driver buffer after updates with
32, 31, 1, and 0 lights in a windowless CGL context. These checks and benchmarks
do not establish gameplay FPS.

The terrain fragment shader skips shadow-map filtering when its interpolated
shadow fade is exactly zero. At qualities 2 and 3, it also groups each 3x3 grid
of linear depth comparisons into four weighted linear comparisons. Each axis
has weights `(1-f, 1, 1, f)`; pairing adjacent weights preserves the filter's
support with two samples per axis. All four Poisson offsets remain, reducing
the full filter from 36 texture reads to 16. Quality 1 retains its four reads.
Map resolution, depth bias, comparison mode, and shadow fade stay the same.
Floating-point and hardware sampling rounding can differ.

The following macOS checks use a windowless CGL context:

```sh
HEDRA_GL_SHADOW_CHECK=1 HEDRA_GL_GROUPED_SHADOW_CHECK=1 \
  HEDRA_GL_GROUPED_SHADOW_BENCHMARK=1 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~TerrainShadowShaderTest.ShadowFadePreserves|FullyQualifiedName~GroupedShadowShaderTest'
```

`GL_SHADOW_CHECK` isolates the earlier zero-fade change between two frozen
fragment shaders. It compares every float bit in three RGBA32F targets across
shadow qualities, disabled shadows, dithering, zero/tiny/partial/full fades, and
mixed geometry with fade boundaries inside fragment quads. It also verifies
that shadows affect the reference image and the geometry covers the target.
`GL_GROUPED_SHADOW_CHECK` compares the current production fragment shader with
the frozen shader before grouping. Its 231 image pairs cover those fade cases,
six depth patterns (coarse and single-texel edges, random depths, fully lit,
fully occluded, and a depth ramp), subtexel translations, and clamped map borders.
Output sizes range from 1x1 through 1920x1080, including odd dimensions, and
depth map sizes range from 128 through the production maximum of 4096. Position
and normal targets must match bit for bit; finite color channels must differ by
no more than 0.001 in these fixtures. The largest observed color difference on
Apple M2 Pro was 0.000433, about 0.11 of an 8-bit color step. The test also links
the production vertex/fragment interface and checks copied and packed shaders.

`GL_GROUPED_SHADOW_BENCH` uses 1,048,576 pixels, synthetic geometry, a 1024, 2048,
or 4096 pixel depth comparison map, and the complete terrain fragment shader.
OpenGL elapsed time queries measure each completed draw separately, with alternating variants,
six warmup samples, and fifteen measured samples of eight draws each. Repeated
draws submitted before synchronization gave misleading results on the tile GPU
and are excluded from these reported timings. These isolated draw timings do not
measure scene rendering, the shadow-map pass, world generation, or gameplay FPS.
The source checkout must be present to load shaders and the frozen reference.

Object-mesh outlines branch before surface shading. Their output already
replaces the surface color and writes zero position/normal targets, so outlined
fragments can skip noise, shadow, gamma, and fog-color calculations. Visibility
and dither discards remain before the branch, and normal shading retains its
existing arithmetic. The animated-model shader is unchanged and is included as
a control.

```sh
HEDRA_GL_MODEL_OUTLINE_CHECK=1 HEDRA_GL_MODEL_OUTLINE_BENCHMARK=1 \
  DOTNET_ROLL_FORWARD=Major dotnet test HedraTests/HedraTests.csproj -c Release \
  -p:Platform=AnyCPU --filter 'FullyQualifiedName~ModelOutlineShaderTest'
```

`MODEL_OUTLINE_CHECK` compares 408 image pairs in three RGBA32F targets, requiring
every float bit to match. It covers normal/outline draws, three view matrices,
tiny/odd/1080p outputs, fog, dither, disabled noise/shadows, SSAO masking,
transparency, and discard boundaries. Checks also link each production vertex/
fragment pair and compare copied/packed shader sources. `MODEL_OUTLINE_BENCH`
uses 1,048,576 pixels and either two or 32,768 triangles. Six warmups precede
fifteen alternating samples of eight individually completed OpenGL elapsed-time
queries. Synthetic vertex inputs isolate the complete fragment pass; production
vertex lighting/skinning, scene submission, and gameplay FPS are excluded.
Absolute timings vary; normal paths and the unchanged animated shader provide
controls. Moving the normal matrix into a flat vertex output was rejected after
dense geometry slowed down; the production camera-matrix interface is unchanged.

SSAO keeps its full-resolution 64-sample kernel. A same-size R32F depth copy
supplies its repeated depth lookups, and the grayscale AO target is also R32F.
The composite groups the original 4x4 box filter into four linear samples,
preserving its footprint at matching source/destination pixel centers. Grouped
addition can change floating-point rounding; it does not reduce filter support,
kernel samples, or render resolution. The depth copy is included in the complete
SSAO timing below.

```sh
HEDRA_GL_SSAO_CHECK=1 HEDRA_GL_SSAO_BENCHMARK=1 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~SsaoShaderTest'
```

`GL_SSAO_BENCH` uses the production vertex/fragment shaders, frozen original
kernels, and synthetic view-space geometry at distances 6, 32, and 128. Elapsed
GPU queries cover each completed 1920x1080 sequence, alternating the original,
grouped filter, scalar AO target, and scalar depth-copy variants. Each run uses
six warmup samples and fifteen measured samples of four sequences. Checks compare
every AO float bit, depth filtering at fractional offsets and repeating edges,
and composite errors across constant, impulse, checkerboard, and random inputs,
including tiny, odd-sized, and full HD targets. The composite error limit is
0.000001 with input colors up to 2. An additional check reads the built shader
archive to verify the new shader ships. This windowless workload excludes scene
geometry rendering, reflections, bloom, display presentation, and gameplay FPS.
It applies when SSAO is enabled; SSAO is disabled by default.

The kernel also skips pixels explicitly marked as sky by `SkyGradient.frag`:
negative position alpha plus exactly zero position and normal vectors. It
returns unoccluded AO for those pixels. Water flags are checked first, and
filtered sky/geometry boundary pixels retain the full 64-sample kernel. Tests
compare AO float bits against the frozen immediate-prior shader for full sky,
bands, checkerboards, thin columns, and water flags on tiny, odd-sized, and
512×512 targets. The ordinary surface control showed no measurable slowdown;
the isolated full-sky depth-copy/kernel workload was about 4.1× faster on the
M2 Pro. This is a sky-heavy control, not a whole-game speedup.

Screen space reflections skip ray marching when the Fresnel blend weight is
zero, because those pixels select only the water color. Contributing reflections
retain the original 30 ray steps, five binary-search steps, resolution, jitter,
and final blend. No additional render target or depth-copy pass is needed.

```sh
HEDRA_GL_SSR_CHECK=1 HEDRA_GL_SSR_BENCHMARK=1 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~SsrShaderTest'
```

`GL_SSR_CHECK` compares the production shader against the frozen original shader
in the production RGBA8 output format. It covers nine synthetic normal/mask
patterns and three view matrices at seven target sizes, including tiny, odd-sized,
and full HD buffers. Inputs exercise both sides of the Fresnel clamp boundary,
mixed fragment quads, tilted normals, sparse water, discarded non-water pixels,
varying color alpha, and repeating texture edges. A separate check verifies that
the built shader archive contains the current shader sources.

`GL_SSR_BENCH` times completed 1920x1080 draws with GPU elapsed-time queries,
alternating the original and production shaders after four warmups. Fifteen
samples each average four completed draws. The three synthetic workloads use
contributing reflections, zero-weight reflections, and a checkerboard mixture;
timings depend heavily on the fraction of rays skipped. This windowless check
excludes water geometry, other postprocessing, simulation, presentation, and
gameplay FPS. The change applies when screen space reflections are enabled.

SSAO screen blur writes its vertical pass directly to the destination through a
reusable scratch target, saving one full-screen copy. Ordinary blur keeps its
simpler shaders and uses scratch storage when its captured input is frozen. The
ordinary menu path skips four bloom draws whose input was a cleared black image.
SSAO effects handle their orientation in the shaders, saving two more copies for darkening, underwater,
or blur. The shaders retain the original blur taps, output-alpha behavior, and
fixed GUI edge clamps. Bloom uses explicit texture bindings and waits for this
frame's SSAO effect output, avoiding stale results when effects change. Blur
preserves its source so a frozen menu background does not become progressively
blurrier.

The actual production postprocessing code can be checked on macOS without
starting the game or creating a window:

```sh
HEDRA_GL_FRAME_BENCHMARK=1 DOTNET_ROLL_FORWARD=Major \
  dotnet run --project utilities/FramePipelineCheck/FramePipelineCheck.csproj \
  -c Release -p:Platform=AnyCPU -- "$PWD" 1920 1080
```

The separate process owns a windowless CGL context and redirects framebuffer zero
to an offscreen target. It invokes `MainFBO.Draw`, real shaders, FBOs, textures,
and the UI quad renderer, checking GL errors after each forwarded API call.
Synthetic color/position/normal textures replace scene geometry; strict camera,
player, and empty-world stubs cover the underwater branch. Thirty-two combinations
cover SSAO, bloom, FXAA, darkening, blur, and underwater effects, including alpha,
effect transitions, and frozen frames. The reference uses a frozen draw sequence
and pre-fusion blur/underwater shaders; bloom's binding fix is shared.

Before FXAA, RGB differences are limited to one 8-bit step. FXAA can amplify a
few border differences at branch thresholds; the check records maximum, mean,
RMS, affected-component counts, and interior errors, with a strict whole-image
error bound. PNG comparisons and logs are saved under
`.macos-build/validation/frame-pipeline-WIDTHxHEIGHT`. This checks an opaque
display image; FXAA output alpha differences are reported separately.

`FRAME_GPU_BENCH` compiles the GL calls emitted by a warmed production frame into
direct-call delegates, verifies replay readback against that frame, and times
completed replays with GPU elapsed-time queries. Source restoration happens
outside timing. Six warmups precede fifteen samples of four frames, alternating
reference/current variants. This avoids reflection/error-check overhead inside
timed frames. It excludes scene rendering, simulation, display presentation, and
gameplay FPS. `HEDRA_GL_FRAME_ONLY_BENCHMARK=1` skips the 32-way color comparison
for repeat timing runs; transition/frozen-frame and replay checks still run.

The broader world rendering probe draws 49 repeated production terrain/water
meshes, 196 real pine assets, and the production sky gradient using
`WorldRenderer`, `WorldBuffer`, and `MainFBO`. It runs without a window on the
app's shipped runtime and packed shaders:

```sh
./scripts/check-world-frame-macos.sh 1920 1080
./scripts/check-world-frame-macos.sh 3840 2160
```

An optional third argument selects another macOS app bundle. The script clones
the bundle, adds missing fixture dependencies to the clone, and removes it on
exit. It preserves the packaged game assemblies, native libraries, and .NET
runtime. Eight combinations isolate terrain, vegetation, water, and
postprocessing. Water is measured with SSAO because the production non-SSAO
path binds texture zero for depth. Shadows, SSR, bloom, and FXAA are disabled.
The scene repeats one generated tile; it does not simulate a streamed world.

GL errors are checked during warmup, water texture uploads are validated, and
the timed provider must reproduce the checked image exactly. Timing uses the
production GL provider with framebuffer-zero redirection, avoiding the
reflection-based validation proxy. Twenty-one samples report median CPU
submission, GPU elapsed time, completed-frame time, and completed-frame p95.
The report and images are written to
`.macos-build/validation/frame-pipeline-WIDTHxHEIGHT/world-frame-report.json`.
The driver can log an incomplete sampler for the GUI's zero additive texture;
the probe checks GL errors and final output separately.

Before the sky skip optimization, on the Apple M2 Pro with the shipped .NET
6.0.36 runtime, this fixed 427,182
triangle scene took approximately 5.8 ms at 1920×1080 and 17.9 ms at 3840×2160
with SSAO, water, and final composition. Corresponding GPU times were 4.8 ms
and 14.9 ms. These are current-renderer measurements, not speedup claims or
gameplay FPS: world generation, culling, actors, physics, AI, menu UI, and
presentation are excluded. The 4K GPU result alone exceeds a 90 FPS frame's
11.1 ms budget, identifying resolution-dependent postprocessing as a remaining
bottleneck. The original 32-case frame regression remains a separate check.

The world probe also supports real animated actors:

```sh
HEDRA_WORLD_ACTORS=1 DOTNET_TieredCompilation=0 ./scripts/check-world-frame-macos.sh 1920 1080
HEDRA_WORLD_ACTORS=1 DOTNET_TieredCompilation=0 ./scripts/check-world-frame-macos.sh 3840 2160
```

It loads the packed wolf model and walk clip, then runs the production animator,
joint palette, VBOs, shaders and `AnimatedModel.DrawModel` together with terrain,
pines, sky and optional SSAO. Sixteen configurations cover 0/16/64/128 actors,
static/advancing animation and SSAO off/on. Actors occupy a fixed grid above the
terrain. CPU animation, CPU draw submission, GPU elapsed time, completed-frame
median/p95 and managed allocations are reported separately. Fixed typed scene
providers avoid the per-getter allocations of .NET 6 `DispatchProxy`; actor and
no-actor cases can therefore be compared without attributing fixture overhead
to the game. Checked/direct providers must produce identical frozen-pose images,
and advancing animation must visibly change the result. Loading and VBO setup
are excluded. Reports and images are written beside the world report as
`actor-frame-report.json`. This is an animation/render workload, excluding entity
AI, physics, culling, streaming, menus, disabled effects and presentation.

With 128 walking wolves and SSAO on, three runs on the M2 Pro's shipped .NET 6
runtime measured about 5.85 ms per completed controlled frame at 1080p and
15.39 ms at 4K. Animation took roughly 1.0 ms; 4K GPU time was about 11.09 ms.
Managed allocation stayed constant as actors were added. These results identify
the remaining 4K GPU budget constraint; they do not establish playable-game FPS.

The optional .NET 10 profile can run this same probe by selecting its bundle:

```sh
HEDRA_WORLD_ACTORS=1 DOTNET_TieredCompilation=0 ./scripts/check-world-frame-macos.sh 1920 1080 ".macos-build/Project Hedra .NET10.app"
HEDRA_WORLD_ACTORS=1 DOTNET_TieredCompilation=0 ./scripts/check-world-frame-macos.sh 3840 2160 ".macos-build/Project Hedra .NET10.app"
```

Three alternating runs on the M2 Pro compared the same Release source under
packaged runtimes 6.0.36 and 10.0.13, with tiered compilation disabled for both.
Values below are medians of three warmed run medians. The native libraries and
`generation.bin` were byte-identical, and both bundles passed 497 regression
checks with zero failures or skips, plus the 32 postprocessing configurations.

| Workload | .NET 6 | .NET 10 | Speedup |
| --- | ---: | ---: | ---: |
| CPU animation, 128 wolves | 0.818 ms | 0.420 ms | 1.95× |
| Block generation, seed 43, real OpenSimplex noise | 3.502 ms | 3.172 ms | 1.10× |
| Completed 1080p frame, 128 walking wolves, SSAO | 5.844 ms | 5.001 ms | 1.17× |
| Completed 4K frame, 128 walking wolves, SSAO | 15.412 ms | 14.541 ms | 1.06× |

Collision meshing alone improved 1.17–1.22×; including native Bullet BVH creation
reduced the gain to 1.02–1.04×. The block benchmark excludes other world-building
phases. Frame measurements retain the probe's simulation, effects and presentation
exclusions above; per-runtime image checks pass, without a cross-runtime image
identity claim. This does not establish an overall 10× improvement or 90 FPS in
gameplay. The 4K controlled workload still exceeds that frame budget.

The sky optimization can be compared directly against its frozen immediate
predecessor using the same generated meshes, buffers, shaders, and frame code:

```sh
HEDRA_WORLD_COMPARE_SSAO_SKY=1 ./scripts/check-world-frame-macos.sh 1920 1080
HEDRA_WORLD_COMPARE_SSAO_SKY=1 ./scripts/check-world-frame-macos.sh 3840 2160
```

The selected bundle must contain the current shader. This mode alternates
21 timed samples after warmup and compares every final image float before and
after timing, with both shader variants and both checked/direct providers.
Three independent runs on the shipped runtime measured the dry scene's GPU
time at about 3.88 → 3.06 ms at 1080p and 13.82 → 10.64 ms at 4K, approximately
1.27× and 1.30× faster. Completed render time at 4K fell from 16.69 to 13.52 ms;
that remains above the 11.1 ms budget for 90 FPS.

The production water pass samples an attached position texture while writing
to it. To provide identical SSAO inputs, the water case captures that pass once
and measures postprocessing separately. Its GPU time fell from approximately
2.75 to 1.94 ms at 1080p and 11.32 to 8.13 ms at 4K; these figures exclude scene
draws and must not be reported as complete water-frame speedups. Both cases
produce identical checked image floats. Reports are written beside the regular
world report as `world-sky-guard-report.json`. The usual exclusions for
simulation, streaming, disabled effects, and presentation still apply.

For draw-level GPU cost attribution on that fixed dry scene, run:

```sh
HEDRA_WORLD_PROFILE_PASSES=1 ./scripts/check-world-frame-macos.sh 3840 2160
```

`world-pass-profile.json` records timer queries around individual draws, replaying
captured production GL calls and verifying the final image floats. Query boundaries
can change driver scheduling and batching; small draws can report zero. Use these
numbers to locate costs, not as additive whole-frame timings or gameplay FPS.

Both SSAO shaders output alpha one, so their full-screen passes now disable
blending. The renderer's capability cache also removes two unnecessary GL state
changes. Compare this with the immediate prior blend state using:

```sh
HEDRA_WORLD_COMPARE_OPAQUE_BLEND=1 DOTNET_TieredCompilation=0 ./scripts/check-world-frame-macos.sh 3840 2160
```

The probe restores blending just before the reference kernel draw, verifies the
packaged path's actual GL state during warmup, and checks all three G-buffer
attachments plus the final image. Three alternating runs on the packaged .NET
6 runtime measured 4K GPU time at about 10.638 → 10.550 ms, roughly 0.8% faster,
with identical image floats. This is a small state cleanup, without a graphics
quality change; the controlled frame still exceeds the 90 FPS budget.

SSAO now obtains view-space depth from geometry rendering. Each of the eleven
position-writing fragment shaders mirrors position Z and source alpha to a shared
RG32F target. The existing depth framebuffer owns that texture; the geometry
framebuffer borrows it, preserving texture ownership and texture count. The
kernel's 64 samples, noise, radius, bias and filtering remain unchanged. The
normal path skips the separate full-screen depth extraction pass.

RG32F retains vector blend rounding, including partial model opacity. A scalar
R32F prototype differed by one ULP in two blended model cases and was replaced.
The chosen format costs one extra float per pixel versus the prior R32F depth
texture: about 7.9 MiB at 1080p or 31.6 MiB at 4K. Borrowed clears copy the current
blue clear component into depth red, including nonsymmetric and clamped clear
colors. The GL provider caches the effective clear value when its requested value
changes. Disposed framebuffers suppress finalization after releasing resources.

`DeferredDepthTest` compares all original target bits against eleven frozen
fragment sources across material/opacity/outline/discard cases, with and without
layered source-alpha blending. A separate randomized layered-blend case checks
large positive/negative depths and varying opacity. Four framebuffer sizes verify
blue clears, independent ownership and unchanged texture allocation count. Both
packaged runtimes pass 602 regression checks, 70 shader archive checks, scripting
checks and 32 postprocessing configurations with transition/frozen-frame checks.

Compare the packaged path with the original three-target geometry plus R32F copy:

```sh
HEDRA_WORLD_COMPARE_DEPTH_MRT=1 DOTNET_TieredCompilation=0 \
  ./scripts/check-world-frame-macos.sh 3840 2160
```

The probe uses identical scene inputs and alternates direct RG32F depth against
a separate R32F reference owner. It verifies final image floats, depth values and
the original three G-buffer hashes before and after timing. The dry case measures
full fixed terrain/pine rendering; the water case measures postprocessing on one
captured production G-buffer. Frozen walking poses for 128 real wolves can be
included in the full scene comparison with:

```sh
HEDRA_WORLD_ACTORS=1 HEDRA_WORLD_COMPARE_DEPTH_ACTORS=1 DOTNET_TieredCompilation=0 \
  ./scripts/check-world-frame-macos.sh 3840 2160
```

Three packaged 4K processes per runtime measured the dry scene GPU time at
10.563 → 10.153 ms on .NET 6 and 10.552 → 10.107 ms on .NET 10, about 4% faster.
The captured water postprocessing improved about 11%; the separate 128-wolf case
improved about 5% in GPU time. Serialized completed-frame times improved less:
the .NET 6 dry case measured 13.421 → 13.380 ms, and its actor case measured
13.956 → 13.806 ms. These GPU gains should not be treated as equal gameplay FPS
gains. Every comparison retained identical tested image/depth floats. Detailed
results, limits and fingerprints are in
`.macos-build/validation/headless-direct-depth-comparison.json`.

These comparisons exclude entity simulation, streaming, culling, shadows, SSR,
bloom, FXAA, UI and presentation. They do not establish gameplay FPS or a whole-game
speedup. Earlier explicit-LOD, conditional-range and perspective-specialization
kernel trials were neutral or slower and were rejected; their reports and the
initial scalar-depth prototype remain under `.macos-build/validation`.

Framebuffer disposal now deletes its owned color/depth textures through the
texture API, unregisters their metadata and unbinds a framebuffer before deleting
it. Borrowed shared-depth textures retain their original owner. Pipeline disposal
also releases the previously omitted water/reflection targets, noise texture and
instance SSAO programs; repeated disposal is safe. Static effect programs remain
shared. Shader disposal clears its program ID and unbinds a deleted active program.

Postprocessing-only targets no longer allocate depth/stencil images. Required
depth storage remains on world, map, inventory and shadow rendering targets. The
removed attachments represent 132.5 MiB of logical image capacity at 4K (33.1 MiB
at 1080p). These values describe image dimensions/formats, not resident VRAM.

A windowless lifecycle probe constructs, renders and disposes four actual
pipelines, exercising both blur scratch paths and duplicate disposal on the fixed
path:

```sh
HEDRA_GL_FRAME_RESOURCE_CHECK=1 ./scripts/check-world-frame-macos.sh 512 512
```

The saved pre-fix run retained all 100 owned textures, 11 native framebuffer
objects and eight instance shader programs after disposal, representing 137.5 MiB
of logical image capacity at 512×512. The fixed path retains none. Per-pipeline
capacity in that exercised workload fell from 34.375 to 30.188 MiB, about 12%.
`FramebufferLifetimeTest` checks color, depth-only, multisample and multiple-output
ownership, independent texture/framebuffer name namespaces, repeated deletion and
borrowed-image name reuse. Both packaged runtimes pass 608 regression checks and
32 frame configurations. Lifecycle probes at 512×512 and 4K leave no owned native
resources or managed framebuffer registrations after all four cycles. The local
report is `.macos-build/validation/headless-framebuffer-lifetime-comparison.json`.
The game remains closed; these resource checks do not establish a gameplay FPS gain. The separate empty-background GUI-copy trial was
neutral and was rejected.

Noise generation has a separate headless benchmark and bitwise regression check.
Before rebuilding `hedra-core`, copy its current library to a separate path. Set
`HEDRA_NOISE_BASELINE_NATIVE` to that absolute path to compare the optimized code
against the previous native implementation:

```sh
HEDRA_NOISE_BASELINE_NATIVE=/absolute/path/to/previous/libhedracore.dylib \
  HEDRA_NOISE_BENCHMARK=1 DOTNET_TieredCompilation=0 DOTNET_ROLL_FORWARD=Major \
  dotnet test HedraTests/HedraTests.csproj -c Release -p:Platform=AnyCPU \
  --filter 'FullyQualifiedName~NoiseGenerationTest'
```

The checks cover all nine exposed noise types, all perturbation modes, negative
coordinates and seeds, short rows, aligned rows, and partial SIMD tails. Without
a baseline library, they compare the managed results against a scalar copy from
the current native implementation. `NOISE_BENCH` reports alternating, warmed
median timings for native generation plus managed allocation and copying. These
measurements exclude terrain processing, meshing, and the game loop.
