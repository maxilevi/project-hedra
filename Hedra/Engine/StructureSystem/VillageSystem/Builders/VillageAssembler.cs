using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Generation;
using Hedra.Engine.Management;
using Hedra.Engine.StructureSystem.Overworld;
using Hedra.Engine.WorldBuilding;
using Hedra.Numerics;

namespace Hedra.Engine.StructureSystem.VillageSystem.Builders
{
    public class VillageAssembler
    {
        private readonly BlacksmithBuilder _blacksmithBuilder;
        private readonly IPlacementDesigner _designer;
        private readonly FarmBuilder _farmBuilder;
        private readonly GenericBuilderWithNPC _genericBuilder;
        private readonly HouseBuilder _houseBuilder;
        private readonly MarketBuilder _marketBuilder;
        private readonly MarketWellBuilder _marketWellBuilder;
        private readonly Random _rng;
        private readonly VillageRoot _root;
        private readonly StableBuilder _stableBuilder;
        private readonly CollidableStructure _structure;

        public VillageAssembler(CollidableStructure Structure, VillageRoot Root, Random Rng)
        {
            _structure = Structure;
            _houseBuilder = new HouseBuilder(_structure);
            _farmBuilder = new FarmBuilder(_structure);
            _blacksmithBuilder = new BlacksmithBuilder(_structure);
            _stableBuilder = new StableBuilder(_structure);
            _marketWellBuilder = new MarketWellBuilder(_structure);
            _marketBuilder = new MarketBuilder(_structure);
            _genericBuilder = new GenericBuilderWithNPC(_structure);
            _root = Root;
            _rng = Rng;
            Size = VillageDesign.MaxVillageSize; //Rng.Next(VillageDesign.MinVillageSize, VillageDesign.MaxVillageSize);
            _designer = new GridPlacementDesigner(_root, new VillageConfiguration
            {
                Size = Size
            }, Rng);
        }

        public int Size { get; }

        public PlacementDesign DesignVillage()
        {
            return _designer.CreateDesign();
        }

        private readonly Dictionary<Vector2, float> _baseHeights = new();

        public void PlaceGroundwork(PlacementDesign Design)
        {
            Design.Markets = LoopStructures(Design.Markets, _marketBuilder, _marketWellBuilder);
            Design.Houses = LoopStructures(Design.Houses, _houseBuilder);
            Design.Blacksmith = LoopStructures(Design.Blacksmith, _blacksmithBuilder);
            Design.Farms = LoopStructures(Design.Farms, _farmBuilder);
            Design.Stables = LoopStructures(Design.Stables, _stableBuilder);
            Design.Generics = LoopStructures(Design.Generics, _genericBuilder);
            using (Hedra.Engine.Generation.GenerationMetrics.Measure("groundwork_finish"))
                _designer.FinishPlacements(_structure, Design);
        }

        private List<T> LoopStructures<T>(IList<T> Parameters, params Builder<T>[] Builders)
            where T : IBuildingParameters
        {
            var list = Parameters.ToList();
            var placeScope = Hedra.Engine.Generation.GenerationMetrics.Measure("groundwork_place");
            for (var i = 0; i < Parameters.Count; i++)
            for (var j = 0; j < Builders.Length; j++)
                if (!Builders[j].Place(Parameters[i], _root.Cache))
                {
                    list.Remove(Parameters[i]);
                    break;
                }

            placeScope.Dispose();
            var plateauScope = Hedra.Engine.Generation.GenerationMetrics.Measure("groundwork_plateaus");
            Hedra.Engine.Generation.GenerationMetrics.Count("groundwork_plateau_count", _structure.Plateaux.Length + 1);
            var plateaus = _structure.Plateaux.Concat(new[] { _structure.Mountain }).ToArray();
            /* Each pass clones every plateau placed so far; the base height of a position does not change
             * during setup, so compute it once per position. */
            plateaus = plateaus.Select(P =>
            {
                if (!_baseHeights.TryGetValue(P.Position, out var height))
                    _baseHeights[P.Position] = height = BasePlateau.BaseHeightAt(P.Position);
                return P.Clone(height);
            }).OrderByDescending(P => P.MaxHeight).ToArray();
            for (var i = 0; i < plateaus.Length; ++i)
                plateaus[i].MaxHeight =
                    World.WorldBuilding.ApplyMultiple(plateaus[i].Position, plateaus[i].MaxHeight,
                        plateaus.Take(i).ToArray());
            plateauScope.Dispose();
            using (Hedra.Engine.Generation.GenerationMetrics.Measure("groundwork_underwater"))
            for (var i = 0; i < Parameters.Count; i++)
                if (IsUnderwater(Parameters[i].Position, plateaus))
                    list.Remove(Parameters[i]);
            return list;
        }

        private bool IsUnderwater(Vector3 Position, BasePlateau[] Plateaus)
        {
            return World.WorldBuilding.ApplyMultiple(
                Position.Xz(),
                World.BiomePool.GetRegion(Position).Generation.GetMaxHeight(Position.X, Position.Z),
                Plateaus
            ) < BiomePool.SeaLevel - 1;
        }

        public void Build(PlacementDesign Design, CollidableStructure Structure)
        {
            LoopAndBuild(Design, Structure, Design.Markets, _marketBuilder, _marketWellBuilder);
            LoopAndBuild(Design, Structure, Design.Houses, _houseBuilder);
            LoopAndBuild(Design, Structure, Design.Blacksmith, _blacksmithBuilder);
            LoopAndBuild(Design, Structure, Design.Farms, _farmBuilder);
            LoopAndBuild(Design, Structure, Design.Stables, _stableBuilder);
            LoopAndBuild(Design, Structure, Design.Generics, _genericBuilder);
        }

        private void LoopAndBuild<T>(PlacementDesign Design, CollidableStructure Structure, IList<T> Parameters,
            params Builder<T>[] Builders) where T : IBuildingParameters
        {
            ((Village)Structure.WorldObject).Graph = Design.Graph;
            for (var i = 0; i < Parameters.Count; i++)
            for (var j = 0; j < Builders.Length; j++)
            {
                var output = Builders[j].Build(Parameters[i], Parameters[i].Design, _root.Cache, _rng, Design.Position);
                var finalOutput = Builders[j].Paint(Parameters[i], output);

                var k = j;
                var o = i;

                void PolishCallback()
                {
                    Builders[k].Polish(Parameters[o], _root, _rng);
                }

                //finalOutput.Models
                RoutineManager.StartRoutine(PlaceCoroutine, Parameters[i].Position, finalOutput.Compress(),
                    Structure, (Action)PolishCallback);
            }
        }

        private IEnumerator PlaceCoroutine(object[] Arguments)
        {
            var position = (Vector3)Arguments[0];
            var buildingOutput = (CompressedBuildingOutput)Arguments[1];
            var structure = (CollidableStructure)Arguments[2];
            var callback = (Action)Arguments[3];

            var waiter = new WaitForChunk(position)
            {
                DisposeCondition = () => structure.Disposed || buildingOutput.IsEmpty,
                OnDispose = () => buildingOutput.Dispose()
            };
            while (waiter.MoveNext())
            {
                if (waiter.Disposed) yield break;
                yield return null;
            }

            var placer = buildingOutput.Place(position);
            while (placer.MoveNext()) yield return null;
            TaskScheduler.Parallel(() =>
            {
                structure.AddInstance(buildingOutput.Instances.ToArray());
                structure.AddStaticElement(buildingOutput.Models.Select(C => C.ToVertexData()).ToArray());
                structure.AddCollisionShape(buildingOutput.Shapes.ToArray());
                structure.WorldObject.AddChildren(buildingOutput.Structures.ToArray());
                callback();
            });
        }
    }
}