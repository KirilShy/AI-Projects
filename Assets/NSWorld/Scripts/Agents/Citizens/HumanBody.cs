using System.Collections.Generic;
using NSWorld.Navigation;
using UnityEngine;

namespace NSWorld.Agents.Citizens
{
    /// <summary>
    /// Joint transforms of a stylised person, filled in by <see cref="HumanBodyBuilder"/> and driven by
    /// <see cref="HumanGait"/>.
    /// </summary>
    public sealed class HumanRig
    {
        public Transform Pelvis, Torso, Head;
        public Transform LeftHip, LeftKnee, LeftAnkle, RightHip, RightKnee, RightAnkle;
        public Transform LeftShoulder, LeftElbow, RightShoulder, RightElbow;
        public float Height;
    }

    /// <summary>
    /// Builds a low-poly person with a real skeleton — hips, knees and ankles; shoulders and elbows —
    /// in adult proportions, and dresses it: trousers or a skirt, shirt or jacket, hair or a hat,
    /// sometimes a backpack or a shopping bag. The look matches the city: clean faceted shapes rather
    /// than smooth capsules.
    /// </summary>
    public sealed class HumanBodyBuilder
    {
        static readonly Color[] SkinTones =
        {
            new Color(0.96f, 0.80f, 0.69f), new Color(0.90f, 0.72f, 0.58f), new Color(0.78f, 0.57f, 0.42f),
            new Color(0.63f, 0.44f, 0.31f), new Color(0.45f, 0.30f, 0.21f), new Color(0.33f, 0.22f, 0.16f)
        };

        static readonly Color[] HairColours =
        {
            new Color(0.08f, 0.06f, 0.05f), new Color(0.22f, 0.14f, 0.08f), new Color(0.45f, 0.30f, 0.16f),
            new Color(0.78f, 0.62f, 0.36f), new Color(0.62f, 0.62f, 0.64f), new Color(0.55f, 0.18f, 0.08f)
        };

        static readonly Color[] TopColours =
        {
            new Color(0.85f, 0.85f, 0.87f), new Color(0.14f, 0.16f, 0.2f), new Color(0.2f, 0.33f, 0.55f),
            new Color(0.62f, 0.16f, 0.18f), new Color(0.24f, 0.45f, 0.35f), new Color(0.85f, 0.62f, 0.2f),
            new Color(0.5f, 0.35f, 0.6f), new Color(0.9f, 0.5f, 0.45f), new Color(0.35f, 0.55f, 0.7f),
            new Color(0.45f, 0.42f, 0.38f)
        };

        static readonly Color[] BottomColours =
        {
            new Color(0.16f, 0.22f, 0.38f), new Color(0.1f, 0.1f, 0.12f), new Color(0.62f, 0.56f, 0.44f),
            new Color(0.34f, 0.35f, 0.38f), new Color(0.22f, 0.28f, 0.22f), new Color(0.3f, 0.2f, 0.16f)
        };

        readonly System.Func<Color, Material> _material;
        readonly Dictionary<string, Mesh> _meshes = new Dictionary<string, Mesh>();

        public HumanBodyBuilder(System.Func<Color, Material> material) => _material = material;

        public HumanRig Build(Transform root, System.Random random, float baseHeight)
        {
            float h = baseHeight * (0.9f + (float)random.NextDouble() * 0.14f);
            bool feminine = random.NextDouble() < 0.5;
            bool skirt = feminine && random.NextDouble() < 0.45;

            Color skin = SkinTones[random.Next(SkinTones.Length)];
            Color hair = HairColours[random.Next(HairColours.Length)];
            Color top = TopColours[random.Next(TopColours.Length)];
            Color bottom = BottomColours[random.Next(BottomColours.Length)];
            Color shoes = random.NextDouble() < 0.7 ? new Color(0.08f, 0.08f, 0.09f) : new Color(0.9f, 0.9f, 0.92f);
            bool jacket = random.NextDouble() < 0.3;
            Color jacketColour = BottomColours[random.Next(BottomColours.Length)] * 0.9f;

            Material skinM = _material(skin), topM = _material(top), bottomM = _material(bottom);
            Material shoeM = _material(shoes), hairM = _material(hair);

            // Proportions as fractions of height (≈ 7.5 heads tall).
            float legLength = h * 0.47f;
            float thigh = legLength * 0.52f, shin = legLength * 0.48f - 0.06f;
            float hipY = legLength + 0.06f;
            float torsoHeight = h * 0.29f;
            float shoulderWidth = feminine ? h * 0.215f : h * 0.245f;
            float hipWidth = feminine ? h * 0.2f : h * 0.185f;
            float upperArm = h * 0.17f, forearm = h * 0.15f;

            var rig = new HumanRig { Height = h };

            rig.Pelvis = Joint(root, "Pelvis", new Vector3(0f, hipY, 0f));
            Part(rig.Pelvis, "Hips", Tapered(hipWidth, 0.2f, hipWidth * 0.92f, 0.19f, 0.16f), new Vector3(0f, -0.08f, 0f),
                skirt ? topM : bottomM);

            // Legs: hip → knee → ankle → foot. Parts hang below their joint.
            rig.LeftHip = Joint(rig.Pelvis, "LeftHip", new Vector3(-hipWidth * 0.26f, -0.05f, 0f));
            rig.RightHip = Joint(rig.Pelvis, "RightHip", new Vector3(hipWidth * 0.26f, -0.05f, 0f));
            foreach (bool left in new[] { true, false })
            {
                Transform hip = left ? rig.LeftHip : rig.RightHip;
                Material thighM = skirt ? skinM : bottomM;
                Part(hip, "Thigh", Tapered(0.14f, 0.15f, 0.1f, 0.11f, thigh), new Vector3(0f, -thigh, 0f), thighM);
                Transform knee = Joint(hip, "Knee", new Vector3(0f, -thigh, 0f));
                Part(knee, "Shin", Tapered(0.1f, 0.11f, 0.075f, 0.085f, shin), new Vector3(0f, -shin, 0f), thighM);
                Transform ankle = Joint(knee, "Ankle", new Vector3(0f, -shin, 0f));
                Part(ankle, "Foot", Tapered(0.1f, 0.25f, 0.09f, 0.22f, 0.07f), new Vector3(0f, -0.06f, 0.05f), shoeM);
                if (left) { rig.LeftKnee = knee; rig.LeftAnkle = ankle; }
                else { rig.RightKnee = knee; rig.RightAnkle = ankle; }
            }

            if (skirt)
                Part(rig.Pelvis, "Skirt", Tapered(hipWidth * 1.4f, 0.32f, hipWidth * 1.02f, 0.22f, thigh * 1.05f),
                    new Vector3(0f, -thigh * 1.05f + 0.02f, 0f), bottomM);

            // Torso: tapered from waist to shoulders.
            rig.Torso = Joint(rig.Pelvis, "Torso", new Vector3(0f, 0.02f, 0f));
            Material torsoM = jacket ? _material(jacketColour) : topM;
            Part(rig.Torso, "Chest", Tapered(hipWidth * 0.9f, 0.19f, shoulderWidth, 0.23f, torsoHeight), Vector3.zero, torsoM);
            if (jacket)
                Part(rig.Torso, "ShirtFront", Tapered(0.1f, 0.02f, 0.14f, 0.02f, torsoHeight * 0.9f),
                    new Vector3(0f, torsoHeight * 0.08f, 0.113f), topM);

            Part(rig.Torso, "Neck", Tapered(0.09f, 0.09f, 0.08f, 0.08f, 0.09f), new Vector3(0f, torsoHeight, 0f), skinM);
            rig.Head = Joint(rig.Torso, "Head", new Vector3(0f, torsoHeight + 0.08f, 0.01f));
            BuildHead(rig.Head, random, h, skinM, hairM, feminine);

            // Arms: shoulder → elbow → hand, just inside the shoulder line.
            float shoulderY = torsoHeight - 0.05f;
            rig.LeftShoulder = Joint(rig.Torso, "LeftShoulder", new Vector3(-shoulderWidth * 0.5f - 0.03f, shoulderY, 0f));
            rig.RightShoulder = Joint(rig.Torso, "RightShoulder", new Vector3(shoulderWidth * 0.5f + 0.03f, shoulderY, 0f));
            foreach (bool left in new[] { true, false })
            {
                Transform shoulder = left ? rig.LeftShoulder : rig.RightShoulder;
                Material sleeve = jacket ? torsoM : (random.NextDouble() < 0.35 ? skinM : topM);
                Part(shoulder, "UpperArm", Tapered(0.085f, 0.09f, 0.07f, 0.075f, upperArm), new Vector3(0f, -upperArm, 0f), sleeve);
                Transform elbow = Joint(shoulder, "Elbow", new Vector3(0f, -upperArm, 0f));
                Part(elbow, "Forearm", Tapered(0.065f, 0.07f, 0.055f, 0.06f, forearm), new Vector3(0f, -forearm, 0f),
                    jacket ? torsoM : skinM);
                Part(elbow, "Hand", Tapered(0.06f, 0.05f, 0.05f, 0.04f, 0.09f), new Vector3(0f, -forearm - 0.09f, 0f), skinM);
                if (left) rig.LeftElbow = elbow;
                else rig.RightElbow = elbow;
            }

            // Accessories.
            double roll = random.NextDouble();
            if (roll < 0.22)
                Part(rig.Torso, "Backpack", Tapered(0.28f, 0.14f, 0.26f, 0.12f, torsoHeight * 0.7f),
                    new Vector3(0f, torsoHeight * 0.2f, -0.18f), _material(TopColours[random.Next(TopColours.Length)] * 0.8f));
            else if (roll < 0.34)
                Part(rig.RightElbow, "Bag", Tapered(0.24f, 0.1f, 0.22f, 0.09f, 0.26f), new Vector3(0f, -forearm - 0.4f, 0f),
                    _material(new Color(0.85f, 0.8f, 0.7f)));

            return rig;
        }

        void BuildHead(Transform head, System.Random random, float h, Material skinM, Material hairM, bool feminine)
        {
            float size = h * 0.125f;
            Part(head, "Skull", Tapered(size * 0.82f, size * 0.9f, size * 0.78f, size * 0.86f, size), Vector3.zero, skinM);
            Part(head, "Nose", Tapered(0.03f, 0.03f, 0.02f, 0.03f, 0.04f), new Vector3(0f, size * 0.4f, size * 0.45f), skinM);

            // A face: without eyes a head reads as a blank block, which is most of what looked "off".
            float front = size * 0.445f;
            Material eyeM = _material(new Color(0.06f, 0.06f, 0.07f));
            foreach (float side in new[] { -1f, 1f })
            {
                Part(head, "Eye", Tapered(0.028f, 0.012f, 0.028f, 0.012f, 0.03f),
                    new Vector3(side * size * 0.19f, size * 0.52f, front), eyeM);
                Part(head, "Brow", Tapered(0.05f, 0.012f, 0.05f, 0.012f, 0.012f),
                    new Vector3(side * size * 0.19f, size * 0.64f, front), hairM);
            }
            Part(head, "Mouth", Tapered(0.05f, 0.01f, 0.05f, 0.01f, 0.01f), new Vector3(0f, size * 0.22f, front - 0.004f),
                _material(new Color(0.45f, 0.22f, 0.2f)));

            double style = random.NextDouble();
            if (style < 0.12)
            {
                // Beanie or cap in a clothing colour.
                Material hat = _material(TopColours[random.Next(TopColours.Length)]);
                Part(head, "Hat", Tapered(size * 0.9f, size * 0.96f, size * 0.7f, size * 0.74f, size * 0.42f),
                    new Vector3(0f, size * 0.72f, -0.005f), hat);
                if (random.NextDouble() < 0.5)
                    Part(head, "Brim", Tapered(size * 0.8f, size * 0.5f, size * 0.8f, size * 0.5f, 0.02f),
                        new Vector3(0f, size * 0.74f, size * 0.55f), hat);
                return;
            }
            if (style < 0.2) return; // bald / shaved

            // Cap of hair over the top and back of the skull.
            Part(head, "Hair", Tapered(size * 0.88f, size * 0.95f, size * 0.7f, size * 0.8f, size * 0.36f),
                new Vector3(0f, size * 0.7f, -0.015f), hairM);
            Part(head, "HairBack", Tapered(size * 0.86f, size * 0.25f, size * 0.84f, size * 0.25f, size * 0.7f),
                new Vector3(0f, size * 0.25f, -size * 0.36f), hairM);

            if (feminine && style < 0.75)
                Part(head, "LongHair", Tapered(size * 0.8f, size * 0.22f, size * 0.9f, size * 0.25f, size * 1.2f),
                    new Vector3(0f, -size * 0.5f, -size * 0.36f), hairM);
            else if (feminine)
                Part(head, "Bun", Tapered(size * 0.4f, size * 0.4f, size * 0.3f, size * 0.3f, size * 0.35f),
                    new Vector3(0f, size * 0.95f, -size * 0.3f), hairM);
        }

        // ------------------------------------------------------------------------------- helpers

        static Transform Joint(Transform parent, string name, Vector3 localPosition)
        {
            var joint = new GameObject(name).transform;
            joint.SetParent(parent, false);
            joint.localPosition = localPosition;
            return joint;
        }

        static void Part(Transform parent, string name, Mesh mesh, Vector3 localPosition, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
        }

        /// <summary>
        /// A box tapering from a bottom rectangle to a top one, base at y = 0, bevelled at the vertical
        /// edges so limbs read as rounded without the smoothness of capsules. Cached by size.
        /// </summary>
        Mesh Tapered(float bottomWidth, float bottomDepth, float topWidth, float topDepth, float height)
        {
            string key = $"{bottomWidth:0.###}|{bottomDepth:0.###}|{topWidth:0.###}|{topDepth:0.###}|{height:0.###}";
            if (_meshes.TryGetValue(key, out Mesh cached)) return cached;

            // Octagonal cross-section: corners cut at 30 % for a softer silhouette.
            Vector3[] Ring(float w, float d, float y)
            {
                float x = w * 0.5f, z = d * 0.5f, cx = x * 0.62f, cz = z * 0.62f;
                return new[]
                {
                    new Vector3(-cx, y, -z), new Vector3(cx, y, -z), new Vector3(x, y, -cz), new Vector3(x, y, cz),
                    new Vector3(cx, y, z), new Vector3(-cx, y, z), new Vector3(-x, y, cz), new Vector3(-x, y, -cz)
                };
            }

            Vector3[] bottom = Ring(bottomWidth, bottomDepth, 0f);
            Vector3[] top = Ring(topWidth, topDepth, height);
            var vertices = new List<Vector3>();
            var triangles = new List<int>();

            for (int i = 0; i < 8; i++)
            {
                int j = (i + 1) % 8;
                int s = vertices.Count;
                vertices.Add(bottom[i]); vertices.Add(bottom[j]); vertices.Add(top[j]); vertices.Add(top[i]);
                triangles.AddRange(new[] { s, s + 2, s + 1, s, s + 3, s + 2 });
            }
            int t = vertices.Count;
            vertices.AddRange(top);
            for (int i = 1; i < 7; i++) triangles.AddRange(new[] { t, t + i + 1, t + i });
            int b = vertices.Count;
            vertices.AddRange(bottom);
            for (int i = 1; i < 7; i++) triangles.AddRange(new[] { b, b + i, b + i + 1 });

            var mesh = new Mesh { name = "HumanPart" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            _meshes[key] = mesh;
            return mesh;
        }
    }

    /// <summary>
    /// A procedural walk cycle driven by distance travelled, not time: one full cycle (two steps)
    /// per stride length, so feet do not skate whatever the speed. Hips swing, knees flex through the
    /// swing phase, feet stay level, arms counter-swing with a soft elbow, the pelvis bobs twice per
    /// cycle and rolls slightly. Standing still eases into a relaxed idle with a slow breath.
    /// </summary>
    [AddComponentMenu("NS World/Agents/Human Gait")]
    public sealed class HumanGait : MonoBehaviour, ILocomotionAnimator
    {
        [SerializeField] float hipSwing = 24f;
        [SerializeField] float kneeFlex = 55f;
        [SerializeField] float armSwing = 20f;

        HumanRig _rig;
        float _phase;
        float _weight;
        float _speed;
        float _pelvisRestY;

        /// <summary>
        /// Walk-cycle phase in radians, growing with distance walked: 2π per stride. The left foot is
        /// furthest forward at π/2 and the right at 3π/2 (mod 2π) — where footstep sounds land.
        /// </summary>
        public float WalkPhase => _phase;

        public void Bind(HumanRig rig)
        {
            _rig = rig;
            _pelvisRestY = rig.Pelvis.localPosition.y;
            _phase = Random.value * Mathf.PI * 2f;
        }

        public void OnLocomotionUpdate(Vector3 velocity, float normalizedSpeed, float deltaTime)
        {
            if (_rig == null) return;
            float speed = new Vector2(velocity.x, velocity.z).magnitude;
            _speed = Mathf.Lerp(_speed, speed, 1f - Mathf.Exp(-8f * deltaTime));
            _weight = Mathf.Lerp(_weight, Mathf.Clamp01(_speed / 0.9f), 1f - Mathf.Exp(-6f * deltaTime));

            float strideLength = _rig.Height * 0.78f; // metres per full cycle (two steps)
            _phase += _speed * deltaTime / strideLength * Mathf.PI * 2f;
            Pose(Time.time);
        }

        void Pose(float time)
        {
            float w = _weight;
            float s = Mathf.Sin(_phase);
            float c = Mathf.Cos(_phase);

            // Legs: hip angle ±, knee bends while that leg swings forward (hip moving forward = cos > 0).
            float leftHip = hipSwing * s * w;
            float rightHip = -leftHip;
            float leftKnee = (6f + kneeFlex * Mathf.Pow(Mathf.Max(0f, c), 1.6f)) * w;
            float rightKnee = (6f + kneeFlex * Mathf.Pow(Mathf.Max(0f, -c), 1.6f)) * w;

            // Unity's X rotation tips a hanging limb forward for negative angles.
            SetX(_rig.LeftHip, -leftHip);
            SetX(_rig.RightHip, -rightHip);
            SetX(_rig.LeftKnee, leftKnee);
            SetX(_rig.RightKnee, rightKnee);
            // Keep feet near level: undo the leg's accumulated pitch, with a little toe-off.
            SetX(_rig.LeftAnkle, leftHip - leftKnee - 4f * w);
            SetX(_rig.RightAnkle, rightHip - rightKnee - 4f * w);

            // Arms counter-swing their opposite leg; elbows stay softly bent, more on the forward swing.
            float leftArm = -armSwing * s * w;
            SetX(_rig.LeftShoulder, -leftArm);
            SetX(_rig.RightShoulder, leftArm);
            SetX(_rig.LeftElbow, -(10f + 14f * Mathf.Max(0f, -s)) * Mathf.Lerp(0.5f, 1f, w));
            SetX(_rig.RightElbow, -(10f + 14f * Mathf.Max(0f, s)) * Mathf.Lerp(0.5f, 1f, w));
            // Arms hang slightly out from the body.
            _rig.LeftShoulder.localRotation *= Quaternion.Euler(0f, 0f, -4f);
            _rig.RightShoulder.localRotation *= Quaternion.Euler(0f, 0f, 4f);

            // Pelvis: two bobs per cycle, slight roll towards the stance leg; torso counter-twists.
            float bob = (Mathf.Abs(c) - 0.5f) * 0.045f * w;
            float breath = Mathf.Sin(time * 1.6f + _phase) * 0.004f * (1f - w);
            _rig.Pelvis.localPosition = new Vector3(0f, _pelvisRestY + bob + breath, 0f);
            _rig.Pelvis.localRotation = Quaternion.Euler(0f, 5f * s * w, 3f * s * w);
            _rig.Torso.localRotation = Quaternion.Euler(3f * w, -9f * s * w, -3f * s * w);
            _rig.Head.localRotation = Quaternion.Euler(0f, 4f * s * w, 0f);
        }

        static void SetX(Transform joint, float degrees)
        {
            if (joint != null) joint.localRotation = Quaternion.Euler(degrees, 0f, 0f);
        }
    }
}
