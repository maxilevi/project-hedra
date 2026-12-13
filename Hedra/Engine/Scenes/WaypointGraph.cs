using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Hedra.Engine.Rendering;
using Hedra.Framework;
using Hedra.Rendering;

namespace Hedra.Engine.Scenes
{
    /// <summary>
    ///     Undirected graph
    /// </summary>
    public class WaypointGraph
    {
        private readonly ObjectPool<Dictionary<Waypoint, Waypoint>> _parentsPool;
        private readonly ObjectPool<Queue<Waypoint>> _queuePool;
        private readonly ObjectPool<Stack<Waypoint>> _pathPool;
        private readonly ObjectPool<IndexedSearch> _searchPool;
        private GraphData _data;
        private Dictionary<Waypoint, Vertex> _adjacencyList => _data.Adjacency;

        public WaypointGraph()
        {
            _data = new GraphData();
            _parentsPool = new ObjectPool<Dictionary<Waypoint, Waypoint>>(() => new Dictionary<Waypoint, Waypoint>());
            _queuePool = new ObjectPool<Queue<Waypoint>>(() => new Queue<Waypoint>());
            _pathPool = new ObjectPool<Stack<Waypoint>>(() => new Stack<Waypoint>());
            _searchPool = new ObjectPool<IndexedSearch>(() => new IndexedSearch());
        }

        public Pair<Waypoint, Waypoint>[] Edges => GetEdges();

        public Waypoint[] Vertices => _adjacencyList.Keys.ToArray();

        public void AddVertex(Waypoint A)
        {
            GetOrAddNeighbors(A);
        }

        private Vertex GetOrAddNeighbors(Waypoint Vertex)
        {
            if (_adjacencyList.TryGetValue(Vertex, out var neighbors)) return neighbors;
            neighbors = _data.TakeVertex(Vertex);
            _adjacencyList.Add(Vertex, neighbors);
            if (!Vertex.Equals(Vertex)) _data.HasNonReflexiveKeys = true;
            _data.InvalidateVertices();
            return neighbors;
        }

        public void AddEdge(Waypoint A, Waypoint B)
        {
            var a = GetOrAddNeighbors(A);
            var b = GetOrAddNeighbors(B);
            // .NET 6's vector equality makes NaN keys unfindable, even just
            // after insertion. Retain the old lookup/partial-write behavior.
            if (_data.HasNonReflexiveKeys) a = _adjacencyList[A];
            a.Neighbors.Add(new Neighbor(B, b.Index));
            if (_data.HasNonReflexiveKeys) b = _adjacencyList[B];
            b.Neighbors.Add(new Neighbor(A, a.Index));
        }

        protected int VertexCount => _adjacencyList.Count;

        protected void AddIndexedEdge(int A, int B)
        {
            var a = _data.Nodes[A];
            var b = _data.Nodes[B];
            a.Neighbors.Add(new Neighbor(b.Point, B));
            b.Neighbors.Add(new Neighbor(a.Point, A));
        }

        public void RemoveEdge(Waypoint A, Waypoint B)
        {
            _adjacencyList[A].Neighbors.Remove(new Neighbor(B, 0));
            _adjacencyList[B].Neighbors.Remove(new Neighbor(A, 0));
        }

        public Waypoint[] Adjacent(Waypoint A)
        {
            var neighbors = _adjacencyList[A].Neighbors;
            var result = new Waypoint[neighbors.Count];
            var index = 0;
            foreach (var neighbor in neighbors) result[index++] = neighbor.Point;
            return result;
        }

        public virtual void Draw()
        {
            var vertices = Vertices;
            for (var i = 0; i < vertices.Length; ++i) BasicGeometry.DrawPoint(vertices[i].Position, Colors.Red, 6f);
            var edges = Edges;
            for (var i = 0; i < edges.Length; ++i)
                BasicGeometry.DrawLine(edges[i].One.Position, edges[i].Two.Position, Colors.Red, 2f);
        }

        private Pair<Waypoint, Waypoint>[] GetEdges()
        {
            var edges = new HashSet<Pair<Waypoint, Waypoint>>();
            var vertices = Vertices;
            for (var i = 0; i < vertices.Length; ++i)
            {
                var adjacent = Adjacent(vertices[i]);
                for (var j = 0; j < adjacent.Length; ++j)
                {
                    var pair = new Pair<Waypoint, Waypoint>(vertices[i], adjacent[j]);
                    if (!edges.Contains(pair) && !edges.Contains(pair.Inverted()))
                        edges.Add(pair);
                }
            }

            return edges.ToArray();
        }

        public virtual Waypoint GetNearestVertex(Vector3 Point)
        {
            return GetNearestVertex(Point, out _);
        }

        public Waypoint GetNearestVertex(Vector3 Point, out float Distance)
        {
            return GetNearestVertexCore(Point, null, false, out Distance);
        }

        protected Waypoint GetNearestVertex(Vector3 Point, Func<Waypoint, bool> Filter, out float Distance)
        {
            return GetNearestVertexCore(Point, Filter, true, out Distance);
        }

        private Waypoint GetNearestVertexCore(Vector3 Point, Func<Waypoint, bool> Filter, bool UseFilter, out float Distance)
        {
            var vertices = _data.GetVertices();
            Waypoint point = default;
            Distance = float.MaxValue;
            for (var i = 0; i < vertices.Length; ++i)
            {
                if (UseFilter && Filter(vertices[i])) continue;
                var newDist = (vertices[i].Position - Point).LengthSquared();
                if (newDist < Distance)
                {
                    point = vertices[i];
                    Distance = newDist;
                }
            }

            Distance = (float)Math.Sqrt(Distance);
            return point;
        }

        private Waypoint[] ReconstructPath(Dictionary<Waypoint, Waypoint> Parents, Waypoint Source, Waypoint Target)
        {
            var path = _pathPool.GetObject();
            try
            {
                var current = Target;
                while (current.Position != Source.Position)
                {
                    path.Push(current);
                    current = Parents[current];
                }
                return path.ToArray();
            }
            finally
            {
                path.Clear();
                _pathPool.PutObject(path);
            }
        }

        public Waypoint[] GetShortestPath(Waypoint Source, Waypoint Target, out bool CanReach)
        {
            CanReach = true;
            if (Source.Position == Target.Position) return new[] { Source };
            if (!_data.HasSharedNeighbors && !_data.HasNonReflexiveKeys && IsFinite(Source.Position) && IsFinite(Target.Position))
                return GetIndexedPath(Source, Target, out CanReach);
            var parents = _parentsPool.GetObject();
            var queue = _queuePool.GetObject();

            try
            {
                parents.Add(Source, default);
                queue.Enqueue(Source);
                while (queue.Count > 0)
                {
                    var v = queue.Dequeue();
                    foreach (var neighbor in _adjacencyList[v].Neighbors)
                    {
                        var w = neighbor.Point;
                        if (!parents.TryAdd(w, v)) continue;
                        if (w.Position == Target.Position)
                            return ReconstructPath(parents, Source, Target);
                        queue.Enqueue(w);
                    }
                }
                CanReach = false;
                return Array.Empty<Waypoint>();
            }
            finally
            {
                queue.Clear();
                parents.Clear();
                _queuePool.PutObject(queue);
                _parentsPool.PutObject(parents);
            }
        }

        private static bool IsFinite(Vector3 Position) =>
            float.IsFinite(Position.X) && float.IsFinite(Position.Y) && float.IsFinite(Position.Z);

        private Waypoint[] GetIndexedPath(Waypoint Source, Waypoint Target, out bool CanReach)
        {
            CanReach = true;
            var source = _adjacencyList[Source].Index;
            if (!_adjacencyList.TryGetValue(Target, out var destination))
            {
                CanReach = false;
                return Array.Empty<Waypoint>();
            }
            var search = _searchPool.GetObject();
            try
            {
                var generation = search.Begin(_data.Nodes.Count);
                search.Visited[source] = generation;
                search.Reached[source] = Source;
                var head = 0;
                var tail = 0;
                search.Queue[tail++] = source;
                while (head < tail)
                {
                    var current = search.Queue[head++];
                    foreach (var neighbor in _data.Nodes[current].Neighbors)
                    {
                        var next = neighbor.Index;
                        if (search.Visited[next] == generation) continue;
                        search.Visited[next] = generation;
                        search.Parents[next] = current;
                        search.Reached[next] = neighbor.Point;
                        if (next == destination.Index)
                        {
                            var length = 0;
                            for (var node = next; node != source; node = search.Parents[node]) length++;
                            var path = new Waypoint[length];
                            path[--length] = Target;
                            for (var node = search.Parents[next]; node != source; node = search.Parents[node])
                                path[--length] = search.Reached[node];
                            return path;
                        }
                        search.Queue[tail++] = next;
                    }
                }
                CanReach = false;
                return Array.Empty<Waypoint>();
            }
            finally
            {
                _searchPool.PutObject(search);
            }
        }

        private sealed class IndexedSearch
        {
            public int[] Parents = Array.Empty<int>();
            public int[] Queue = Array.Empty<int>();
            public uint[] Visited = Array.Empty<uint>();
            public Waypoint[] Reached = Array.Empty<Waypoint>();
            private uint _generation;

            public uint Begin(int Count)
            {
                if (Parents.Length < Count)
                {
                    Parents = new int[Count]; Queue = new int[Count];
                    Visited = new uint[Count]; Reached = new Waypoint[Count];
                }
                _generation = unchecked(_generation + 1);
                if (_generation == 0)
                {
                    Array.Clear(Visited, 0, Visited.Length);
                    _generation = 1;
                }
                return _generation;
            }
        }

        public virtual void Clear()
        {
            _data.Clear();
        }


        public virtual void MergeGraph(WaypointGraph Graph, int MergeStep)
        {
            var set = new Dictionary<Vector3, Waypoint>();
            foreach (var v in Vertices)
                set.Add(
                    new Vector3((int)(v.Position.X / MergeStep), (int)(v.Position.Y / MergeStep),
                        (int)(v.Position.Z / MergeStep)), v);

            /* Doing lookups in a smaller set is always faster */
            var vertices = Graph.Vertices;
            var canBeConvex = false;
            for (var i = 0; i < vertices.Length && !canBeConvex; ++i)
            {
                var isContained = set.ContainsKey(vertices[i].Position);
                canBeConvex |= isContained;
            }

            if (!canBeConvex) return;

            foreach (var v in vertices)
            {
                var n = v;
                var quantized = new Vector3((int)(v.Position.X / MergeStep), (int)(v.Position.Y / MergeStep),
                    (int)(v.Position.Z / MergeStep));
                if (set.TryGetValue(quantized, out var m)) n = m;
                foreach (var w in Graph.Adjacent(v)) AddEdge(n, w);
            }
        }

        public void AddGraph(WaypointGraph Graph)
        {
            foreach (var v in Graph.Vertices)
            foreach (var w in Graph.Adjacent(v))
                AddEdge(v, w);
        }

        public void Copy(WaypointGraph Graph)
        {
            _data = Graph._data;
        }

        public WaypointGraph Clone()
        {
            var graph = new WaypointGraph
            {
                _data = _data.Clone()
            };
            return graph;
        }

        private readonly struct Neighbor : IEquatable<Neighbor>
        {
            public readonly Waypoint Point;
            public readonly int Index;
            public Neighbor(Waypoint Point, int Index) { this.Point = Point; this.Index = Index; }
            public bool Equals(Neighbor Other) => Point.Equals(Other.Point);
            public override bool Equals(object Other) => Other is Neighbor neighbor && Equals(neighbor);
            public override int GetHashCode() => Point.GetHashCode();
        }

        private sealed class Vertex
        {
            public readonly HashSet<Neighbor> Neighbors = new HashSet<Neighbor>();
            public Waypoint Point;
            public int Index;
            public bool Shared;
        }

        private sealed class GraphData
        {
            public readonly Dictionary<Waypoint, Vertex> Adjacency;
            public readonly List<Vertex> Nodes;
            public bool HasSharedNeighbors;
            public bool HasNonReflexiveKeys;
            private Waypoint[] _vertices;
            private Stack<Vertex> _spareVertices;

            public GraphData()
            {
                Adjacency = new Dictionary<Waypoint, Vertex>();
                Nodes = new List<Vertex>();
            }
            private GraphData(GraphData Source)
            {
                Adjacency = new Dictionary<Waypoint, Vertex>(Source.Adjacency);
                Nodes = new List<Vertex>(Source.Nodes);
                _vertices = Volatile.Read(ref Source._vertices);
                HasSharedNeighbors = Adjacency.Count > 0;
                HasNonReflexiveKeys = Source.HasNonReflexiveKeys;
            }
            public Waypoint[] GetVertices()
            {
                var vertices = Volatile.Read(ref _vertices);
                if (vertices != null) return vertices;
                vertices = Adjacency.Keys.ToArray();
                Volatile.Write(ref _vertices, vertices);
                return vertices;
            }
            public void InvalidateVertices() => Volatile.Write(ref _vertices, null);
            public Vertex TakeVertex(Waypoint Point)
            {
                var vertex = _spareVertices?.Count > 0 ? _spareVertices.Pop() : new Vertex();
                vertex.Point = Point; vertex.Index = Nodes.Count;
                Nodes.Add(vertex);
                return vertex;
            }
            public void Clear()
            {
                foreach (var vertex in Adjacency.Values)
                {
                    // Clones deliberately share mutable neighbor sets. Keep the
                    // shared nodes alive and preserve their original indices.
                    if (vertex.Shared || vertex.Neighbors.EnsureCapacity(0) > 64) continue;
                    vertex.Neighbors.Clear();
                    (_spareVertices ??= new Stack<Vertex>()).Push(vertex);
                }
                Adjacency.Clear(); Nodes.Clear();
                InvalidateVertices();
                HasSharedNeighbors = false;
                HasNonReflexiveKeys = false;
            }
            public GraphData Clone()
            {
                var clone = new GraphData(this);
                if (Adjacency.Count > 0) HasSharedNeighbors = true;
                foreach (var vertex in Adjacency.Values) vertex.Shared = true;
                return clone;
            }
        }
    }

    public struct Waypoint : IEquatable<Waypoint>
    {
        public bool Equals(Waypoint other)
        {
            return Position.Equals(other.Position);
        }

        public override int GetHashCode()
        {
            return Position.GetHashCode();
        }

        public Vector3 Position;

        public override bool Equals(object? obj)
        {
            return obj is Waypoint w && Position.Equals(w.Position);
        }

        public static bool operator ==(Waypoint left, Waypoint right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(Waypoint left, Waypoint right)
        {
            return !(left == right);
        }
    }
}
