using System.Collections.Generic;
using NSWorld.World;
using NSWorld.World.Generation;
using UnityEngine;

namespace NSWorld.Vehicles
{
    /// <summary>An intersection in the lane graph.</summary>
    public sealed class LaneNode
    {
        public int Index;
        public Vector3 Center;
        public TrafficSignalController Signal;
        public readonly List<Lane> Outgoing = new List<Lane>(4);
        public readonly List<Lane> Incoming = new List<Lane>(4);
    }

    /// <summary>
    /// One directed traffic lane between two intersections, from the far kerb line of one junction to
    /// the stop line of the next. The part inside a junction is not a lane: it is generated per turn
    /// by <see cref="LaneGraph.BuildJunctionPath"/>.
    /// </summary>
    public sealed class Lane
    {
        public int Index;
        public LaneNode From;
        public LaneNode To;
        public Vector3 Direction;
        public Vector3 Start;
        public Vector3 End;
        public float Length;
        public SignalApproach Approach;
    }

    /// <summary>
    /// Directed lanes derived from <see cref="DistrictLayout"/> — the same source of truth the visible
    /// roads were built from, so a car can never drive where there is no tarmac.
    ///
    /// Right-hand traffic, one lane per direction, stopping before the crossing rather than on it.
    /// </summary>
    public sealed class LaneGraph
    {
        public readonly List<LaneNode> Nodes = new List<LaneNode>();
        public readonly List<Lane> Lanes = new List<Lane>();

        public float LaneOffset { get; private set; }
        public float StopDistance { get; private set; }

        public static LaneGraph Build(DistrictLayout layout, float crosswalkWidth, float roadY)
        {
            var graph = new LaneGraph
            {
                LaneOffset = layout.RoadWidth * 0.25f,
                // Stop line just before the crossing: half the road, the crossing, and a metre of margin.
                StopDistance = layout.RoadWidth * 0.5f + crosswalkWidth + 1f
            };

            var xs = new List<float>();
            var zs = new List<float>();
            foreach (IntersectionNode intersection in layout.Intersections)
            {
                AddUnique(xs, intersection.Center.x);
                AddUnique(zs, intersection.Center.z);
            }
            xs.Sort();
            zs.Sort();

            var grid = new LaneNode[xs.Count, zs.Count];
            foreach (IntersectionNode intersection in layout.Intersections)
            {
                int xi = IndexOf(xs, intersection.Center.x);
                int zi = IndexOf(zs, intersection.Center.z);
                var node = new LaneNode
                {
                    Index = graph.Nodes.Count,
                    Center = new Vector3(intersection.Center.x, roadY, intersection.Center.z),
                    Signal = intersection.Controller
                };
                grid[xi, zi] = node;
                graph.Nodes.Add(node);
            }

            for (int xi = 0; xi < xs.Count; xi++)
            for (int zi = 0; zi < zs.Count; zi++)
            {
                LaneNode node = grid[xi, zi];
                if (node == null) continue;
                if (xi + 1 < xs.Count && grid[xi + 1, zi] != null) graph.Connect(node, grid[xi + 1, zi]);
                if (xi - 1 >= 0 && grid[xi - 1, zi] != null) graph.Connect(node, grid[xi - 1, zi]);
                if (zi + 1 < zs.Count && grid[xi, zi + 1] != null) graph.Connect(node, grid[xi, zi + 1]);
                if (zi - 1 >= 0 && grid[xi, zi - 1] != null) graph.Connect(node, grid[xi, zi - 1]);
            }

            return graph;
        }

        void Connect(LaneNode from, LaneNode to)
        {
            Vector3 direction = (to.Center - from.Center).normalized;
            Vector3 right = RightOf(direction);

            var lane = new Lane
            {
                Index = Lanes.Count,
                From = from,
                To = to,
                Direction = direction,
                Start = from.Center + direction * StopDistance + right * LaneOffset,
                End = to.Center - direction * StopDistance + right * LaneOffset,
                Approach = Mathf.Abs(direction.z) > 0.5f ? SignalApproach.NorthSouth : SignalApproach.EastWest
            };
            lane.Length = Vector3.Distance(lane.Start, lane.End);

            Lanes.Add(lane);
            from.Outgoing.Add(lane);
            to.Incoming.Add(lane);
        }

        /// <summary>Right-hand side of a planar heading (Unity is left-handed, y up).</summary>
        public static Vector3 RightOf(Vector3 direction) => new Vector3(direction.z, 0f, -direction.x);

        /// <summary>+1 for a right turn, -1 for a left turn, 0 for straight on.</summary>
        public static int TurnOf(Lane from, Lane to)
        {
            float cross = Vector3.Cross(from.Direction, to.Direction).y;
            return cross > 0.5f ? 1 : cross < -0.5f ? -1 : 0;
        }

        /// <summary>
        /// The path through a junction from one lane's stop line to the next lane's start: a straight
        /// line, or a quadratic curve whose control point is where the two lane lines cross — so right
        /// turns hug the kerb and left turns swing wide, as they do on real roads.
        /// </summary>
        public static void BuildJunctionPath(Lane from, Lane to, List<Vector3> points, int samples = 10)
        {
            points.Clear();
            Vector3 p0 = from.End;
            Vector3 p2 = to.Start;

            if (TurnOf(from, to) == 0)
            {
                points.Add(p0);
                points.Add(p2);
                return;
            }

            Vector3 control = p0 + from.Direction * Vector3.Dot(p2 - p0, from.Direction);
            for (int i = 0; i <= samples; i++)
            {
                float t = i / (float)samples;
                float u = 1f - t;
                points.Add(u * u * p0 + 2f * u * t * control + t * t * p2);
            }
        }

        static void AddUnique(List<float> values, float value)
        {
            for (int i = 0; i < values.Count; i++)
                if (Mathf.Abs(values[i] - value) < 0.5f) return;
            values.Add(value);
        }

        static int IndexOf(List<float> values, float value)
        {
            for (int i = 0; i < values.Count; i++)
                if (Mathf.Abs(values[i] - value) < 0.5f) return i;
            return -1;
        }
    }
}
