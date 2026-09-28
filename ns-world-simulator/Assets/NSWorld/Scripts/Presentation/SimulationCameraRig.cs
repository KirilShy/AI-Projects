using NSWorld.Agents;
using NSWorld.Core;
using UnityEngine;
using UnityEngine.AI;

namespace NSWorld.Presentation
{
    public enum CameraMode
    {
        Orbit = 0,
        FreeFly = 1,
        Follow = 2,
        Walk = 3
    }

    /// <summary>
    /// The operator's camera: orbit the district, fly through it, ride along with a single agent, or
    /// walk its streets in first person.
    ///
    /// Four modes because the questions differ — "what does the district look like", "what is
    /// happening on that street", "what is that one agent doing", and "what is it like to be down
    /// there among them". Follow mode in particular is how you debug an agent's behaviour, so it is a
    /// feature of the simulation tool rather than a nicety.
    /// </summary>
    [AddComponentMenu("NS World/Presentation/Simulation Camera Rig")]
    [RequireComponent(typeof(Camera))]
    public sealed class SimulationCameraRig : MonoBehaviour, ISimulationSystem
    {
        [Header("Mode")]
        [SerializeField] CameraMode mode = CameraMode.Orbit;

        [Header("Orbit")]
        [SerializeField] Vector3 focusPoint = Vector3.zero;
        [SerializeField] float orbitDistance = 95f;
        [SerializeField] float minDistance = 6f;
        [SerializeField] float maxDistance = 380f;
        [SerializeField] float orbitYaw = 40f;
        [SerializeField] float orbitPitch = 33f;

        [Header("Movement")]
        [SerializeField] float moveSpeed = 22f;
        [SerializeField] float boostMultiplier = 3.5f;
        [SerializeField] float lookSensitivity = 0.16f;
        [SerializeField] float zoomSpeed = 900f;
        [SerializeField] float smoothing = 12f;

        [Header("Follow")]
        [SerializeField] Vector3 followOffset = new Vector3(0f, 3.2f, -5.5f);
        [SerializeField] float followLerp = 6f;

        [Header("Walk")]
        [SerializeField] float walkSpeed = 3.2f;
        [SerializeField] float runSpeed = 7f;
        [Tooltip("How far from the view centre to look for a pavement to stand on.")]
        [SerializeField] float walkSpawnSearchRadius = 40f;

        [Header("Attract")]
        [Tooltip("Degrees per real second the camera circles the district behind the main menu.")]
        [SerializeField] float attractOrbitSpeed = 4f;

        SimulationContext _context;
        Camera _camera;
        Vector3 _targetPosition;
        Quaternion _targetRotation;
        float _flyYaw;
        float _flyPitch;
        WalkerBody _walker;
        Vector3 _homeFocus;
        float _homeDistance;
        float _lookScale = 1f;
        bool _inputEnabled = true;
        bool _attract;

        public int InitializationOrder => 200; // last: it frames whatever the world turned out to be

        public CameraMode Mode => mode;
        public Transform FollowTarget { get; private set; }

        /// <summary>
        /// The player's mouse sensitivity, as a multiplier on the authored <c>lookSensitivity</c>.
        /// A multiplier rather than a raw value so retuning the rig does not invalidate saved settings.
        /// </summary>
        public float LookSensitivityScale
        {
            get => _lookScale;
            set => _lookScale = Mathf.Clamp(value, 0.1f, 5f);
        }

        /// <summary>
        /// False while a menu is open: the rig keeps framing (a followed agent is still followed) but
        /// reads no input, and the cursor is freed for the menu. Re-enabling in walk mode re-captures
        /// the cursor, so Resume drops the player straight back into mouse-look.
        /// </summary>
        public bool InputEnabled
        {
            get => _inputEnabled;
            set
            {
                if (_inputEnabled == value) return;
                _inputEnabled = value;
                if (!value) ReleaseCursor();
                else if (mode == CameraMode.Walk) LockCursor();
            }
        }

        /// <summary>
        /// Title-screen backdrop: a slow orbit around the whole district. Switching it on leaves walk
        /// and follow and re-frames the district, so the main menu always opens on the overview.
        /// </summary>
        public bool AttractMode
        {
            get => _attract;
            set
            {
                if (_attract == value) return;
                _attract = value;
                if (!value) return;

                if (mode == CameraMode.Walk) ExitWalk();
                FollowTarget = null;
                mode = CameraMode.Orbit;
                focusPoint = _homeFocus;
                orbitDistance = _homeDistance;
                orbitPitch = Mathf.Clamp(orbitPitch, 22f, 40f);
            }
        }

        public void Initialize(SimulationContext context)
        {
            _context = context;
            context.RegisterService(this);

            Bounds bounds = context.World.DistrictBounds;
            focusPoint = new Vector3(bounds.center.x, 0f, bounds.center.z);
            orbitDistance = Mathf.Clamp(
                Mathf.Max(bounds.size.x, bounds.size.z) * 0.85f, minDistance, maxDistance);
            _homeFocus = focusPoint;
            _homeDistance = orbitDistance;

            ApplyOrbit(instant: true);
        }

        public void Shutdown()
        {
            ReleaseCursor();
            _context = null;
        }

        void Awake()
        {
            _camera = GetComponent<Camera>();
            _targetPosition = transform.position;
            _targetRotation = transform.rotation;
            Vector3 euler = transform.eulerAngles;
            _flyPitch = euler.x;
            _flyYaw = euler.y;

            // The bootstrap may already have framed the district (it runs first); only fall back to
            // the authored orbit when there is no simulation to frame.
            if (_context != null) return;
            _homeFocus = focusPoint;
            _homeDistance = orbitDistance;
        }

        void Update()
        {
            if (_attract)
            {
                orbitYaw += attractOrbitSpeed * Time.unscaledDeltaTime;
                ApplyOrbit(instant: false);
                SmoothTowardsTarget();
                return;
            }

            CameraInputState input = _inputEnabled ? CameraInput.Read() : default;

            if (input.CycleMode) CycleMode();
            if (input.ToggleWalk) ToggleWalk();
            HandleSimulationHotkeys(input);

            if (mode == CameraMode.Walk)
            {
                // No smoothing: in first person any lag between mouse and view reads as sickness.
                UpdateWalk(input);
                transform.SetPositionAndRotation(_targetPosition, _targetRotation);
                return;
            }

            switch (mode)
            {
                case CameraMode.Orbit: UpdateOrbit(input); break;
                case CameraMode.FreeFly: UpdateFreeFly(input); break;
                case CameraMode.Follow: UpdateFollow(input); break;
            }

            SmoothTowardsTarget();
        }

        void SmoothTowardsTarget()
        {
            float t = 1f - Mathf.Exp(-smoothing * Time.unscaledDeltaTime);
            transform.SetPositionAndRotation(
                Vector3.Lerp(transform.position, _targetPosition, t),
                Quaternion.Slerp(transform.rotation, _targetRotation, t));
        }

        float LookSpeed => lookSensitivity * _lookScale;

        void HandleSimulationHotkeys(CameraInputState input)
        {
            if (_context == null) return;

            if (input.TogglePause) _context.Clock.Paused = !_context.Clock.Paused;

            if (Mathf.Abs(input.TimeScaleStep) > 0.01f)
            {
                float scale = _context.Clock.MinutesPerRealSecond;
                _context.Clock.MinutesPerRealSecond = input.TimeScaleStep > 0f
                    ? Mathf.Min(scale * 2f, 240f)
                    : Mathf.Max(scale * 0.5f, 0.0625f);
            }
        }

        void UpdateOrbit(CameraInputState input)
        {
            if (input.OrbitDrag)
            {
                orbitYaw += input.Look.x * LookSpeed * 2f;
                orbitPitch = Mathf.Clamp(orbitPitch - input.Look.y * LookSpeed * 2f, 5f, 88f);
            }

            if (input.PanDrag || input.Move.sqrMagnitude > 0.01f)
            {
                Vector3 right = Quaternion.Euler(0f, orbitYaw, 0f) * Vector3.right;
                Vector3 forward = Quaternion.Euler(0f, orbitYaw, 0f) * Vector3.forward;
                float speed = moveSpeed * (input.Boost ? boostMultiplier : 1f) *
                              Mathf.Clamp(orbitDistance / 80f, 0.35f, 3f);

                Vector2 pan = input.PanDrag
                    ? new Vector2(-input.Look.x, -input.Look.y) * 0.05f
                    : input.Move;

                focusPoint += (right * pan.x + forward * pan.y) * speed * Time.unscaledDeltaTime;
            }

            if (Mathf.Abs(input.Zoom) > 0.0001f)
                orbitDistance = Mathf.Clamp(
                    orbitDistance - input.Zoom * zoomSpeed * Time.unscaledDeltaTime,
                    minDistance, maxDistance);

            ApplyOrbit(instant: false);
        }

        void ApplyOrbit(bool instant)
        {
            Quaternion rotation = Quaternion.Euler(orbitPitch, orbitYaw, 0f);
            _targetPosition = focusPoint - rotation * Vector3.forward * orbitDistance;
            _targetRotation = rotation;

            if (!instant) return;
            transform.SetPositionAndRotation(_targetPosition, _targetRotation);
        }

        void UpdateFreeFly(CameraInputState input)
        {
            if (input.OrbitDrag)
            {
                _flyYaw += input.Look.x * LookSpeed;
                _flyPitch = Mathf.Clamp(_flyPitch - input.Look.y * LookSpeed, -88f, 88f);
            }

            if (Mathf.Abs(input.Zoom) > 0.0001f)
                moveSpeed = Mathf.Clamp(moveSpeed * (1f + input.Zoom * 4f), 2f, 260f);

            _targetRotation = Quaternion.Euler(_flyPitch, _flyYaw, 0f);
            float speed = moveSpeed * (input.Boost ? boostMultiplier : 1f);

            Vector3 motion = _targetRotation * new Vector3(input.Move.x, 0f, input.Move.y) +
                             Vector3.up * input.Ascend;
            _targetPosition += motion * speed * Time.unscaledDeltaTime;
        }

        void UpdateFollow(CameraInputState input)
        {
            if (FollowTarget == null)
            {
                mode = CameraMode.Orbit;
                return;
            }

            if (input.OrbitDrag)
            {
                _flyYaw += input.Look.x * LookSpeed;
                _flyPitch = Mathf.Clamp(_flyPitch - input.Look.y * LookSpeed, -20f, 70f);
            }

            if (Mathf.Abs(input.Zoom) > 0.0001f)
                followOffset.z = Mathf.Clamp(followOffset.z + input.Zoom * 40f, -30f, -2f);

            Quaternion yaw = Quaternion.Euler(0f, _flyYaw, 0f);
            Vector3 desired = FollowTarget.position + yaw * followOffset;

            _targetPosition = Vector3.Lerp(_targetPosition, desired, followLerp * Time.unscaledDeltaTime);
            _targetRotation = Quaternion.LookRotation(
                (FollowTarget.position + Vector3.up * 1.2f) - _targetPosition, Vector3.up);
        }

        void UpdateWalk(CameraInputState input)
        {
            // Esc belongs to the pause menu, which frees the cursor itself; a click re-captures it after
            // focus was lost some other way (alt-tab, the Editor).
            if (input.Select && Cursor.lockState != CursorLockMode.Locked) LockCursor();

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                _flyYaw += input.Look.x * LookSpeed;
                _flyPitch = Mathf.Clamp(_flyPitch - input.Look.y * LookSpeed, -85f, 85f);
            }

            float speed = input.Boost ? runSpeed : walkSpeed;
            _walker.Move(input.Move, _flyYaw, speed, Time.unscaledDeltaTime);

            _targetPosition = _walker.EyePosition;
            _targetRotation = Quaternion.Euler(_flyPitch, _flyYaw, 0f);
        }

        public void ToggleWalk()
        {
            if (mode == CameraMode.Walk)
            {
                ExitWalk();
                return;
            }

            if (_walker == null) _walker = WalkerBody.Create();
            _walker.gameObject.SetActive(true);
            _walker.PlaceAt(FindWalkSpawn());

            _flyYaw = transform.eulerAngles.y;
            _flyPitch = 0f;
            mode = CameraMode.Walk;
            LockCursor();
        }

        void ExitWalk()
        {
            ReleaseCursor();
            _walker.gameObject.SetActive(false);

            // Surface above wherever the walk ended, rather than snapping back to the old view.
            focusPoint = _walker.transform.position;
            orbitDistance = Mathf.Clamp(35f, minDistance, maxDistance);
            orbitYaw = _flyYaw;
            mode = CameraMode.Orbit;
        }

        /// <summary>
        /// The nearest walkable point to what the camera is looking at. Sampling the NavMesh rather
        /// than raycasting puts the walker on a pavement or plaza, never inside a building or on a
        /// road — the same ground rules the citizens live by.
        /// </summary>
        Vector3 FindWalkSpawn()
        {
            Vector3 around = mode == CameraMode.Orbit
                ? focusPoint
                : _camera.transform.position + _camera.transform.forward * 20f;
            around.y = 0f;

            return NavMesh.SamplePosition(around, out NavMeshHit hit, walkSpawnSearchRadius, NavMesh.AllAreas)
                ? hit.position
                : around + Vector3.up * 2f;
        }

        static void LockCursor()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        static void ReleaseCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void CycleMode()
        {
            if (mode == CameraMode.Walk)
            {
                ExitWalk();
                return;
            }

            mode = mode switch
            {
                CameraMode.Orbit => CameraMode.FreeFly,
                CameraMode.FreeFly => FollowTarget != null ? CameraMode.Follow : CameraMode.Orbit,
                _ => CameraMode.Orbit
            };

            if (mode != CameraMode.FreeFly) return;
            Vector3 euler = transform.eulerAngles;
            _flyPitch = euler.x > 180f ? euler.x - 360f : euler.x;
            _flyYaw = euler.y;
            _targetPosition = transform.position;
        }

        public void Follow(Agent agent) => Follow(agent != null ? agent.transform : null);

        /// <summary>Ride along with anything that moves: an agent, a car, a bus.</summary>
        public void Follow(Transform target)
        {
            FollowTarget = target;
            if (target == null) return;

            // Chase distance scales with what is being followed: a pedestrian and a bus need very
            // different framing. Start behind its direction of travel.
            var bounds = new Bounds(target.position, Vector3.zero);
            foreach (Renderer r in target.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
            float size = Mathf.Max(bounds.size.x, bounds.size.z);
            followOffset = new Vector3(0f, Mathf.Max(3.2f, bounds.size.y * 1.3f + 1.6f),
                -Mathf.Max(5.5f, size * 0.6f + 6f));
            if (mode == CameraMode.Walk) ExitWalk();
            mode = CameraMode.Follow;
            _flyYaw = target.eulerAngles.y;
        }

        public void FocusOn(Vector3 point)
        {
            if (mode == CameraMode.Walk) ExitWalk();
            focusPoint = new Vector3(point.x, point.y, point.z);
            mode = CameraMode.Orbit;
            orbitDistance = Mathf.Clamp(orbitDistance, minDistance, 60f);
        }

        public Camera Camera => _camera;
    }
}
