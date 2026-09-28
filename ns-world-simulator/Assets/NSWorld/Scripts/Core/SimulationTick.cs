namespace NSWorld.Core
{
    /// <summary>
    /// Level-of-detail bucket for thinking. Cheap agents and distant agents think rarely; the
    /// scheduler spreads each bucket's members across its interval so the cost is flat per frame.
    /// </summary>
    public enum TickGroup
    {
        /// <summary>Every frame. Vehicle control, anything whose error accumulates fast.</summary>
        Realtime = 0,
        /// <summary>~10 Hz. Robots performing precise tasks.</summary>
        Fast = 1,
        /// <summary>~4 Hz. Citizens and general agents.</summary>
        Normal = 2,
        /// <summary>~1 Hz. Ambient systems, hibernating/off-screen agents.</summary>
        Slow = 3
    }

    /// <summary>
    /// Context handed to a tickable. <see cref="DeltaSeconds"/> is measured in *simulation* seconds
    /// since that specific tickable last ran — never the frame delta — so behaviour stays correct
    /// regardless of tick group, time scale or frame rate.
    /// </summary>
    public readonly struct SimulationTickContext
    {
        public readonly SimulationTime Time;
        public readonly float DeltaSeconds;
        public readonly float RealDeltaSeconds;

        public SimulationTickContext(SimulationTime time, float deltaSeconds, float realDeltaSeconds)
        {
            Time = time;
            DeltaSeconds = deltaSeconds;
            RealDeltaSeconds = realDeltaSeconds;
        }

        public float DeltaHours => DeltaSeconds / (float)SimulationTime.SecondsPerHour;
    }

    /// <summary>
    /// Implemented by anything that advances with simulated time. Deliberately not MonoBehaviour:
    /// pure C# systems and tests can implement it too.
    /// </summary>
    public interface ISimulationTickable
    {
        TickGroup TickGroup { get; }
        void OnSimulationTick(SimulationTickContext context);
    }
}
