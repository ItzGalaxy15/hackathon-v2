# hackathon-v2

A Unity 6 project made for the **B&D City, Beauty and Design** assignment. It brings people together: they draw one origami bird together, then let it go. In the virtual city, everyone can see the artworks of others.

A city you walk through, with origami birds you can paint together. A user or multiple users paints a bird's planes, finishes them, and the bird flies away. Each bird leaves a fresh blank one behind.

**Unity version:** 6000.3.9f1 (Universal Render Pipeline)

## Concept

- **Walk around a city.** A third-person character walks a city.
- **Co-create and release.** Strangers draw one origami together, then set it free. This ends up creating a space that shows everyone's art.
- **Paint an origami.** Look at an origami, press **E**, and paint it. Paint lands only where the cursor is, on any layer under it.
- **Share the origami.** Each object can be shared. The first person to open it chooses a mode:
  - **One side** (co-creation): each player claims one plane (or group of planes). Finished planes stay taken.
  - **Free draw**: anyone can paint anywhere on the object.
- **Finish.** Finish drawing ends your plane. The origami flies away only when every plane is finished. Its finish effect plays, and a new blank origami spawns on its spot after a few seconds.
- **Saved.** Paint, claims, modes, and finished objects are saved in a local SQLite database, so they survive restarts.

## Assets and packages

### Project assets (`Assets/`)

| Folder | What it is | Used for |
|---|---|---|
| `Starter Assets/` | Unity Starter Assets (Third Person / First Person controllers, input, animations) | The player controller (`ThirdPersonController`, `StarterAssetsInputs`) |
| `Mini First Person Controller/` | First-person controller sample | Reference only |
| `CubexCube - Free City Pack I/` | Low-poly city models, props, trees, billboards | The environment |
| `Origami/` | `origami.fbx` (a model made of planes) | The paintable origami (base and respawn) |
| `Scenes/Zubi/` | `origami bird with animation.fbx` (Armature with `Armature|Flying` clip) | The flying bird animation |
| `RotterdamExports/` | Terrain/city exports | Environment |
| `Prefabs/` | `PaintCube` (paint test object), `Player`, `GlowParticles` | Prefabs |
| `Paint/` | Our paint code (see below) | Painting, saving, and finish logic |
| `Scripts/` | `OrigamiFlightPath` (flight), plus the older `TextureDrawer*` tool (see *Legacy*) | Flight, legacy drawing |
| `InputSystem_Actions.inputactions` | Input actions | Player and UI input |

### Packages (`Packages/manifest.json`)

- **Universal Render Pipeline** 17.3.0, **Input System** 1.18.0, **Cinemachine** 3.1.7
- **Burst** 1.8.30, **Collections** 2.6.8, **Splines** 2.8.4, **Post Processing** 3.5.4, **Timeline**, **uGUI**
- **SQLite for Unity:** `com.gilzoide.sqlite-net` 1.3.3, from its GitHub tag. It stores the paint data in a local database file.

### Scenes

- `ENV_DEV` is the main working scene for the paint and bird features.

## Paint system (`Assets/Paint/`)

| Script | Role |
|---|---|
| `PaintableCube.cs` | Put on any origami (or other object). Builds its paint texture, UV layout, regions, and collision. Handles finish, respawn, spawn effects, and the side outline and hover overlay. |
| `CubePaintTool.cs` | Put on the Player. Handles E to paint, the mode panel, selecting a plane, the paint UI (color wheel, brightness bar, brush size, eraser, view buttons, Finish drawing), and camera control. |
| `PaintStore.cs` | Local SQLite storage (`paint.db`). Claims, modes, stroke log, finished objects with pose, and restoring objects on start. |
| `CameraCollision.cs` | Keeps the Player camera out of the ground and walls. |

### How painting works

1. **UV layout.** Every triangle of the object gets its own piece of the paint texture. A flat copy of the triangle is packed into the texture at one shared scale, so the brush size is the same everywhere. No UV is shared, so nothing mirrors.
2. **Texel ownership.** Each texel knows which triangle owns it (and up to one overlapping triangle, for folded layers).
3. **Painting.** Each frame, the cursor's ray hits every paintable surface under it. Each hit paints its own triangle at the hit point, using a round brush clipped to that triangle.
4. **Strokes.** Each stroke is saved as points, each with its triangle. Replaying the log rebuilds the paint.

### Regions and planes

- A **region** is the unit that players claim in one-side mode.
- On the Paintable Cube, the **Regions** list maps each plane (by GameObject name) to a region number. Planes with the same number form one region. Planes not in the list aren't paintable in one-side mode.
- For the bird: `Plane → 0`, `Plane.001 → 1`, `Plane.002`, `Plane.003`, `Plane.004 → 2` (one region). That makes 3 regions, shown as `X/3`.

### Finish, flight, and respawn

- **Finish drawing** in one-side mode marks your region done and leaves drawing mode. Press E again to pick another free region.
- The object finishes (its **Finish Effects** play, then it flies with `OrigamiFlightPath`) only when all regions are done. Free-draw objects finish on one click.
- The flight starts after the finish effect ends. The bird's `Armature|Flying` animation plays while it flies.
- After finishing, a new blank copy spawns at the original spot after **Respawn Delay**. The copy gets the same settings, Animator, and Regions list.
- On start, finished objects are restored at their saved pose and keep flying. If the base origami has flown away, a fresh blank one is placed on its spot.

## Opening the project in Unity

### What you need

- **Unity Hub** (unity.com/download) with editor **6000.3.9f1** (Installs tab → Install Editor if it is missing)

### Clone and fetch the large files

First create an empty folder on your desktop or anywhere you'd like. Then open up powershell or command prompt in that folder and do the following:
```powershell
git lfs install
git clone https://github.com/ItzGalaxy15/hackathon-v2.git
cd hackathon-v2
git lfs pull
```

### Open it in Unity

1. In Unity Hub, go to **Projects** → **Add** → **Add project from disk**.
2. Select the `hackathon-v2` folder and open it with **6000.3.9f1**.
3. The first open downloads the packages (including the SQLite package from GitHub) and builds the `Library` folder. This needs internet and takes a few minutes.
4. Open `Assets/Scenes/ENV_DEV.unity`.

### Controls

- **E:** start painting, or finish a selection / leave painting
- **Left mouse:** paint (or pick a plane when selecting)
- **Right mouse:** rotate the camera
- **Middle mouse / scroll wheel:** zoom
- **Esc:** cancel

### Paint data

- The database is `paint.db` in Unity's persistent data folder for this project (on Windows: `%USERPROFILE%\AppData\LocalLow\DefaultCompany\hackathon-v2\paint.db`). Open it with [DB Browser for SQLite](https://sqlitebrowser.org/).
- Tables: `claims_v3` (plane claims and done flags), `modes` (one-side or free draw), `strokes_v2` (stroke log), `finished` (finished objects and pose). Older tables are unused.
- The data is on this PC only. Sharing between players over the internet is not built yet (see *Next steps*).

## Known limits

- **Paint on the cube's back faces** isn't reachable: physics raycasts skip back faces.
- **Many small triangles** share a fixed-size texture (1024 px), so detail drops on very detailed models.
- **Animated birds:** the bird's body is a skinned mesh. Its collider uses a snapshot of its current pose.
- **Local only:** the database lives on one PC. A second device won't see the same paint.