using UnityEngine;
using UnityEngine.AI;

namespace NSWorld.Presentation
{
    /// <summary>
    /// The operator's body in walk mode: a person-sized capsule that collides with the district and
    /// that citizens steer around. Walking among agents at eye level is a different question from
    /// watching them from above — "does this street feel busy, do people give way" — so the body has
    /// to be solid, not a camera drifting through geometry.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class WalkerBody : MonoBehaviour
    {
        const float Height = 1.8f;
        const float EyeHeight = 1.65f;
        const float Gravity = -20f;
        const float FallResetDepth = -30f;

        CharacterController _controller;
        float _verticalSpeed;
        Vector3 _lastGroundedPosition;

        public Vector3 EyePosition => transform.position + Vector3.up * EyeHeight;

        public static WalkerBody Create()
        {
            var go = new GameObject("Walker");

            var controller = go.AddComponent<CharacterController>();
            controller.height = Height;
            controller.radius = 0.3f;
            controller.center = Vector3.up * (Height * 0.5f);
            controller.stepOffset = 0.45f;
            controller.slopeLimit = 50f;
            controller.skinWidth = 0.03f;

            // NavMesh agents avoid obstacles, not colliders: without this, citizens walk straight
            // into the walker and get shoved sideways by the character controller.
            var obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Capsule;
            obstacle.radius = 0.35f;
            obstacle.height = Height;
            obstacle.center = Vector3.up * (Height * 0.5f);
            obstacle.carving = false;

            return go.AddComponent<WalkerBody>();
        }

        void Awake() => _controller = GetComponent<CharacterController>();

        /// <summary>Teleports the walker so its feet stand at <paramref name="feet"/>.</summary>
        public void PlaceAt(Vector3 feet)
        {
            // A CharacterController overrides transform writes while enabled.
            _controller.enabled = false;
            transform.position = feet;
            _controller.enabled = true;
            _verticalSpeed = 0f;
            _lastGroundedPosition = feet;
        }

        /// <param name="input">Planar input, x = strafe, y = forward.</param>
        /// <param name="yaw">Facing, in degrees.</param>
        public void Move(Vector2 input, float yaw, float speed, float deltaTime)
        {
            Vector3 planar = Quaternion.Euler(0f, yaw, 0f) * new Vector3(input.x, 0f, input.y);
            if (planar.sqrMagnitude > 1f) planar.Normalize();

            // A small constant downward push keeps isGrounded stable when walking down kerbs.
            if (_controller.isGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f;
            _verticalSpeed += Gravity * deltaTime;

            _controller.Move((planar * speed + Vector3.up * _verticalSpeed) * deltaTime);

            if (_controller.isGrounded) _lastGroundedPosition = transform.position;
            else if (transform.position.y < FallResetDepth) PlaceAt(_lastGroundedPosition);
        }
    }
}
