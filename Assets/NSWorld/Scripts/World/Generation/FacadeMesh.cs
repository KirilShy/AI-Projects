using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.World.Generation
{
    /// <summary>
    /// Box meshes whose side UVs are measured in window modules rather than stretched 0–1 per face.
    ///
    /// A Unity cube maps each face to the whole texture, so a 60 m tower and a 6 m kiosk would get the
    /// same eight windows. Here one UV unit on the <see cref="FacadeTextures"/> atlas is exactly one
    /// module (e.g. 3 m wide × 3.4 m tall), so windows keep a constant real-world size and floors line up
    /// across a building's podium, shaft and setback.
    /// </summary>
    public static class FacadeMesh
    {
        static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();

        /// <param name="size">Box size in metres, centred on the origin.</param>
        /// <param name="module">Window module size in metres (width, floor height).</param>
        /// <param name="uvOffset">Offset in whole modules — varies which windows are lit per building.</param>
        /// <param name="floorsBelow">Floors between the building base and this box's bottom edge.</param>
        public static Mesh Get(Vector3 size, Vector2 module, Vector2Int uvOffset, float floorsBelow)
        {
            string key = $"{size.x:0.##}|{size.y:0.##}|{size.z:0.##}|{module.x:0.##}|{module.y:0.##}|" +
                         $"{uvOffset.x}|{uvOffset.y}|{floorsBelow:0.##}";
            if (Cache.TryGetValue(key, out Mesh cached) && cached != null) return cached;

            var vertices = new List<Vector3>(24);
            var normals = new List<Vector3>(24);
            var uvs = new List<Vector2>(24);
            var triangles = new List<int>(36);

            Vector3 h = size * 0.5f;
            float atlas = FacadeTextures.Modules;
            float v0 = (uvOffset.y + floorsBelow) / atlas;
            float v1 = v0 + size.y / module.y / atlas;

            // Four walls, walking round the box so the facade pattern wraps continuously at corners.
            float run = uvOffset.x / atlas;
            AddWall(new Vector3(-h.x, 0f, -h.z), new Vector3(h.x, 0f, -h.z), Vector3.back);
            AddWall(new Vector3(h.x, 0f, -h.z), new Vector3(h.x, 0f, h.z), Vector3.right);
            AddWall(new Vector3(h.x, 0f, h.z), new Vector3(-h.x, 0f, h.z), Vector3.forward);
            AddWall(new Vector3(-h.x, 0f, h.z), new Vector3(-h.x, 0f, -h.z), Vector3.left);

            AddCap(h.y, Vector3.up);
            AddCap(-h.y, Vector3.down);

            var mesh = new Mesh { name = $"Facade_{size.x:0}x{size.y:0}x{size.z:0}" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            Cache[key] = mesh;
            return mesh;

            void AddWall(Vector3 from, Vector3 to, Vector3 normal)
            {
                float width = Vector3.Distance(from, to);
                float u0 = run;
                float u1 = run + width / module.x / atlas;
                run = u1;

                int start = vertices.Count;
                vertices.Add(from + Vector3.down * h.y);
                vertices.Add(to + Vector3.down * h.y);
                vertices.Add(to + Vector3.up * h.y);
                vertices.Add(from + Vector3.up * h.y);
                for (int i = 0; i < 4; i++) normals.Add(normal);
                uvs.Add(new Vector2(u0, v0));
                uvs.Add(new Vector2(u1, v0));
                uvs.Add(new Vector2(u1, v1));
                uvs.Add(new Vector2(u0, v1));

                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1);
                triangles.Add(start); triangles.Add(start + 3); triangles.Add(start + 2);
            }

            void AddCap(float y, Vector3 normal)
            {
                int start = vertices.Count;
                vertices.Add(new Vector3(-h.x, y, -h.z));
                vertices.Add(new Vector3(h.x, y, -h.z));
                vertices.Add(new Vector3(h.x, y, h.z));
                vertices.Add(new Vector3(-h.x, y, h.z));
                for (int i = 0; i < 4; i++)
                {
                    normals.Add(normal);
                    uvs.Add(FacadeTextures.SolidWallUv);
                }

                if (normal.y > 0f)
                {
                    triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1);
                    triangles.Add(start); triangles.Add(start + 3); triangles.Add(start + 2);
                }
                else
                {
                    triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
                    triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
                }
            }
        }
    }
}
