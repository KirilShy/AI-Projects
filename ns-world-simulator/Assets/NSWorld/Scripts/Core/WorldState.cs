using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.Core
{
    public enum WeatherCondition
    {
        Clear = 0,
        Overcast = 1,
        Rain = 2,
        Fog = 3
    }

    /// <summary>
    /// Everything that is true about the world right now, in one place: the entity registry, the
    /// environment, and a small typed blackboard for cross-system facts that do not yet deserve
    /// their own system.
    ///
    /// Systems read world state; they do not read each other.
    /// </summary>
    public sealed class WorldState
    {
        readonly Dictionary<string, object> _blackboard = new Dictionary<string, object>();

        public EntityRegistry Entities { get; } = new EntityRegistry();

        /// <summary>World-space bounds of the generated district. Used for spawning and camera framing.</summary>
        public Bounds DistrictBounds { get; set; } = new Bounds(Vector3.zero, new Vector3(200f, 40f, 200f));

        public WeatherCondition Weather { get; set; } = WeatherCondition.Clear;

        /// <summary>0 = pitch dark, 1 = full daylight. Written by the day/night system, read by agents.</summary>
        public float AmbientLightLevel { get; set; } = 1f;

        public bool NavigationReady { get; set; }

        public void SetFact<T>(string key, T value) => _blackboard[key] = value;

        public bool TryGetFact<T>(string key, out T value)
        {
            if (_blackboard.TryGetValue(key, out object raw) && raw is T typed)
            {
                value = typed;
                return true;
            }
            value = default;
            return false;
        }

        public T GetFact<T>(string key, T fallback = default) =>
            TryGetFact(key, out T value) ? value : fallback;

        public void ClearFact(string key) => _blackboard.Remove(key);

        public void Reset()
        {
            _blackboard.Clear();
            Entities.Clear();
            NavigationReady = false;
        }
    }
}
