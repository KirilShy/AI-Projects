using NSWorld.Navigation;
using UnityEngine;

namespace NSWorld.Agents.Citizens
{
    /// <summary>
    /// Phase 1 stand-in for character animation: a walk bob and a forward lean scaled by speed.
    ///
    /// It exists because motion sells life far more than mesh quality does — a static capsule
    /// sliding along a path reads as broken, the same capsule with a gait reads as a placeholder.
    /// In Phase 2 this component is replaced by an Animator-driven implementation of the same
    /// <see cref="ILocomotionAnimator"/> interface; nothing else in the project changes.
    /// </summary>
    [AddComponentMenu("NS World/Agents/Placeholder Body Animator")]
    public sealed class PlaceholderBodyAnimator : MonoBehaviour, ILocomotionAnimator
    {
        [SerializeField] float bobHeight = 0.055f;
        [SerializeField] float bobFrequency = 4.4f;
        [SerializeField] float leanDegrees = 6.5f;
        [SerializeField] float smoothing = 9f;
        [SerializeField] float legSwingDegrees = 30f;
        [SerializeField] float armSwingDegrees = 24f;

        [Header("Limbs (optional — a simple body just bobs)")]
        public Transform LeftLeg;
        public Transform RightLeg;
        public Transform LeftArm;
        public Transform RightArm;

        Vector3 _restLocalPosition;
        float _phase;
        float _smoothedSpeed;

        void Awake()
        {
            _restLocalPosition = transform.localPosition;
            // Desynchronise the gait across the population.
            _phase = Random.value * Mathf.PI * 2f;
        }

        public void OnLocomotionUpdate(Vector3 velocity, float normalizedSpeed, float deltaTime)
        {
            _smoothedSpeed = Mathf.Lerp(_smoothedSpeed, normalizedSpeed,
                1f - Mathf.Exp(-smoothing * deltaTime));

            _phase += deltaTime * bobFrequency * Mathf.PI * 2f * Mathf.Max(_smoothedSpeed, 0.05f);

            float bob = Mathf.Abs(Mathf.Sin(_phase)) * bobHeight * _smoothedSpeed;
            transform.localPosition = _restLocalPosition + new Vector3(0f, bob, 0f);

            float sway = Mathf.Sin(_phase) * 2.2f * _smoothedSpeed;
            transform.localRotation = Quaternion.Euler(
                leanDegrees * _smoothedSpeed, 0f, sway);

            // Gait: legs swing opposite each other, each arm opposite its leg. |sin| above peaks twice
            // per cycle — once per footfall — so the limbs share its phase.
            float stride = Mathf.Sin(_phase) * _smoothedSpeed;
            Swing(LeftLeg, stride * legSwingDegrees);
            Swing(RightLeg, -stride * legSwingDegrees);
            Swing(LeftArm, -stride * armSwingDegrees);
            Swing(RightArm, stride * armSwingDegrees);
        }

        static void Swing(Transform limb, float degrees)
        {
            if (limb != null) limb.localRotation = Quaternion.Euler(degrees, 0f, 0f);
        }
    }
}
