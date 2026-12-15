using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.Engine.Generation.ChunkSystem;
using System.Threading;
using System.Threading.Tasks;

namespace Hedra.Engine.StructureSystem;

public class OffsetChecker
{
    private readonly Dictionary<Vector2, int> _checkedPositions;
    private readonly Dictionary<Vector2, List<Vector2>> _offsetsToCheckedStructures;
    private readonly object _offsetsToCheckedStructuresLock = new (); 
    private readonly object _checkedPositionsLock = new ();
    private readonly Dictionary<Vector2, (int Min, int Max)> _ranges = new();
    private sealed class PendingPosition
    {
        public readonly int Owner = Thread.CurrentThread.ManagedThreadId;
        /* 0 while claimed but not started, 1 once a thread has started processing it. */
        public int Started;
        /* The thread processing it, once started. */
        public int Processor;
        public readonly TaskCompletionSource<bool> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private readonly Dictionary<Vector2, PendingPosition> _pending = new();

    public OffsetChecker()
    {
        _offsetsToCheckedStructures = new Dictionary<Vector2, List<Vector2>>();
        _checkedPositions = new Dictionary<Vector2, int>();
    }
    
    public bool RegisterOffset(Vector2 Original, Vector2 Checked)
    {
        var skip = false;
        lock (_checkedPositionsLock)
        {
            lock (_offsetsToCheckedStructuresLock)
            {
                if (!_checkedPositions.ContainsKey(Checked))
                {
                    _checkedPositions.Add(Checked, 1);
                }
                else
                {
                    _checkedPositions[Checked] += 1;
                    skip = true;
                }
                if (!_offsetsToCheckedStructures.ContainsKey(Original))
                    _offsetsToCheckedStructures.Add(Original, new List<Vector2>());
                _offsetsToCheckedStructures[Original].Add(Checked);
            }
        }

        return skip;
    }

    public List<Vector2> RegisterRange(Vector2 Original, int Min, int Max)
    {
        return RegisterRange(Original, Original, Min, Max);
    }

    /* Key identifies who holds the references (released by DeleteOffset(Key)); Center is where the range is. */
    public List<Vector2> RegisterRange(Vector2 Key, Vector2 Center, int Min, int Max)
    {
        var Original = Key;
        var newPositions = new List<Vector2>();
        lock (_checkedPositionsLock)
        {
            lock (_offsetsToCheckedStructuresLock)
            {
                var hasRange = _ranges.TryGetValue(Original, out var previous);
                if (hasRange && Min >= previous.Min && Max <= previous.Max) return newPositions;
                if (!_offsetsToCheckedStructures.TryGetValue(Original, out var positions))
                    _offsetsToCheckedStructures.Add(Original, positions = new List<Vector2>((Max - Min) * (Max - Min)));
                for (var x = Min; x < Max; ++x)
                for (var z = Min; z < Max; ++z)
                {
                    if (hasRange && x >= previous.Min && x < previous.Max && z >= previous.Min && z < previous.Max) continue;
                    var position = Center + new Vector2(x, z) * Chunk.Width;
                    if (_checkedPositions.TryGetValue(position, out var count))
                        _checkedPositions[position] = count + 1;
                    else
                    {
                        _checkedPositions.Add(position, 1);
                        _pending.Add(position, new PendingPosition());
                        newPositions.Add(position);
                    }
                    positions.Add(position);
                }
                _ranges[Original] = hasRange ? (Math.Min(Min, previous.Min), Math.Max(Max, previous.Max)) : (Min, Max);
            }
        }
        return newPositions;
    }

    /* Claims a registered position for processing. Every position is processed by exactly one
     * thread: its registering thread, or a thread that is waiting on it and got there first. */
    public bool TryBegin(Vector2 Position)
    {
        PendingPosition pending;
        lock (_checkedPositionsLock) _pending.TryGetValue(Position, out pending);
        return pending == null || Begin(pending);
    }

    private static bool Begin(PendingPosition Pending)
    {
        if (Interlocked.CompareExchange(ref Pending.Started, 1, 0) != 0) return false;
        Volatile.Write(ref Pending.Processor, Thread.CurrentThread.ManagedThreadId);
        return true;
    }

    public void CompletePosition(Vector2 Position, Exception Failure = null)
    {
        PendingPosition pending;
        lock (_checkedPositionsLock) _pending.TryGetValue(Position, out pending);
        if (pending == null) return;
        if (Failure == null) pending.Completion.TrySetResult(true);
        else pending.Completion.TrySetException(Failure);
    }

    /* Waits until every position in Original's range has been processed. Positions that another
     * thread registered but has not started yet are processed here with Process instead of waiting
     * for that thread to reach them; Process must call CompletePosition. */
    public void WaitForRange(Vector2 Original, Action<Vector2> Process = null)
    {
        var dependencies = new List<(Vector2 Position, PendingPosition Pending)>();
        lock (_checkedPositionsLock)
        {
            if (!_offsetsToCheckedStructures.TryGetValue(Original, out var positions)) return;
            foreach (var position in positions)
                if (_pending.TryGetValue(position, out var pending) && !pending.Completion.Task.IsCompletedSuccessfully)
                    dependencies.Add((position, pending));
        }
        // The dictionary lock must be released before processing or waiting.
        if (Process != null)
            foreach (var (position, pending) in dependencies)
                if (Begin(pending))
                    Process(position);
        foreach (var (_, pending) in dependencies)
        {
            var current = Thread.CurrentThread.ManagedThreadId;
            // Never wait on a position this thread is processing further up its stack (nested discovery),
            // nor on one it claimed and has not started: neither can complete while we wait.
            if (Volatile.Read(ref pending.Processor) == current) continue;
            if (pending.Owner == current && Volatile.Read(ref pending.Started) == 0) continue;
            pending.Completion.Task.GetAwaiter().GetResult();
        }
    }

    /* True while any registered range still references the position, i.e. a revisit would not sample it again. */
    public bool IsReferenced(Vector2 Position)
    {
        lock (_checkedPositionsLock)
        {
            return _checkedPositions.ContainsKey(Position);
        }
    }

    public void FailRange(Vector2 Original, Exception Failure)
    {
        lock (_checkedPositionsLock)
        {
            if (!_offsetsToCheckedStructures.TryGetValue(Original, out var positions)) return;
            foreach (var position in positions)
                if (_pending.TryGetValue(position, out var pending) && pending.Owner == Thread.CurrentThread.ManagedThreadId)
                    pending.Completion.TrySetException(Failure);
        }
    }
    
    public void DeleteOffset(Vector2 ChunkOffset, Action<Vector2> DoIfSuccessful)
    {
        lock (_checkedPositionsLock)
        {
            lock (_offsetsToCheckedStructuresLock)
            {
                if (!_offsetsToCheckedStructures.ContainsKey(ChunkOffset)) return;
                foreach (var position in _offsetsToCheckedStructures[ChunkOffset])
                {
                    if (!_checkedPositions.TryGetValue(position, out var count)) continue;
                    _checkedPositions[position] = count - 1;
                    if (count - 1 != 0) continue;
                    
                    _checkedPositions.Remove(position);
                    _pending.Remove(position);
                    DoIfSuccessful(position);
                }

                _offsetsToCheckedStructures.Remove(ChunkOffset);
                _ranges.Remove(ChunkOffset);
            }
        }
    }
}
