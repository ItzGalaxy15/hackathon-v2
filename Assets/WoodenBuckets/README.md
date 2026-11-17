# Wooden Buckets — stylized hand-painted props (URP)

Documentation of the Wooden Buckets pack: quick start, contents, the props, PBR and Unlit variants, notes.

11 game-ready wooden props: buckets, tubs, vats and kegs with iron hoops and straps, painted in a stylized hand-painted manner.

Made with Unity 6000.2.6f2 and the Universal Render Pipeline 17.2.0.

## Quick start

1. Use a project with the Universal Render Pipeline.
2. Open `Demo/WoodenBuckets_Demo.unity` to see every prop: PBR in front, Unlit behind.
3. Drag a prefab from `Prefabs/PBR/` or `Prefabs/Unlit/` into your scene. No scripts or setup are needed.

## Contents

- `Models/` — one FBX per prop: LOD0, LOD1, LOD2 and a simple convex collider mesh. Real-world scale (1 unit = 1 m), pivot at the bottom centre, Y up.
- `Textures/<prop>/` — 2048 px PNG, one texture set per prop shared by the wood and the iron:
  - `_BaseColor` (sRGB): hand-painted colour with the shading, ambient occlusion, dark seams and light edges painted in;
  - `_Normal` (normal map, OpenGL / +Y): baked from the high-poly model;
  - `_MetallicSmoothness` (linear): R metallic = 0, A smoothness = 0.15, flat;
  - `_Unlit` (sRGB): the base colour with a soft light baked in, for unlit shaders.
  - No separate ambient occlusion map: the occlusion is painted into the base colour, so the Occlusion slot of the materials is empty.
- `Materials/PBR/` — URP Lit materials (specular highlights and environment reflections off, as fits the painted look).
- `Materials/Unlit/` — URP Unlit materials using the `_Unlit` textures.
- `Prefabs/PBR/` and `Prefabs/Unlit/` — one prefab per prop: LOD Group with three levels, convex MeshCollider, marked static.
- `Demo/WoodenBuckets_Demo.unity` — all props in a row: PBR in front, Unlit behind.

## Props

Triangles per LOD and the collider, size of LOD0 (width × height × depth, metres), LOD Group transition heights (screen relative), and the handle ears (the loops at the top of the main straps), kept in every LOD.

| Prop | Prefab | LOD0 tris | LOD1 tris | LOD2 tris | Collider tris | Size, m | LOD transitions | Handle ears in LOD0 / 1 / 2 |
|---|---|---|---|---|---|---|---|---|
| Classic bucket, 14 staves | `bucket_classic` | 1252 | 1196 | 772 | 48 | 0.37 × 0.37 × 0.37 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Sturdy bucket, 12 staves | `bucket_sturdy` | 1212 | 1164 | 708 | 48 | 0.42 × 0.40 × 0.40 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Tall bucket, 16 staves | `bucket_tall` | 1308 | 1244 | 820 | 48 | 0.39 × 0.45 × 0.38 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Wide tub, 20 staves | `tub_wide` | 1308 | 1228 | 868 | 48 | 0.74 × 0.29 × 0.72 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Heavy tub, 24 staves | `tub_heavy` | 1460 | 1364 | 972 | 48 | 0.88 × 0.32 × 0.84 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Shallow tub, 18 staves | `tub_shallow` | 1156 | 1084 | 788 | 48 | 0.73 × 0.23 × 0.72 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Vat, 18 staves | `vat_classic` | 1380 | 1308 | 852 | 48 | 0.60 × 0.72 × 0.59 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Big vat, 22 staves | `vat_big` | 1532 | 1444 | 956 | 48 | 0.78 × 0.92 × 0.75 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Straight vat, 16 staves | `vat_straight` | 1308 | 1244 | 820 | 48 | 0.48 × 0.60 × 0.47 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Small keg, 12 staves | `keg_small` | 1252 | 1204 | 716 | 48 | 0.35 × 0.50 × 0.33 | 0.25 / 0.125 / 0.01 | yes / yes / yes |
| Tall keg, 14 staves | `keg_tall` | 1268 | 1212 | 756 | 48 | 0.38 × 0.55 × 0.38 | 0.25 / 0.125 / 0.01 | yes / yes / yes |

## PBR or Unlit

- **PBR prefabs** react to your scene lights and shadows. The painted shading in the base colour keeps the hand-painted look under plain lighting.
- **Unlit prefabs** ignore scene lights: the light is baked into the `_Unlit` texture (soft light from above, key from the front-right). Use them for mobile, for stylized scenes without real-time lights, or when you want the props to look exactly as painted. They neither receive nor cast real-time shadows (the URP Unlit shader has no shadow pass); add a blob shadow or bake lighting if you need contact shadows.
- To switch a placed prop, replace the prefab, or assign the matching material from `Materials/Unlit/` to its renderers.

## Notes

- Requires the Universal Render Pipeline. The materials use the built-in URP Lit and Unlit shaders.
- Mesh Read/Write is off; enable it in the model import settings if you need the meshes on the CPU at runtime.
- Prefabs are marked static. Clear the Static flag if you want to move or simulate them.
- The renderers cast two-sided shadows (Cast Shadows: Two Sided). The staves and hoops are separate pieces, and with one-sided casting the default URP shadow bias lets light through the seams between them. If you switch a renderer back to On, lower Normal Bias in your URP asset (0 removes the leaks).

## Version history

- **1.1** — the renderers cast two-sided shadows: no more light leaks through the seams between the staves and hoops in the shadows. The flat white ambient occlusion maps are removed (the occlusion is painted into the base colour); the look is unchanged.
- **1.0** — initial release.
