using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Put on the root of any prefab made of MeshFilter + MeshRenderer objects (one or many, e.g. an origami of planes).
// All meshes under this object share ONE texture (one material), so the whole object is one paint area.
// Each mesh gets 6 UV cells (one per side) in a shared atlas, so faces paint without bleeding into each other.
// paintOneSideOnly ON: each side (+X, -X, +Y, -Y, +Z, -Z) is claimed by one player and only that side paints.
// paintOneSideOnly OFF: anyone can paint any side; the camera can rotate with RMB.
public class PaintableCube : MonoBehaviour
{
    internal const int TextureSize = 512;
    const float CellMargin = 0.02f;

    [Tooltip("ON: each side is claimed by one player. OFF: the whole object is one paint area. OFF by default.")]
    public bool paintOneSideOnly = false;

    // Stable id for this object in the database. Generated once; duplicated objects keep it (clear the field to reset).
    [SerializeField] string cubeId;
    public string CubeId => cubeId;

    // Sides in order: +X, -X, +Y, -Y, +Z, -Z (local space)
    static readonly Vector3[] Axes = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };

    readonly string[] _sideOwner = new string[6]; // player id per side, null = free
    Texture2D _texture;
    Material _material;
    Collider[] _colliders = new Collider[0];
    int[][] _triSides = new int[0][];   // per mesh: side (0-5) of each triangle
    Vector3[] _meshBoundsSizes = new Vector3[0];
    int _cols;
    int _rows;
    Bounds _worldBounds;

    // True once strokes from the database were replayed onto this object.
    public bool RemoteLoaded;

    // False when a mesh is not readable: painting is off because hit UVs can't be read.
    public bool CanPaint { get; private set; }

    // Whether this object is claimed and painted per side.
    public bool OneSide => paintOneSideOnly && CanPaint;
    public Bounds WorldBounds => _worldBounds;

    // True if this collider belongs to one of this object's paintable meshes.
    public bool OwnsCollider(Collider col) => System.Array.IndexOf(_colliders, col) >= 0;

    // Afstand tot de dichtstbijzijnde mesh-collider.
    public float DistanceTo(Vector3 point)
    {
        float closestDistance = float.MaxValue;
        foreach (Collider col in _colliders)
        {
            if (col == null) continue;
            float distance = Vector3.Distance(point, col.ClosestPoint(point));
            if (distance < closestDistance) closestDistance = distance;
        }
        BoxCollider boundsCollider = GetComponent<BoxCollider>();
        if (boundsCollider != null)
        {
            float distance = Vector3.Distance(point, boundsCollider.ClosestPoint(point));
            if (distance < closestDistance) closestDistance = distance;
        }
        return closestDistance;
    }

    // Zoekt het dichtstbijzijnde raakpunt op de beschilderbare meshes.
    public bool TryRaycast(Ray ray, float maxDistance, out RaycastHit closestHit)
    {
        closestHit = default;
        if (!CanPaint) return false;
        float closestDistance = maxDistance;
        bool foundHit = false;
        foreach (Collider col in _colliders)
        {
            if (col == null || !col.Raycast(ray, out RaycastHit hit, maxDistance) ||
                hit.distance >= closestDistance) continue;
            closestDistance = hit.distance;
            closestHit = hit;
            foundHit = true;
        }
        return foundHit;
    }

    // Rekent de penseelradius in wereldunits om naar pixels in de zijdecel.
    public int GetBrushRadiusPixels(float worldRadius, Collider col, int side)
    {
        int meshIndex = System.Array.IndexOf(_colliders, col);
        MeshCollider meshCollider = col as MeshCollider;
        if (meshIndex < 0 || meshCollider == null || meshCollider.sharedMesh == null ||
            side < 0 || side >= 6 || _cols == 0 || _rows == 0)
        {
            return 1;
        }

        Vector3 size = _meshBoundsSizes[meshIndex];
        Vector3 scale = transform.lossyScale;
        float uWorld;
        float vWorld;
        switch (side / 2)
        {
            case 0:
                uWorld = size.z * Mathf.Abs(scale.z);
                vWorld = size.y * Mathf.Abs(scale.y);
                break;
            case 1:
                uWorld = size.x * Mathf.Abs(scale.x);
                vWorld = size.z * Mathf.Abs(scale.z);
                break;
            default:
                uWorld = size.x * Mathf.Abs(scale.x);
                vWorld = size.y * Mathf.Abs(scale.y);
                break;
        }

        float cellWidth = TextureSize / (float)_cols * (1f - 2f * CellMargin);
        float cellHeight = TextureSize / (float)_rows * (1f - 2f * CellMargin);
        float pixelsPerWorldUnit = Mathf.Min(
            cellWidth / Mathf.Max(uWorld, 0.0001f),
            cellHeight / Mathf.Max(vWorld, 0.0001f));
        return Mathf.Max(1, Mathf.RoundToInt(worldRadius * pixelsPerWorldUnit));
    }

    void OnValidate()
    {
        if (string.IsNullOrEmpty(cubeId)) cubeId = System.Guid.NewGuid().ToString("N");
    }

    void Awake()
    {
        _startPos = transform.position;
        _startRot = transform.rotation;
        // Imported models can carry a camera (the Zubi bird does). It must not take over the view.
        foreach (var cam in GetComponentsInChildren<Camera>(true)) cam.enabled = false;
        foreach (var listener in GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
        // The bird stays still while it is painted; its Animator turns on when it flies.
        foreach (var anim in GetComponentsInChildren<Animator>(true)) anim.enabled = false;
        var filters = new List<MeshFilter>();
        foreach (var f in GetComponentsInChildren<MeshFilter>())
            if (f.sharedMesh != null) filters.Add(f);
        var skins = new List<SkinnedMeshRenderer>(); // animated meshes (bones) such as the Zubi bird
        foreach (var sk in GetComponentsInChildren<SkinnedMeshRenderer>())
            if (sk.sharedMesh != null) skins.Add(sk);

        if (filters.Count + skins.Count == 0)
        {
            Debug.LogError("PaintableCube: no meshes under " + name, this);
            enabled = false;
            return;
        }

        CanPaint = true;
        foreach (var f in filters)
            if (!f.sharedMesh.isReadable)
            {
                CanPaint = false;
                Debug.LogError("PaintableCube: " + f.sharedMesh.name + " cannot be painted. Select its model asset and enable Read/Write Enabled (Model tab, Advanced), then Apply.", this);
            }

        foreach (var sk in skins)
            if (!sk.sharedMesh.isReadable)
            {
                CanPaint = false;
                Debug.LogError("PaintableCube: " + sk.sharedMesh.name + " cannot be painted. Enable Read/Write Enabled on its model asset, then Apply.", this);
            }

        // One collider per mesh, and a shared atlas: 6 cells per mesh.
        int meshCount = filters.Count + skins.Count;
        int cells = meshCount * 6;
        int cols = Mathf.CeilToInt(Mathf.Sqrt(cells));
        int rows = Mathf.CeilToInt(cells / (float)cols);
        _cols = cols;
        _rows = rows;

        _colliders = new Collider[meshCount];
        _triSides = new int[meshCount][];
        _meshBoundsSizes = new Vector3[meshCount];
        for (int i = 0; i < filters.Count; i++)
        {
            var f = filters[i];
            var mc = f.GetComponent<MeshCollider>();
            if (mc == null) mc = f.gameObject.AddComponent<MeshCollider>();
            _colliders[i] = mc;

            if (CanPaint)
            {
                _triSides[i] = new int[0];
                Matrix4x4 meshToRoot = transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
                Mesh layout = BuildSideLayout(f.sharedMesh, i * 6, cols, rows, meshToRoot,
                    out _triSides[i], out _meshBoundsSizes[i]);
                f.sharedMesh = layout;
            }
            mc.sharedMesh = f.sharedMesh;
        }

        for (int j = 0; j < skins.Count; j++)
        {
            var sk = skins[j];
            int idx = filters.Count + j;
            var mc = sk.GetComponent<MeshCollider>();
            if (mc == null) mc = sk.gameObject.AddComponent<MeshCollider>();
            _colliders[idx] = mc;

            if (CanPaint)
            {
                _triSides[idx] = new int[0];
                Matrix4x4 meshToRoot = transform.worldToLocalMatrix * sk.transform.localToWorldMatrix;
                sk.sharedMesh = BuildSideLayout(sk.sharedMesh, idx * 6, cols, rows, meshToRoot,
                    out _triSides[idx], out _meshBoundsSizes[idx], true);
            }

            // A skinned mesh deforms, so its collider uses a baked snapshot (same triangles as the layout).
            var bake = new Mesh();
            sk.BakeMesh(bake);
            mc.sharedMesh = bake;
        }

        // Bounds of the whole object in world space (used for the 2D side view).
        var renderers = GetComponentsInChildren<Renderer>();
        _worldBounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds(transform.position, Vector3.one);
        foreach (var r in renderers) _worldBounds.Encapsulate(r.bounds);
        EnsureBlockingBoundsCollider(renderers);

        _texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false); // no mips: painted pixels show at any distance
        var pixels = new Color[TextureSize * TextureSize];
        for (int p = 0; p < pixels.Length; p++) pixels[p] = Color.white;
        _texture.SetPixels(pixels);
        _texture.Apply();

        // URP Lit so the paint shows (line or unlit materials may ignore the texture).
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        _material = lit != null ? new Material(lit) : new Material(renderers[0].sharedMaterial);
        _material.mainTexture = _texture;
        foreach (var r in renderers) r.sharedMaterial = _material; // one shared material for the whole object
        PlaySpawnEffect();
    }

    // Voegt een blokkeerbare collider toe rond geïmporteerde meshes.
    void EnsureBlockingBoundsCollider(Renderer[] renderers)
    {
        if (GetComponent<BoxCollider>() != null || renderers.Length == 0) return;

        Bounds localBounds = default;
        bool hasBounds = false;
        foreach (Renderer renderer in renderers)
        {
            Bounds bounds = renderer.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 worldPoint = new Vector3(
                    (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
                Vector3 localPoint = transform.InverseTransformPoint(worldPoint);
                if (hasBounds)
                {
                    localBounds.Encapsulate(localPoint);
                }
                else
                {
                    localBounds = new Bounds(localPoint, Vector3.zero);
                    hasBounds = true;
                }
            }
        }

        if (!hasBounds) return;

        BoxCollider blockingCollider = gameObject.AddComponent<BoxCollider>();
        blockingCollider.center = localBounds.center;
        Vector3 size = localBounds.size;
        blockingCollider.size = new Vector3(
            Mathf.Max(size.x, 0.05f),
            Mathf.Max(size.y, 0.05f),
            Mathf.Max(size.z, 0.05f));
    }

    // Side of a triangle on a collider owned by this object (0 when painting is off).
    public int SideOf(Collider col, int tri)
    {
        int m = System.Array.IndexOf(_colliders, col);
        if (m < 0 || _triSides[m] == null || tri < 0 || tri >= _triSides[m].Length) return 0;
        return _triSides[m][tri];
    }

    // Copies a mesh and lays each triangle into the UV cell of its side. The cells of this mesh start at baseCell.
    // Triangles are unshared, so each side has its own UV area in the shared atlas.
    static Mesh BuildSideLayout(Mesh src, int baseCell, int cols, int rows, Matrix4x4 meshToRoot,
        out int[] triSide, out Vector3 rootBoundsSize, bool copyBones = false)
    {
        Vector3[] v = src.vertices;
        int[] t = src.triangles;
        Vector3[] srcNormals = src.normals;
        bool hasNormals = srcNormals != null && srcNormals.Length == v.Length;
        Vector3[] rootVertices = new Vector3[v.Length];
        Bounds rootBounds = new Bounds();
        if (v.Length > 0)
        {
            rootVertices[0] = meshToRoot.MultiplyPoint3x4(v[0]);
            rootBounds = new Bounds(rootVertices[0], Vector3.zero);
            for (int i = 1; i < v.Length; i++)
            {
                rootVertices[i] = meshToRoot.MultiplyPoint3x4(v[i]);
                rootBounds.Encapsulate(rootVertices[i]);
            }
        }
        rootBoundsSize = rootBounds.size;
        Vector3 min = rootBounds.min;
        Vector3 size = rootBounds.size;
        Vector2 cellSize = new Vector2(1f / cols, 1f / rows);

        int triCount = t.Length / 3;
        triSide = new int[triCount];
        var nv = new Vector3[t.Length];
        var nn = hasNormals ? new Vector3[t.Length] : null;
        var nuv = new Vector2[t.Length];
        var ntri = new int[t.Length];
        BoneWeight[] srcBones = copyBones ? src.boneWeights : null;
        var nbones = copyBones ? new BoneWeight[t.Length] : null;

        for (int tri = 0; tri < triCount; tri++)
        {
            Vector3 a = rootVertices[t[tri * 3]];
            Vector3 b = rootVertices[t[tri * 3 + 1]];
            Vector3 c = rootVertices[t[tri * 3 + 2]];
            int side = DominantSide(Vector3.Cross(b - a, c - a));
            triSide[tri] = side;

            int cell = baseCell + side;
            Vector2 origin = new Vector2((cell % cols) * cellSize.x, (cell / cols) * cellSize.y);

            for (int k = 0; k < 3; k++)
            {
                int i = tri * 3 + k;
                Vector3 p = v[t[i]];
                nv[i] = p;
                ntri[i] = i;
                if (hasNormals) nn[i] = srcNormals[t[i]];
                if (copyBones) nbones[i] = srcBones[t[i]];

                Vector2 q = PlanarCoords(side, rootVertices[t[i]], min, size);
                Vector2 inCell = new Vector2(
                    CellMargin + (1 - 2 * CellMargin) * q.x,
                    CellMargin + (1 - 2 * CellMargin) * q.y);
                nuv[i] = origin + Vector2.Scale(inCell, cellSize);
            }
        }

        var m = new Mesh { name = src.name + " (paint layout)" };
        m.indexFormat = nv.Length > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        m.vertices = nv;
        m.uv = nuv;
        m.triangles = ntri;
        if (hasNormals) m.normals = nn;
        else m.RecalculateNormals();
        m.RecalculateBounds();
        if (copyBones)
        {
            m.boneWeights = nbones;
            m.bindposes = src.bindposes;
        }
        return m;
    }

    // Which of the six sides a face normal points to.
    static int DominantSide(Vector3 n)
    {
        float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
        int axis = (ax >= ay && ax >= az) ? 0 : (ay >= az ? 1 : 2);
        bool positive = n[axis] >= 0;
        return axis * 2 + (positive ? 0 : 1);
    }

    // 0-1 position of a vertex on its side's plane.
    static Vector2 PlanarCoords(int side, Vector3 p, Vector3 min, Vector3 size)
    {
        Vector3 q = new Vector3(
            Mathf.Clamp01((p.x - min.x) / Mathf.Max(size.x, 1e-4f)),
            Mathf.Clamp01((p.y - min.y) / Mathf.Max(size.y, 1e-4f)),
            Mathf.Clamp01((p.z - min.z) / Mathf.Max(size.z, 1e-4f)));
        switch (side / 2)
        {
            case 0: return new Vector2(q.z, q.y); // X sides
            case 1: return new Vector2(q.x, q.z); // Y sides
            default: return new Vector2(q.x, q.y); // Z sides
        }
    }

    // One side per player: returns their side (same every time), or a random free side, or -1 if none left.
    public int ClaimSide(string playerId)
    {
        for (int i = 0; i < 6; i++)
            if (_sideOwner[i] == playerId) return i;

        var free = new List<int>();
        for (int i = 0; i < 6; i++)
            if (_sideOwner[i] == null) free.Add(i);
        if (free.Count == 0) return -1;

        int pick = free[Random.Range(0, free.Count)];
        _sideOwner[pick] = playerId;
        return pick;
    }

    // Records a claim that was saved elsewhere (e.g. the local store) so local state matches.
    public void RecordClaim(int side, string playerId)
    {
        if (side >= 0 && side < 6) _sideOwner[side] = playerId;
    }

    // Head-on orthographic view of a side: camera pose and half-height of the view.
    public void GetFaceView(int side, float distance, out Vector3 pos, out Quaternion rot, out float halfHeight)
    {
        Vector3 wn = transform.TransformDirection(Axes[side]).normalized;
        Vector3 wAbs = new Vector3(Mathf.Abs(wn.x), Mathf.Abs(wn.y), Mathf.Abs(wn.z));
        Vector3 center = _worldBounds.center + wn * Vector3.Dot(_worldBounds.extents, wAbs);
        Vector3 up = Mathf.Abs(wn.y) > 0.9f ? Vector3.forward : Vector3.up;

        pos = center + wn * distance;
        rot = Quaternion.LookRotation(-wn, up);
        halfHeight = Mathf.Max(_worldBounds.extents.magnitude * 1.1f, 0.1f);
    }

    // Spawns the spawn effect at the object's center and removes it after spawnEffectLifetime seconds.
    void PlaySpawnEffect()
    {
        if (spawnEffect == null) return;
        ParticleSystem fx = Instantiate(spawnEffect, _worldBounds.center, spawnEffect.transform.rotation, transform);
        fx.Play(true);
        Destroy(fx.gameObject, spawnEffectLifetime);
    }

    // Center and radius of the whole object, used to frame it for painting.
    public void GetOrbitView(out Vector3 center, out float radius)
    {
        center = _worldBounds.center;
        radius = _worldBounds.extents.magnitude;
    }

    // Effects shown when the drawing is finished. One is picked at random (prefabs, set in the Inspector).
    [SerializeField] ParticleSystem[] finishEffects = new ParticleSystem[0];
    [Tooltip("Seconds the finish effect stays before it is removed.")]
    [SerializeField] float effectLifetime = 10f;

    // New blank origami that appears at this spot after this one is finished (drag the origami model here).
    [SerializeField] GameObject respawnPrefab;
    [Tooltip("Seconds after finishing until the new origami appears.")]
    [SerializeField] float respawnDelay = 5f;
    Vector3 _startPos;
    Quaternion _startRot;

    // Effect spawned when the object starts (e.g. a sparkle on spawn).
    [SerializeField] ParticleSystem spawnEffect;
    [Tooltip("Seconds the spawn effect stays before it is removed.")]
    [SerializeField] float spawnEffectLifetime = 7f;

    // True once the drawing is finished: no more painting on this object.
    public bool Finished { get; private set; }

    // The effect picked when finished (-1 = none). Saved with the pose.
    public int FinishEffectIndex { get; private set; } = -1;

    // The origami this one was spawned from (empty for the original). Saved so copies can be rebuilt on start.
    public string ParentId { get; private set; } = "";

    // Where this origami started (the base spot).
    public Vector3 StartPosition => _startPos;
    public Quaternion StartRotation => _startRot;

    // True when a real model asset is set as Respawn Prefab (not a scene object).
    public bool HasRespawnPrefab => respawnPrefab != null && !respawnPrefab.scene.IsValid();

    // Gives the copy the same Animator (controller and settings) as the source, at the same child path.
    static void CopyAnimator(PaintableCube source, GameObject copy)
    {
        var srcAnim = source.GetComponentInChildren<Animator>(true);
        if (srcAnim == null) return;

        Transform target = copy.transform.Find(RelativePath(source.transform, srcAnim.transform)) ?? copy.transform;
        var dstAnim = target.GetComponent<Animator>();
        if (dstAnim == null) dstAnim = target.gameObject.AddComponent<Animator>();
        dstAnim.runtimeAnimatorController = srcAnim.runtimeAnimatorController;
        dstAnim.avatar = srcAnim.avatar;
        dstAnim.applyRootMotion = srcAnim.applyRootMotion;
        dstAnim.updateMode = srcAnim.updateMode;
        dstAnim.cullingMode = srcAnim.cullingMode;
        dstAnim.enabled = false; // still while it is painted
    }

    // Path from root to target, e.g. "Wings/Armature". Empty when target is the root.
    static string RelativePath(Transform root, Transform target)
    {
        var parts = new List<string>();
        for (var t = target; t != null && t != root; t = t.parent) parts.Insert(0, t.name);
        return string.Join("/", parts);
    }

    // Copies the effect and respawn settings to another origami.
    void CopySettingsTo(PaintableCube other)
    {
        other.paintOneSideOnly = paintOneSideOnly;
        other.finishEffects = finishEffects;
        other.effectLifetime = effectLifetime;
        other.spawnEffect = spawnEffect;
        other.spawnEffectLifetime = spawnEffectLifetime;
        other.respawnPrefab = respawnPrefab;
        other.respawnDelay = respawnDelay;
    }

    // Lets a spawned origami get its own id (the copy is a new canvas).
    public void SetCubeId(string id) => cubeId = id;

    // Called on a live finish: after respawnDelay a new blank origami appears at the original spot.
    public void ScheduleRespawn()
    {
        Debug.Log("PaintableCube: respawn scheduled in " + respawnDelay + "s (prefab set: " + (respawnPrefab != null) + ").", this);
        if (respawnPrefab != null) StartCoroutine(RespawnAfterDelay());
        else Debug.LogWarning("PaintableCube: set Respawn Prefab to spawn a new origami after finishing.", this);
    }

    IEnumerator RespawnAfterDelay()
    {
        yield return new WaitForSeconds(respawnDelay);
        if (respawnPrefab.scene.IsValid())
        {
            Debug.LogError("PaintableCube: Respawn Prefab is a scene object (the painted origami). Use the model asset from Assets/Origami (origami.fbx), otherwise the paint gets copied.", this);
            yield break;
        }
        // Each new origami is its own canvas with its own unique id.
        SpawnCopy(this, _startPos, _startRot, System.Guid.NewGuid().ToString("N"), cubeId, true);
    }

    // Creates a new origami from the source's Respawn Prefab, with the source's settings and flight script.
    public static PaintableCube SpawnCopy(PaintableCube source, Vector3 pos, Quaternion rot, string id, string parentId, bool playSpawnEffect)
    {
        if (!source.HasRespawnPrefab)
        {
            Debug.LogError("PaintableCube: Respawn Prefab must be the model asset (Assets/Origami/origami.fbx), not a scene object.", source);
            return null;
        }

        GameObject copy = Instantiate(source.respawnPrefab, pos, rot);
        CopyAnimator(source, copy);
        var fresh = copy.GetComponent<PaintableCube>() ?? copy.AddComponent<PaintableCube>();
        source.CopySettingsTo(fresh);
        fresh.SetCubeId(id);
        fresh.ParentId = parentId;
        if (playSpawnEffect) fresh.PlaySpawnEffect();

        var flight = source.GetComponent<OrigamiFlightPath>();
        if (flight != null)
            flight.CopySettingsTo(copy.GetComponent<OrigamiFlightPath>() ?? copy.AddComponent<OrigamiFlightPath>());
        return fresh;
    }

    // Random effect index for finishing (-1 if the list is empty).
    public int RandomEffect() => finishEffects.Length > 0 ? Random.Range(0, finishEffects.Length) : -1;

    // Locks the object and spawns the chosen finish effect at the object's center. Index -1 = no effect.
    public void Finish(int effectIndex, bool playEffect = true)
    {
        if (Finished) return;
        Finished = true;
        FinishEffectIndex = effectIndex;

        ParticleSystem spawned = null;
        if (playEffect && effectIndex >= 0 && effectIndex < finishEffects.Length && finishEffects[effectIndex] != null)
        {
            ParticleSystem prefab = finishEffects[effectIndex];
            spawned = Instantiate(prefab, _worldBounds.center, prefab.transform.rotation, transform);
            spawned.Clear(true);
            spawned.Play(true);
            Destroy(spawned.gameObject, effectLifetime);
        }

        // The finished origami flies away (its OrigamiFlightPath is on this object),
        // but only after the finish particle effect has played out.
        var flight = GetComponent<OrigamiFlightPath>();
        if (flight == null) return;
        if (spawned != null) StartCoroutine(FlyAfterEffect(spawned, flight));
        else flight.StartFlight();
    }

    // Waits until the finish effect stops playing (or effectLifetime passes, for looping effects), then flies.
    IEnumerator FlyAfterEffect(ParticleSystem fx, OrigamiFlightPath flight)
    {
        float waited = 0f;
        while (fx != null && fx.IsAlive(true) && waited < effectLifetime)
        {
            waited += Time.deltaTime;
            yield return null;
        }
        if (flight != null) flight.StartFlight();
    }

    // World direction of a side (the camera on that side looks back at the object).
    public Vector3 SideDirection(int side) => transform.TransformDirection(Axes[side]).normalized;

    // Draws a line of stamps from prevUv to uv (UV 0-1 on the object). Pass prevUv = uv for a single dab.
    public void Paint(Vector2 prevUv, Vector2 uv, Color color, int radius)
    {
        if (_texture == null) return;
        Line(_texture, prevUv * TextureSize, uv * TextureSize, radius, color);
        _texture.Apply(false);
    }

    // Schildert alleen binnen het textuurvak van deze zijde.
    public void Paint(Vector2 prevUv, Vector2 uv, Color color, int radius, Collider col, int side)
    {
        if (!TryGetCellBounds(col, side, out Rect bounds)) return;
        Line(_texture, prevUv * TextureSize, uv * TextureSize, radius, color, bounds);
        _texture.Apply(false);
    }

    // Vervangt verf door de witte basiskleur van de textuur.
    public void Erase(Vector2 prevUv, Vector2 uv, int radius)
    {
        Line(_texture, prevUv * TextureSize, uv * TextureSize, radius, Color.white);
        _texture.Apply(false);
    }

    // Gumt alleen binnen het textuurvak van deze zijde.
    public void Erase(Vector2 prevUv, Vector2 uv, int radius, Collider col, int side)
    {
        if (!TryGetCellBounds(col, side, out Rect bounds)) return;
        Line(_texture, prevUv * TextureSize, uv * TextureSize, radius, Color.white, bounds);
        _texture.Apply(false);
    }

    // Replays a saved stroke (UV points) exactly as it was drawn.
    public void ReplayStroke(Vector2[] points, Color color, int radius)
    {
        if (points == null || points.Length == 0 || _texture == null) return; // not set up (inactive object)
        Vector2 prev = points[0] * TextureSize;
        Stamp(_texture, prev, radius, color);
        for (int i = 1; i < points.Length; i++)
        {
            Vector2 cur = points[i] * TextureSize;
            Line(_texture, prev, cur, radius, color);
            prev = cur;
        }
        _texture.Apply(false);
    }

    static void Line(Texture2D tex, Vector2 a, Vector2 b, int radius, Color color)
    {
        Line(tex, a, b, radius, color, new Rect(0f, 0f, TextureSize, TextureSize));
    }

    static void Line(Texture2D tex, Vector2 a, Vector2 b, int radius, Color color, Rect bounds)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / Mathf.Max(1, radius * 0.5f)));
        for (int s = 0; s <= steps; s++)
            Stamp(tex, Vector2.Lerp(a, b, s / (float)steps), radius, color, bounds);
    }

    static void Stamp(Texture2D tex, Vector2 center, int r, Color color)
    {
        Stamp(tex, center, r, color, new Rect(0f, 0f, TextureSize, TextureSize));
    }

    static void Stamp(Texture2D tex, Vector2 center, int r, Color color, Rect bounds)
    {
        int cx = Mathf.FloorToInt(center.x), cy = Mathf.FloorToInt(center.y);
        int x0 = Mathf.Max(Mathf.Clamp(cx - r, 0, TextureSize - 1), Mathf.CeilToInt(bounds.xMin));
        int x1 = Mathf.Min(Mathf.Clamp(cx + r, 0, TextureSize - 1), Mathf.CeilToInt(bounds.xMax) - 1);
        int y0 = Mathf.Max(Mathf.Clamp(cy - r, 0, TextureSize - 1), Mathf.CeilToInt(bounds.yMin));
        int y1 = Mathf.Min(Mathf.Clamp(cy + r, 0, TextureSize - 1), Mathf.CeilToInt(bounds.yMax) - 1);
        if (x0 > x1 || y0 > y1) return;
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        Color[] px = tex.GetPixels(x0, y0, w, h);
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                float dx = x0 + i + 0.5f - center.x, dy = y0 + j + 0.5f - center.y;
                if (dx * dx + dy * dy <= r * r) px[j * w + i] = color;
            }
        tex.SetPixels(x0, y0, w, h, px);
    }

    bool TryGetCellBounds(Collider col, int side, out Rect bounds)
    {
        bounds = default;
        int meshIndex = System.Array.IndexOf(_colliders, col);
        if (meshIndex < 0 || side < 0 || side >= 6 || _cols == 0 || _rows == 0) return false;

        int cell = meshIndex * 6 + side;
        float cellWidth = TextureSize / (float)_cols;
        float cellHeight = TextureSize / (float)_rows;
        float marginX = cellWidth * CellMargin;
        float marginY = cellHeight * CellMargin;
        bounds = new Rect(
            (cell % _cols) * cellWidth + marginX,
            (cell / _cols) * cellHeight + marginY,
            cellWidth - marginX * 2f,
            cellHeight - marginY * 2f);
        return true;
    }
}
