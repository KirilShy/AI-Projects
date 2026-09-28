using UnityEngine;

namespace NSWorld.Agents
{
    /// <summary>Stands still for a span of simulated time — queueing, pausing, idling.</summary>
    public sealed class WaitAction : AgentAction
    {
        float _durationSeconds;
        bool _faceRandomDirection;

        public override string Name => "Wait";

        public WaitAction Configure(float durationSeconds, bool faceRandomDirection = false)
        {
            _durationSeconds = Mathf.Max(0f, durationSeconds);
            _faceRandomDirection = faceRandomDirection;
            return this;
        }

        protected override void OnBegin()
        {
            Context.Locomotion?.Stop();
            if (!_faceRandomDirection || Context.Agent == null) return;

            float yaw = (float)Context.Random.NextDouble() * 360f;
            Context.Agent.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        protected override ActionStatus OnTick(float deltaSeconds) =>
            ElapsedSeconds >= _durationSeconds ? ActionStatus.Success : ActionStatus.Running;
    }
}
