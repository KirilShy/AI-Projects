using NSWorld.Navigation;
using UnityEngine;

namespace NSWorld.Agents.Citizens
{
    /// <summary>
    /// Drives a rigged character model's legacy animation clips from real ground speed: idle when
    /// standing, walk scaled to the stride so feet don't slide, run above a jog. Clip names follow
    /// the Quaternius convention ("Armature|Walk"); any prefix before '|' is ignored.
    /// </summary>
    public sealed class CharacterAnimator : MonoBehaviour, ILocomotionAnimator
    {
        // Ground speed at which each clip plays at 1×, measured on the models at citizen scale.
        const float WalkClipSpeed = 1.35f;
        const float RunClipSpeed = 3.6f;
        const float RunAbove = 2.4f;
        const float FadeSeconds = 0.25f;

        Animation _animation;
        string _idle, _walk, _run, _current;
        float _speed;

        public void Bind(Animation animation)
        {
            _animation = animation;
            foreach (AnimationState state in animation)
            {
                string name = state.name.Substring(state.name.LastIndexOf('|') + 1);
                if (name == "Idle" || (_idle == null && name == "Idle_Neutral")) _idle = state.name;
                else if (name == "Walk") _walk = state.name;
                else if (name == "Run") _run = state.name;
            }
            _walk ??= _idle;
            _run ??= _walk;
            if (_idle != null)
            {
                // Desynchronise the crowd: nobody breathes or steps in unison.
                AnimationState idle = animation[_idle];
                idle.time = Random.value * idle.length;
                Play(_idle, 1f, 0f);
            }
        }

        public void OnLocomotionUpdate(Vector3 velocity, float normalizedSpeed, float deltaTime)
        {
            if (_animation == null || _idle == null) return;
            Vector3 flat = velocity;
            flat.y = 0f;
            _speed = Mathf.Lerp(_speed, flat.magnitude, 1f - Mathf.Exp(-10f * deltaTime));

            if (_speed < 0.15f) Play(_idle, 1f, FadeSeconds);
            else if (_speed < RunAbove) Play(_walk, Mathf.Clamp(_speed / WalkClipSpeed, 0.5f, 1.8f), FadeSeconds);
            else Play(_run, Mathf.Clamp(_speed / RunClipSpeed, 0.6f, 1.6f), FadeSeconds);
        }

        void Play(string clip, float speed, float fade)
        {
            _animation[clip].speed = speed;
            if (_current == clip) return;
            _current = clip;
            if (fade > 0f) _animation.CrossFade(clip, fade);
            else _animation.Play(clip);
        }
    }
}
