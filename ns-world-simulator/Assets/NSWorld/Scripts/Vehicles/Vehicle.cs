using System.Collections.Generic;
using NSWorld.Core;
using NSWorld.World;
using UnityEngine;
// Newer Unity 6 releases also define UnityEngine.EntityId; ours is the simulation identity.
using EntityId = NSWorld.Core.EntityId;

namespace NSWorld.Vehicles
{
    /// <summary>
    /// A car, taxi, van, bus or truck driving the lane graph.
    ///
    /// Longitudinal control is the Intelligent Driver Model: one equation that yields free-road
    /// acceleration, smooth following, and a comfortable stop behind any "obstacle" — which is why the
    /// same code handles the car in front, a red light (a stationary obstacle at the stop line) and a
    /// pedestrian on the crossing. Lateral control is exact path-following: cars stay in lane.
    ///
    /// Vehicles move in real time, like pedestrians, not at the accelerated simulation clock: a car at
    /// 60× speed is not a car. They stop when the simulation is paused.
    /// </summary>
    [AddComponentMenu("NS World/Vehicles/Vehicle")]
    public sealed class Vehicle : MonoBehaviour, ISimulationEntity, IInspectable
    {
        // IDM parameters. Deliberately a little assertive: city driving, not a motorway.
        const float MaxAcceleration = 1.9f;
        const float ComfortableBraking = 3f;
        const float MaxBraking = 9f;
        const float MinimumGap = 2.2f;
        const float TimeHeadway = 1.1f;
        const float TurnSpeed = 5.2f;
        const float SlowDownForTurnDistance = 26f;

        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        readonly List<Vector3> _path = new List<Vector3>(12);
        readonly List<float> _cumulative = new List<float>(12);

        TrafficSystem _traffic;
        SimulationContext _context;
        Lane _lane;
        Lane _nextLane;
        bool _inJunction;
        float _pathLength;
        float _s;
        float _cruiseSpeed;
        float _wheelAngle;

        Transform[] _wheels;
        float _wheelRadius = 0.34f;
        Renderer[] _brakeLights;
        MaterialPropertyBlock _block;
        bool _brakeLightsOn;

        public EntityId Id { get; private set; }
        public EntityKind Kind => EntityKind.Vehicle;
        public string DisplayName => name;
        public Vector3 Position => transform.position;
        public bool IsActive => isActiveAndEnabled;

        public VehicleType Type { get; private set; }
        public float Length { get; private set; } = 4.5f;
        public float HalfLength => Length * 0.5f;
        public float Speed { get; private set; }
        public Vector3 Forward => transform.forward;
        public bool InJunction => _inJunction;
        public Lane CurrentLane => _lane;
        public Lane NextLane => _nextLane;
        public string Status { get; private set; } = "driving";

        public string InspectTitle => $"{Type} {name.Substring(name.LastIndexOf('_') + 1)}";

        public void DescribeForInspector(List<string> lines)
        {
            lines.Add($"Status:  {Status}");
            lines.Add($"Speed:   {Speed * 3.6f:0} km/h   (cruise {_cruiseSpeed * 3.6f:0})");
            if (_nextLane != null && _lane != null)
            {
                int turn = LaneGraph.TurnOf(_lane, _nextLane);
                lines.Add($"Next:    {(turn > 0 ? "turn right" : turn < 0 ? "turn left" : "straight on")}" +
                          $" at junction {_lane.To.Index}");
            }
            lines.Add($"Length:  {Length:0.0} m");
        }

        /// <summary>Distance of this vehicle's centre from the start of its lane; negative in a junction.</summary>
        public float DistanceAlongLane => _inJunction ? -1f : _s;

        public void Initialize(TrafficSystem traffic, SimulationContext context, VehicleBody body,
            float cruiseSpeed)
        {
            _traffic = traffic;
            _context = context;
            Type = body.Type;
            Length = body.Length;
            _wheels = body.Wheels;
            _wheelRadius = body.WheelRadius;
            _brakeLights = body.BrakeLights;
            _cruiseSpeed = cruiseSpeed;
            _block = new MaterialPropertyBlock();

            Id = EntityId.Next();
            context.World.Entities.Register(this);
        }

        void OnDestroy() => _context?.World.Entities.Unregister(this);

        /// <summary>Puts the vehicle on <paramref name="lane"/>, <paramref name="distance"/> metres in.</summary>
        public void Place(Lane lane, float distance)
        {
            _lane = lane;
            _inJunction = false;
            SetPath(lane.Start, lane.End);
            _s = Mathf.Clamp(distance, 0f, _pathLength);
            _nextLane = _traffic.ChooseNextLane(lane);
            Speed = _cruiseSpeed * 0.6f;
            ApplyPose(snap: true);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (_lane == null || dt <= 0f) return;
            if (_context != null && _context.Clock.Paused)
            {
                SetBrakeLights(true);
                return;
            }

            float desired = DesiredSpeed();
            float gap = float.PositiveInfinity;
            float leaderSpeed = 0f;
            Status = "driving";

            if (_traffic.FindLeader(this, out float vehicleGap, out float vehicleSpeed))
            {
                gap = vehicleGap;
                leaderSpeed = vehicleSpeed;
                if (vehicleGap < 8f && vehicleSpeed < 0.5f) Status = "queueing";
            }

            if (!_inJunction && MustStopAtLine(out string reason))
            {
                float toLine = _pathLength - _s - HalfLength;
                if (toLine < gap)
                {
                    gap = Mathf.Max(0.01f, toLine);
                    leaderSpeed = 0f;
                    Status = reason;
                }
            }

            float obstacle = _traffic.PedestrianAhead(this);
            if (obstacle < gap)
            {
                gap = obstacle;
                leaderSpeed = 0f;
                Status = "giving way to pedestrian";
            }

            float acceleration = Idm(Speed, desired, gap, leaderSpeed);
            Speed = Mathf.Max(0f, Speed + acceleration * dt);
            _s += Speed * dt;

            while (_s >= _pathLength) AdvanceSegment();

            ApplyPose();
            SpinWheels(dt);
            SetBrakeLights(acceleration < -0.9f || Speed < 0.2f);
        }

        float DesiredSpeed()
        {
            if (_inJunction)
                return _nextLane != null && LaneGraph.TurnOf(_lane, _nextLane) != 0 ? TurnSpeed : _cruiseSpeed;

            // Ease off before a turn so the car arrives at the junction at turning speed.
            if (_nextLane != null && LaneGraph.TurnOf(_lane, _nextLane) != 0)
            {
                float toEnd = _pathLength - _s;
                if (toEnd < SlowDownForTurnDistance)
                    return Mathf.Lerp(TurnSpeed, _cruiseSpeed, toEnd / SlowDownForTurnDistance);
            }
            return _cruiseSpeed;
        }

        bool MustStopAtLine(out string reason)
        {
            reason = null;
            float toLine = _pathLength - _s - HalfLength;
            if (toLine > 60f) return false;

            TrafficSignalController signal = _lane.To.Signal;
            if (signal != null)
            {
                SignalState state = signal.StateFor(_lane.Approach);
                if (state == SignalState.Red)
                {
                    reason = "waiting at red light";
                    return true;
                }
                // Amber: stop only if it can be done comfortably, otherwise clear the junction.
                if (state == SignalState.Amber && toLine > Speed * Speed / (2f * ComfortableBraking))
                {
                    reason = "stopping for amber";
                    return true;
                }
            }

            if (_nextLane == null) return false;

            // Do not enter the junction without room on the far side — the rule that prevents gridlock.
            if (!_traffic.HasRoomToEnter(_nextLane, Length + MinimumGap))
            {
                reason = "junction blocked";
                return true;
            }

            if (LaneGraph.TurnOf(_lane, _nextLane) < 0 && _traffic.OncomingTraffic(_lane, 34f))
            {
                reason = "waiting to turn left";
                return true;
            }
            return false;
        }

        static float Idm(float speed, float desiredSpeed, float gap, float leaderSpeed)
        {
            float free = 1f - Mathf.Pow(speed / Mathf.Max(0.1f, desiredSpeed), 4f);
            if (float.IsPositiveInfinity(gap)) return MaxAcceleration * free;

            float closing = speed - leaderSpeed;
            float desiredGap = MinimumGap + Mathf.Max(0f,
                speed * TimeHeadway + speed * closing / (2f * Mathf.Sqrt(MaxAcceleration * ComfortableBraking)));
            float interaction = desiredGap / Mathf.Max(0.05f, gap);
            float acceleration = MaxAcceleration * (free - interaction * interaction);
            return Mathf.Max(-MaxBraking, acceleration);
        }

        void AdvanceSegment()
        {
            _s -= _pathLength;

            if (!_inJunction)
            {
                if (_nextLane == null) _nextLane = _traffic.ChooseNextLane(_lane);
                _inJunction = true;
                _traffic.JunctionPath(_lane, _nextLane, _path);
                RebuildLengths();
                return;
            }

            _inJunction = false;
            _lane = _nextLane;
            SetPath(_lane.Start, _lane.End);
            _nextLane = _traffic.ChooseNextLane(_lane);
        }

        void SetPath(Vector3 start, Vector3 end)
        {
            _path.Clear();
            _path.Add(start);
            _path.Add(end);
            RebuildLengths();
        }

        void RebuildLengths()
        {
            _cumulative.Clear();
            _cumulative.Add(0f);
            for (int i = 1; i < _path.Count; i++)
                _cumulative.Add(_cumulative[i - 1] + Vector3.Distance(_path[i - 1], _path[i]));
            _pathLength = Mathf.Max(0.01f, _cumulative[_cumulative.Count - 1]);
        }

        void ApplyPose(bool snap = false)
        {
            int i = 1;
            while (i < _path.Count - 1 && _cumulative[i] < _s) i++;
            float segment = Mathf.Max(0.0001f, _cumulative[i] - _cumulative[i - 1]);
            float t = Mathf.Clamp01((_s - _cumulative[i - 1]) / segment);
            Vector3 position = Vector3.Lerp(_path[i - 1], _path[i], t);
            Vector3 heading = _path[i] - _path[i - 1];
            heading.y = 0f;

            if (heading.sqrMagnitude > 0.0001f)
            {
                Quaternion target = Quaternion.LookRotation(heading.normalized, Vector3.up);
                // Light smoothing through the kinks of the sampled turn curve.
                transform.rotation = snap
                    ? target
                    : Quaternion.Slerp(transform.rotation, target,
                        1f - Mathf.Exp(-14f * Mathf.Max(Time.deltaTime, 0.001f)));
            }
            transform.position = position;
        }

        void SpinWheels(float dt)
        {
            if (_wheels == null) return;
            _wheelAngle = (_wheelAngle + Speed * dt / _wheelRadius * Mathf.Rad2Deg) % 360f;
            for (int i = 0; i < _wheels.Length; i++)
                _wheels[i].localRotation = Quaternion.Euler(_wheelAngle, 0f, 90f);
        }

        void SetBrakeLights(bool on)
        {
            if (_brakeLights == null || on == _brakeLightsOn) return;
            _brakeLightsOn = on;
            Color color = new Color(1f, 0.08f, 0.06f) * (on ? 5f : 0.9f);
            for (int i = 0; i < _brakeLights.Length; i++)
            {
                _brakeLights[i].GetPropertyBlock(_block);
                _block.SetColor(EmissionColorId, color);
                _brakeLights[i].SetPropertyBlock(_block);
            }
        }
    }
}
