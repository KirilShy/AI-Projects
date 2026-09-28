# Blender → Unity asset workflow

Phase 1 generates the whole district from primitives, so nothing here is required to run the
project. This is the standard the Phase 2 art pass follows, agreed **before** the first asset is
imported — retrofitting scale and pivot conventions across a finished kit is miserable work.

## Blender setup

| Setting | Value | Why |
|---|---|---|
| Unit system | Metric, scale 1.0 | 1 Blender unit = 1 metre = 1 Unity unit |
| Up axis | Z (Blender native) | The FBX exporter converts; do not rotate meshes to compensate |
| Apply transforms | Always, before export | Prevents non-uniform scale on import, which breaks lighting and physics |
| Pivot | Base centre for props and buildings; between the feet for characters | Objects are placed on ground planes, so a base pivot means "position = where it stands" |
| Naming | `SM_` static mesh, `SK_` skinned, `M_` material, `T_` texture | Sorts predictably and reads unambiguously in the Project window |

## Export (FBX)

- Selected Objects · Apply Scalings **FBX All** · Forward `-Z`, Up `Y`
- Apply Unit ✔ · Apply Transform ✔
- Mesh only (no cameras/lights); Armature + Mesh for characters, **Leaf Bones off**
- Triangulate on export, not in the source mesh

## Unity import

- Scale factor 1, **Convert Units ✔**
- Generate Colliders **off** for detail props — a district this dense does not need thousands of
  mesh colliders; add primitive colliders only where something must be clicked or blocked
- Read/Write **off** unless a mesh is procedurally modified at runtime
- Normals: Import · Tangents: Calculate Mikktspace
- Materials: **None** on import, then assign URP materials from `Assets/NSWorld/Art/Materials`.
  Blender's exported materials are never what you want in URP, and letting Unity create them
  produces dozens of unmanaged duplicates.

## Modular building kit (Phase 2 target)

Grid: **4 m** horizontal module, **3.4 m** floor height (matches
`CityDistrictDefinition.floorHeight`).

| Piece | Size | Notes |
|---|---|---|
| `SM_Facade_Ground_4m` | 4 × 3.4 | Entrance variant with a door where POIs attach |
| `SM_Facade_Standard_4m` | 4 × 3.4 | Window variant; emissive mask in the alpha channel |
| `SM_Facade_Corner_4m` | 4 × 4 × 3.4 | |
| `SM_Roof_Cap_4m` | 4 × 4 | Parapet + mechanical plant variants |

Assign prefabs to `CityDistrictDefinition.buildingPrefabs` and the generator instantiates them
instead of procedural boxes, lot by lot — the two can coexist while the kit is being built out.

## LODs

Three levels for buildings (LOD0/1/2 at 100/45/15 % triangles), two for props. Name them
`SM_Thing_LOD0`, `_LOD1`, `_LOD2` and Unity builds the LOD Group automatically on import.

## Emissive night look

Every building material needs an emissive window mask. The district is designed to be seen at night
— that is when a procedural city stops looking procedural — so an asset without an emissive channel
is not finished.
