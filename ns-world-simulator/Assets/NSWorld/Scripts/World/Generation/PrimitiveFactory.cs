using Unity.AI.Navigation;
using UnityEngine;

namespace NSWorld.World.Generation
{
    /// <summary>
    /// Thin helpers for building procedural geometry, including the NavMesh area tagging that makes
    /// the district navigable correctly.
    ///
    /// The walkability rule is expressed here once: pavement, crossings, parks and plazas are
    /// walkable; road surfaces and buildings are not. Because the pedestrian NavMesh is carved from
    /// that geometry, citizens keep to the pavement and cross at crossings as a consequence of the
    /// world's shape rather than of a rule in their behaviour code.
    /// </summary>
    public static class PrimitiveFactory
    {
        /// <summary>Creates an axis-aligned box. <paramref name="center"/> is the box centre.</summary>
        public static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size,
            Material material, bool walkable, bool collider = true)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localScale = size;

            if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;

            if (!collider)
            {
                Collider c = go.GetComponent<Collider>();
                if (c != null) Object.DestroyImmediate(c);
            }

            MarkNavigation(go, walkable);
            return go;
        }

        /// <summary>Creates a slab from its top surface height, which is how city geometry is authored.</summary>
        public static GameObject Slab(Transform parent, string name, Vector2 centerXZ, Vector2 sizeXZ,
            float topY, float thickness, Material material, bool walkable, bool collider = true)
        {
            var center = new Vector3(centerXZ.x, topY - thickness * 0.5f, centerXZ.y);
            var size = new Vector3(sizeXZ.x, thickness, sizeXZ.y);
            return Box(parent, name, center, size, material, walkable, collider);
        }

        public static GameObject Cylinder(Transform parent, string name, Vector3 center, float radius,
            float height, Material material, bool walkable, bool collider = false)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            // Unity's cylinder primitive is 2 units tall at scale 1.
            go.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
            if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;

            if (!collider)
            {
                Collider c = go.GetComponent<Collider>();
                if (c != null) Object.DestroyImmediate(c);
            }

            MarkNavigation(go, walkable);
            return go;
        }

        public static GameObject Sphere(Transform parent, string name, Vector3 center, float radius,
            Material material, bool collider = false)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localScale = Vector3.one * (radius * 2f);
            if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;

            if (!collider)
            {
                Collider c = go.GetComponent<Collider>();
                if (c != null) Object.DestroyImmediate(c);
            }

            MarkNavigation(go, false);
            return go;
        }

        /// <summary>
        /// A box whose sides carry a window facade at real-world scale. See <see cref="FacadeMesh"/>.
        /// </summary>
        public static GameObject FacadeBox(Transform parent, string name, Vector3 center, Vector3 size,
            Material material, Vector2 module, Vector2Int uvOffset, float floorsBelow, bool collider = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;

            go.AddComponent<MeshFilter>().sharedMesh = FacadeMesh.Get(size, module, uvOffset, floorsBelow);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;

            if (collider) go.AddComponent<BoxCollider>().size = size;

            MarkNavigation(go, false);
            return go;
        }

        public static GameObject Empty(Transform parent, string name, Vector3 localPosition = default)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            return go;
        }

        /// <summary>
        /// Tags geometry for the NavMesh bake. Area 0 is Walkable, area 1 is Not Walkable — both are
        /// Unity built-ins, so no project-settings configuration is needed to open this project.
        /// </summary>
        public static void MarkNavigation(GameObject go, bool walkable)
        {
            if (walkable) return; // area 0 is the surface default
            NavMeshModifier modifier = go.AddComponent<NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1;
        }
    }
}
