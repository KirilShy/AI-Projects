using UnityEngine;

namespace NSWorld.Core
{
    /// <summary>
    /// Top-level tuning for a simulation run. An asset rather than inspector fields so that a
    /// scenario ("rush hour", "night shift", "stress test") is a swappable piece of data.
    /// </summary>
    [CreateAssetMenu(menuName = "NS World/Simulation Settings", fileName = "SimulationSettings")]
    public sealed class SimulationSettings : ScriptableObject
    {
        [Header("Identity")]
        public string scenarioName = "District 01 — Default Day";

        [Header("Determinism")]
        [Tooltip("Seed for district generation and agent variation. Same seed = same world.")]
        public int seed = 20260801;
        [Tooltip("Reset entity ids on start so runs are byte-comparable. Disable for live sessions.")]
        public bool deterministicEntityIds = true;

        [Header("Population")]
        [Min(0)] public int citizenCount = 120;
        [Min(0)] public int cleanerBotCount = 16;
        [Min(0)] public int deliveryBotCount = 10;
        [Min(0)] public int repairBotCount = 5;
        [Min(0)] public int vehicleCount = 80;

        [Header("Diagnostics")]
        public bool showHud = true;
        public bool drawAgentGizmos = true;
        public bool logSystemStartup = true;
    }
}
