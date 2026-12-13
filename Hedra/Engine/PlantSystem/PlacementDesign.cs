using System;
using System.Numerics;
using Hedra.Engine.Generation.ChunkSystem;

namespace Hedra.Engine.PlantSystem
{
    /// <summary>
    ///     A design for a plant placement.
    /// </summary>
    public abstract class PlacementDesign
    {
        /// <summary>
        ///     If the placement can be hidden.
        /// </summary>
        public virtual bool CanBeHidden => false;

        public virtual bool CanBePlacedOnWater => false;

        /// <summary>
        ///     True when the plants it places are LOD affected (only drawn at LOD 2 or better). Those are placed
        ///     when the chunk first meshes at that detail instead of during generation.
        /// </summary>
        public virtual bool PlacesLodAffectedPlants => true;

        /// <summary>
        ///     Plant design to use for this placement design.
        /// </summary>
        public abstract PlantDesign GetDesign(Vector3 Position, Chunk UnderChunk, Random Rng);

        /// <summary>
        ///     Function that deterministically says if a placement should be done.
        /// </summary>
        /// <param name="Position">Vector to be used for the seed.</param>
        /// <returns></returns>
        public abstract bool ShouldPlace(Vector3 Position, Chunk UnderChunk);
    }
}