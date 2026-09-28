using System;

namespace NSWorld.Core
{
    /// <summary>
    /// Phase of the simulated day. Used by lighting, schedules and agent reasoning so that
    /// "it is evening" is expressed once and consistently everywhere.
    /// </summary>
    public enum DayPhase
    {
        Night,
        Dawn,
        Morning,
        Afternoon,
        Evening
    }

    /// <summary>
    /// An immutable point in simulated time, measured in seconds since the start of day 0.
    /// A value type on purpose: it is copied into observations, events and DTOs constantly and
    /// must never be aliased or mutated by a subscriber.
    /// </summary>
    [Serializable]
    public readonly struct SimulationTime : IEquatable<SimulationTime>, IComparable<SimulationTime>
    {
        public const double SecondsPerMinute = 60.0;
        public const double SecondsPerHour = 3600.0;
        public const double SecondsPerDay = 86400.0;

        public readonly double TotalSeconds;

        public SimulationTime(double totalSeconds)
        {
            TotalSeconds = totalSeconds < 0.0 ? 0.0 : totalSeconds;
        }

        public static SimulationTime FromHours(double hours) => new SimulationTime(hours * SecondsPerHour);
        public static SimulationTime FromDayAndHour(int day, double hour) =>
            new SimulationTime(day * SecondsPerDay + hour * SecondsPerHour);

        public int Day => (int)(TotalSeconds / SecondsPerDay);
        public double SecondsIntoDay => TotalSeconds % SecondsPerDay;
        public int Hour => (int)(SecondsIntoDay / SecondsPerHour);
        public int Minute => (int)(SecondsIntoDay % SecondsPerHour / SecondsPerMinute);
        public int Second => (int)(SecondsIntoDay % SecondsPerMinute);

        /// <summary>Continuous hour of day, e.g. 13.5 for 13:30. Preferred for schedule comparisons.</summary>
        public float HourOfDay => (float)(SecondsIntoDay / SecondsPerHour);

        /// <summary>0 at midnight, 1 at the following midnight. Drives sun rotation and lighting curves.</summary>
        public float NormalizedDay => (float)(SecondsIntoDay / SecondsPerDay);

        public DayPhase Phase
        {
            get
            {
                float h = HourOfDay;
                if (h < 5f) return DayPhase.Night;
                if (h < 7.5f) return DayPhase.Dawn;
                if (h < 12f) return DayPhase.Morning;
                if (h < 17.5f) return DayPhase.Afternoon;
                if (h < 21.5f) return DayPhase.Evening;
                return DayPhase.Night;
            }
        }

        public bool IsDaylight => HourOfDay >= 6.5f && HourOfDay < 20.5f;

        /// <summary>
        /// True when the current hour-of-day falls inside [startHour, endHour), correctly handling
        /// windows that wrap past midnight (e.g. a 22:00–06:00 sleep block).
        /// </summary>
        public bool IsWithin(float startHour, float endHour)
        {
            float h = HourOfDay;
            if (Math.Abs(startHour - endHour) < 0.0001f) return true;
            return startHour < endHour
                ? h >= startHour && h < endHour
                : h >= startHour || h < endHour;
        }

        /// <summary>Sim-seconds from now until the next occurrence of the given hour of day.</summary>
        public double SecondsUntilHour(float hour)
        {
            double target = hour * SecondsPerHour;
            double current = SecondsIntoDay;
            double delta = target - current;
            if (delta < 0.0) delta += SecondsPerDay;
            return delta;
        }

        public SimulationTime Plus(double seconds) => new SimulationTime(TotalSeconds + seconds);

        public static SimulationTime operator +(SimulationTime t, double seconds) => t.Plus(seconds);
        public static double operator -(SimulationTime a, SimulationTime b) => a.TotalSeconds - b.TotalSeconds;
        public static bool operator <(SimulationTime a, SimulationTime b) => a.TotalSeconds < b.TotalSeconds;
        public static bool operator >(SimulationTime a, SimulationTime b) => a.TotalSeconds > b.TotalSeconds;
        public static bool operator ==(SimulationTime a, SimulationTime b) => a.Equals(b);
        public static bool operator !=(SimulationTime a, SimulationTime b) => !a.Equals(b);

        public bool Equals(SimulationTime other) => TotalSeconds.Equals(other.TotalSeconds);
        public override bool Equals(object obj) => obj is SimulationTime other && Equals(other);
        public override int GetHashCode() => TotalSeconds.GetHashCode();
        public int CompareTo(SimulationTime other) => TotalSeconds.CompareTo(other.TotalSeconds);

        public override string ToString() => $"D{Day} {Hour:00}:{Minute:00}";
        public string ToClockString() => $"{Hour:00}:{Minute:00}";
    }
}
