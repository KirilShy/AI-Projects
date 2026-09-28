using NSWorld.Navigation;
using UnityEngine;

namespace NSWorld.Robotics
{
    public enum RobotRole
    {
        Cleaner = 0,
        Delivery = 1,
        Repair = 2
    }

    public enum RobotStatus
    {
        Idle = 0,
        Moving = 1,
        Working = 2,
        Charging = 3,
        LowBattery = 4
    }

    /// <summary>
    /// Everything a robot shows on the outside: a status light you can read from across the street,
    /// and the moving parts that make its job legible — brushes that spin while sweeping, a lid that
    /// opens to load a parcel, a mast that telescopes up to a lamp head and throws sparks.
    ///
    /// Purely presentational: actions tell it what is happening, it never decides anything.
    /// </summary>
    [AddComponentMenu("NS World/Robotics/Robot Body")]
    public sealed class RobotBody : MonoBehaviour, ILocomotionAnimator
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public Renderer StatusLight;
        public Renderer Beacon;
        public Transform[] Brushes;
        public Transform[] Wheels;
        public float WheelRadius = 0.12f;
        public Transform Lid;
        public GameObject Cargo;
        public Transform Mast;
        public Transform MastTool;
        public Light Spark;
        public Renderer SparkGlow;
        public float MastWorkingHeight = 6.4f;

        MaterialPropertyBlock _block;
        RobotStatus _status = RobotStatus.Idle;
        bool _working;
        bool _lidOpen;
        float _speed;
        float _wheelAngle;
        float _brushAngle;
        float _mastHeight = 0.25f;
        float _mastTarget = 0.25f;

        public RobotStatus Status => _status;

        void Awake()
        {
            _block = new MaterialPropertyBlock();
            if (Cargo != null) Cargo.SetActive(false);
            SetSparks(false);
            ApplyStatusColor(1f);
        }

        public void SetStatus(RobotStatus status)
        {
            _status = status;
            ApplyStatusColor(1f);
        }

        /// <summary>Work animation on/off. <paramref name="useMast"/> extends the repair mast.</summary>
        public void SetWorking(bool working, bool useMast = false)
        {
            _working = working;
            _mastTarget = working && useMast ? MastWorkingHeight : 0.25f;
            if (!working) SetSparks(false);
        }

        public void SetLidOpen(bool open) => _lidOpen = open;

        public void SetCargo(bool carrying)
        {
            if (Cargo != null) Cargo.SetActive(carrying);
        }

        public void OnLocomotionUpdate(Vector3 velocity, float normalizedSpeed, float deltaTime) =>
            _speed = velocity.magnitude;

        void Update()
        {
            float dt = Time.deltaTime;

            if (Wheels != null && Wheels.Length > 0)
            {
                _wheelAngle = (_wheelAngle + _speed * dt / Mathf.Max(0.02f, WheelRadius) * Mathf.Rad2Deg) % 360f;
                for (int i = 0; i < Wheels.Length; i++)
                    Wheels[i].localRotation = Quaternion.Euler(_wheelAngle, 0f, 90f);
            }

            if (Brushes != null && _working)
            {
                _brushAngle = (_brushAngle + 720f * dt) % 360f;
                for (int i = 0; i < Brushes.Length; i++)
                    Brushes[i].localRotation = Quaternion.Euler(0f, i % 2 == 0 ? _brushAngle : -_brushAngle, 0f);
            }

            if (Beacon != null)
            {
                bool flash = _working && Mathf.Repeat(Time.time * 2.5f, 1f) < 0.5f;
                Beacon.GetPropertyBlock(_block);
                _block.SetColor(EmissionColorId, new Color(1f, 0.55f, 0.08f) * (flash ? 6f : 0.4f));
                Beacon.SetPropertyBlock(_block);
            }

            if (Lid != null)
            {
                float target = _lidOpen ? -70f : 0f;
                float current = Lid.localEulerAngles.x > 180f ? Lid.localEulerAngles.x - 360f : Lid.localEulerAngles.x;
                Lid.localRotation = Quaternion.Euler(Mathf.MoveTowards(current, target, 120f * dt), 0f, 0f);
            }

            if (Mast != null)
            {
                _mastHeight = Mathf.MoveTowards(_mastHeight, _mastTarget, 2.2f * dt);
                Mast.localScale = new Vector3(Mast.localScale.x, _mastHeight * 0.5f, Mast.localScale.z);
                Mast.localPosition = new Vector3(Mast.localPosition.x, MastBaseY + _mastHeight * 0.5f, Mast.localPosition.z);
                if (MastTool != null)
                    MastTool.localPosition = new Vector3(MastTool.localPosition.x, MastBaseY + _mastHeight + 0.1f,
                        MastTool.localPosition.z);

                bool atTop = _working && Mathf.Abs(_mastHeight - _mastTarget) < 0.05f && _mastTarget > 1f;
                SetSparks(atTop && Random.value < 0.6f);
            }

            if (_status == RobotStatus.Charging)
                ApplyStatusColor(0.45f + 0.55f * Mathf.Abs(Mathf.Sin(Time.time * 2f)));
            else if (_status == RobotStatus.LowBattery)
                ApplyStatusColor(Mathf.Repeat(Time.time * 1.5f, 1f) < 0.5f ? 1f : 0.15f);
        }

        /// <summary>Height of the mast's base in the body's local space, set by the factory.</summary>
        public float MastBaseY { get; set; }

        void SetSparks(bool on)
        {
            if (Spark != null)
            {
                Spark.enabled = on;
                if (on) Spark.intensity = Random.Range(4f, 14f);
            }
            if (SparkGlow != null) SparkGlow.enabled = on;
        }

        void ApplyStatusColor(float brightness)
        {
            if (StatusLight == null || _block == null) return;
            Color color = _status switch
            {
                RobotStatus.Moving => new Color(0.2f, 0.85f, 1f),
                RobotStatus.Working => new Color(0.25f, 1f, 0.35f),
                RobotStatus.Charging => new Color(0.25f, 0.4f, 1f),
                RobotStatus.LowBattery => new Color(1f, 0.15f, 0.1f),
                _ => new Color(0.85f, 0.9f, 1f)
            };
            StatusLight.GetPropertyBlock(_block);
            _block.SetColor(EmissionColorId, color * 3.5f * brightness);
            _block.SetColor(BaseColorId, color);
            StatusLight.SetPropertyBlock(_block);
        }
    }
}
