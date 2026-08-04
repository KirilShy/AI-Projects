using UnityEngine;

namespace NSWorld.World
{
    /// <summary>
    /// A street light whose lamp and emissive housing are switched together by
    /// <see cref="DayNightCycle"/>. Uses a MaterialPropertyBlock so hundreds of lights share one
    /// material and produce no per-instance material allocations.
    /// </summary>
    [AddComponentMenu("NS World/World/Street Light")]
    public sealed class StreetLight : MonoBehaviour
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [SerializeField] Light lamp;
        [SerializeField] Renderer lampRenderer;
        [SerializeField] Color emissiveColor = new Color(0.68f, 0.85f, 1f);
        [SerializeField] float emissiveIntensity = 6f;
        [Tooltip("Randomised startup delay so a street does not switch on in perfect unison.")]
        [SerializeField] float switchOnJitterSeconds = 1.5f;

        MaterialPropertyBlock _block;
        float _pendingSwitchTime = -1f;
        bool _pendingState;
        bool _isOn = true;

        public bool IsOn => _isOn;

        void Awake()
        {
            if (lamp == null) lamp = GetComponentInChildren<Light>();
            _block = new MaterialPropertyBlock();
            ApplyImmediate(false);
        }

        void Update()
        {
            if (_pendingSwitchTime < 0f || Time.time < _pendingSwitchTime) return;
            _pendingSwitchTime = -1f;
            ApplyImmediate(_pendingState);
        }

        public void SetOn(bool on)
        {
            if (_isOn == on && _pendingSwitchTime < 0f) return;
            _pendingState = on;
            _pendingSwitchTime = Time.time + Random.Range(0f, switchOnJitterSeconds);
        }

        void ApplyImmediate(bool on)
        {
            _isOn = on;
            if (lamp != null) lamp.enabled = on;
            if (lampRenderer == null) return;

            lampRenderer.GetPropertyBlock(_block);
            _block.SetColor(EmissionColorId, on ? emissiveColor * emissiveIntensity : Color.black);
            _block.SetColor(BaseColorId, on ? emissiveColor : new Color(0.15f, 0.16f, 0.18f));
            lampRenderer.SetPropertyBlock(_block);
        }

        public void Configure(Light configuredLamp, Renderer configuredRenderer)
        {
            lamp = configuredLamp;
            lampRenderer = configuredRenderer;
        }
    }
}
