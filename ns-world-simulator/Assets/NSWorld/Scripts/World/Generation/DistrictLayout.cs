using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.World.Generation
{
    /// <summary>Axis a road runs along.</summary>
    public enum RoadAxis
    {
        NorthSouth = 0,
        EastWest = 1
    }

    public readonly struct RoadSegment
    {
        public readonly RoadAxis Axis;
        public readonly Vector3 Start;
        public readonly Vector3 End;
        public readonly float Width;

        public RoadSegment(RoadAxis axis, Vector3 start, Vector3 end, float width)
        {
            Axis = axis;
            Start = start;
            End = end;
            Width = width;
        }

        public Vector3 Direction => (End - Start).normalized;
        public float Length => Vector3.Distance(Start, End);
    }

    public readonly struct IntersectionNode
    {
        public readonly Vector3 Center;
        public readonly float Size;
        public readonly TrafficSignalController Controller;

        public IntersectionNode(Vector3 center, float size, TrafficSignalController controller)
        {
            Center = center;
            Size = size;
            Controller = controller;
        }
    }

    /// <summary>
    /// The structural description the generator emits alongside the geometry: road centrelines,
    /// intersections and block centres.
    ///
    /// Nothing in Phase 1 consumes the road data — it exists because Phase 3's vehicle lane graph
    /// must be derived from the same source of truth as the visible roads. Reconstructing it later
    /// by inspecting meshes would be the kind of shortcut that quietly becomes permanent.
    /// </summary>
    public sealed class DistrictLayout
    {
        public const string WorldStateKey = "district.layout";

        public readonly List<RoadSegment> Roads = new List<RoadSegment>();
        public readonly List<IntersectionNode> Intersections = new List<IntersectionNode>();
        public readonly List<Vector3> BlockCenters = new List<Vector3>();
        public readonly List<Vector3> SidewalkWaypoints = new List<Vector3>();

        public Bounds Bounds { get; set; }
        public float RoadWidth { get; set; }
        public float SidewalkWidth { get; set; }
    }
}
