using System;
using System.Numerics;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Numerics;
using Hedra.Core;
using Hedra.Engine.Scenes;
using Hedra.EntitySystem;

namespace Hedra.AISystem.Behaviours
{
    public delegate void OnGridUpdated(WaypointGrid UpdatedGrid);

    public class GridStorage
    {
        private readonly Timer _rebuildPathTimer;
        private float _currentTimeBetweenTargets;
        private float _lastTimeBetweenTargets;
        private bool _useRebuildTimer;

        public GridStorage(WaypointGrid Storage)
        {
            this.Storage = Storage;
            _rebuildPathTimer = new Timer(.25f)
            {
                AutoReset = false
            };
        }

        public WaypointGrid Storage { get; set; }
        public int ReferenceCounter { get; set; } = 1;
        public event OnGridUpdated GridUpdated;

        /* A sampled grid only marks static obstacles around where it was centred, so a new target does not need
         * a new grid while the parent is still well inside the old one. Resampling took ~1.1 ms (one collision
         * test per cell) and chasing mobs re-target twice a second: 200 mobs spent ~45% of a core on it. */
        private const float MaxGridReuseSeconds = 1.5f;
        private Vector3 _sampledCenter;
        private float _sampledAt = float.NegativeInfinity;
        private bool _sampled;

        public bool RebuildForNewTarget(IEntity Parent)
        {
            var reuseDistance = Math.Min(Storage.DimX, Storage.DimY) * Chunk.BlockSize / 4f;
            if (_sampled && !_useRebuildTimer &&
                Time.AccumulatedFrameTime - _sampledAt < MaxGridReuseSeconds &&
                (Parent.Position - _sampledCenter).Xz().LengthSquared() < reuseDistance * reuseDistance)
            {
                GridUpdated?.Invoke(Storage);
                return false;
            }
            return RebuildIfNecessary(Parent, true);
        }

        public bool RebuildIfNecessary(IEntity Parent, bool NewTarget)
        {
            var needsRebuild = _useRebuildTimer ? _rebuildPathTimer.Ready : NewTarget;
            if (needsRebuild)
                UpdateGrid(Parent);
            return needsRebuild;
        }

        public void ResetTime()
        {
            _lastTimeBetweenTargets = _currentTimeBetweenTargets;
            _currentTimeBetweenTargets = 0;
        }

        public void Update()
        {
            UpdateStrategy();
            _rebuildPathTimer.Tick();
        }

        private void UpdateStrategy()
        {
            _currentTimeBetweenTargets += Time.DeltaTime;
            _useRebuildTimer = Math.Max(_currentTimeBetweenTargets, _lastTimeBetweenTargets) <
                               _rebuildPathTimer.AlertTime;
        }

        private void UpdateGrid(IEntity Parent)
        {
            _sampled = Finder.UpdateGrid(Parent, Storage);
            _sampledCenter = Parent.Position;
            _sampledAt = Time.AccumulatedFrameTime;
            _rebuildPathTimer.Reset();
            GridUpdated?.Invoke(Storage);
        }
    }
}