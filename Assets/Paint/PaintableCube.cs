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
    internal const int TextureSize = 1024; // bigger: small origami pieces need more texels
    const float CellMargin = 0.02f;

    [Tooltip("ON: each side is claimed by one player. OFF: the whole object is one paint area. OFF by default.")]
    public bool paintOneSideOnly = false;

    // Stable id for this object in the database. Generated once; duplicated objects keep it (clear the field to reset).
    [SerializeField] string cubeId;
    public string CubeId => cubeId;

    // Sides in order: +X, -X, +Y, -Y, +Z, -Z (local space)
    static readonly Vector3[] Axes = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };

    int[][] _triRegions;   // per mesh: region of each triangle = mesh x side x left/right
    readonly string[] _sideOwner = new string[6]; // player id per side, null = free
    Texture2D _texture;
    int[] _owner;        // per texel: the triangle key that owns it (-1 = nothing)
    int[] _owner2;       // per texel: a second triangle that overlaps there (folded layers)
    bool _dirty;         // texture changed but not uploaded yet
    float _lastApply;
    int[] _triOffsets;   // first triangle key of each mesh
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

    // Number of regions (planes or groups of planes) that must all be finished before the object flies.
    public int RegionCount { get; private set; } = 1;

    // Set once the mode is known (chosen by the first person, then stored).
    public void SetOneSide(bool oneSide) => paintOneSideOnly = oneSide;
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

        // One collider per mesh. Every triangle gets room in the atlas in proportion to its real size,
        // all at one shared scale, so a round brush covers the same surface everywhere.
        int meshCount = filters.Count + skins.Count;
        var sizes = new List<Vector2>();
        if (CanPaint)
        {
            foreach (var f in filters) AddTriangleSizes(f.sharedMesh, transform.worldToLocalMatrix * f.transform.localToWorldMatrix, sizes);
            foreach (var sk in skins) AddTriangleSizes(sk.sharedMesh, transform.worldToLocalMatrix * sk.transform.localToWorldMatrix, sizes);
        }
        float density = 1f;
        Vector2[] triOrigin = CanPaint ? PackTriangles(sizes, out density) : null;
        int triBase = 0;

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
                Mesh layout = BuildSideLayout(f.sharedMesh, triBase, triOrigin, density, meshToRoot,
                    out _triSides[i], out _meshBoundsSizes[i]);
                f.sharedMesh = layout;
                triBase += layout.triangles.Length / 3;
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
                sk.sharedMesh = BuildSideLayout(sk.sharedMesh, triBase, triOrigin, density, meshToRoot,
                    out _triSides[idx], out _meshBoundsSizes[idx], true);
                triBase += sk.sharedMesh.triangles.Length / 3;
            }

            // A skinned mesh deforms, so its collider uses a baked snapshot (same triangles as the layout).
            var bake = new Mesh();
            sk.BakeMesh(bake);
            mc.sharedMesh = bake;
        }

        ComputeRegions();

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
        BuildOwnerMap();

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
    static Mesh BuildSideLayout(Mesh src, int baseTri, Vector2[] triOrigin, float density, Matrix4x4 meshToRoot,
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
            triSide[tri] = DominantSide(Vector3.Cross(b - a, c - a));

            // Every triangle has its own region, so no UV is shared: nothing can mirror onto another surface.
            Vector2 origin = triOrigin[baseTri + tri];
            Vector2[] flat = Unfold(a, b, c);

            for (int k = 0; k < 3; k++)
            {
                int i = tri * 3 + k;
                nv[i] = v[t[i]];
                ntri[i] = i;
                if (hasNormals) nn[i] = srcNormals[t[i]];
                if (copyBones) nbones[i] = srcBones[t[i]];

                nuv[i] = (origin + flat[k] * density) / TextureSize;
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

    // Lays a triangle flat (same edge lengths), in world units, with its corner at (0,0).
    static Vector2[] Unfold(Vector3 a, Vector3 b, Vector3 c)
    {
        float e0 = Vector3.Distance(a, b), e1 = Vector3.Distance(a, c), e2 = Vector3.Distance(b, c);
        Vector2 p0 = Vector2.zero;
        Vector2 p1 = new Vector2(e0, 0f);
        float x = e0 > 1e-6f ? (e1 * e1 - e2 * e2 + e0 * e0) / (2f * e0) : 0f;
        float y = Mathf.Sqrt(Mathf.Max(0f, e1 * e1 - x * x));
        Vector2 p2 = new Vector2(x, y);

        float minX = Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x)), maxX = Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x));
        float minY = Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y)), maxY = Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y));
        Vector2 offset = new Vector2(minX, minY);
        return new[] { p0 - offset, p1 - offset, p2 - offset };
    }

    // Width and height of every triangle's flat shape (world units), in triangle order.
    static void AddTriangleSizes(Mesh src, Matrix4x4 meshToRoot, List<Vector2> sizes)
    {
        Vector3[] v = src.vertices;
        int[] t = src.triangles;
        for (int tri = 0; tri < t.Length / 3; tri++)
        {
            Vector2[] flat = Unfold(meshToRoot.MultiplyPoint3x4(v[t[tri * 3]]),
                meshToRoot.MultiplyPoint3x4(v[t[tri * 3 + 1]]),
                meshToRoot.MultiplyPoint3x4(v[t[tri * 3 + 2]]));
            sizes.Add(new Vector2(Mathf.Max(flat[0].x, flat[1].x, flat[2].x), Mathf.Max(flat[0].y, flat[1].y, flat[2].y)));
        }
    }

    // Packs every triangle into the texture at one shared scale (texels per world unit).
    // Returns the texel origin of each triangle; density is the scale that fits.
    static Vector2[] PackTriangles(List<Vector2> sizes, out float density)
    {
        float total = 0f;
        foreach (var s in sizes) total += Mathf.Max(s.x, 1e-4f) * Mathf.Max(s.y, 1e-4f);
        density = total > 0f ? Mathf.Sqrt(TextureSize * TextureSize * 0.8f / total) : 1f;
        Vector2[] origins;
        int guard = 0;
        while (!TryPack(sizes, density, out origins) && guard++ < 200)
            density *= 0.95f;
        return origins;
    }

    // Shelf packing of each triangle's padded box, tallest first. False if the texture is too small.
    static bool TryPack(List<Vector2> sizes, float density, out Vector2[] origins)
    {
        const float pad = 2f;
        int n = sizes.Count;
        origins = new Vector2[n];
        var rw = new float[n];
        var rh = new float[n];
        for (int i = 0; i < n; i++)
        {
            rw[i] = Mathf.Ceil(sizes[i].x * density) + 2f * pad;
            rh[i] = Mathf.Ceil(sizes[i].y * density) + 2f * pad;
        }
        var order = new List<int>();
        for (int i = 0; i < n; i++) order.Add(i);
        order.Sort((p, q) => rh[q].CompareTo(rh[p]));

        float x = 0f, y = 0f, shelf = 0f;
        foreach (int i in order)
        {
            if (x + rw[i] > TextureSize) { x = 0f; y += shelf; shelf = 0f; }
            if (y + rh[i] > TextureSize) return false;
            origins[i] = new Vector2(x + pad, y + pad);
            x += rw[i];
            shelf = Mathf.Max(shelf, rh[i]);
        }
        return true;
    }

    // Which of the six sides a face normal points to.
    static int DominantSide(Vector3 n)
    {
        float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
        int axis = (ax >= ay && ax >= az) ? 0 : (ay >= az ? 1 : 2);
        bool positive = n[axis] >= 0;
        return axis * 2 + (positive ? 0 : 1);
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

    // Regions of every triangle, from the Regions list (matched by plane name).
    void ComputeRegions()
    {
            _triRegions = new int[_colliders.Length][];
            for (int m = 0; m < _colliders.Length; m++)
            {
                Mesh regionMesh = MeshOf(_colliders[m]);
                if (regionMesh != null && _triSides[m] != null)
                    _triRegions[m] = RegionsOfMesh(_colliders[m].gameObject.name, m, _triSides[m].Length);
            }
            var distinctRegions = new HashSet<int>();
            foreach (var regionsOfMesh in _triRegions)
                if (regionsOfMesh != null)
                    foreach (int r in regionsOfMesh)
                        if (r >= 0) distinctRegions.Add(r);
            RegionCount = Mathf.Max(1, distinctRegions.Count);
            var planeInfo = new System.Text.StringBuilder();
            for (int m = 0; m < _colliders.Length; m++)
            {
                int first = _triRegions[m] != null && _triRegions[m].Length > 0 ? _triRegions[m][0] : -9;
                planeInfo.Append(_colliders[m].gameObject.name).Append("=").Append(first).Append("  ");
            }
            Debug.Log("PaintableCube " + name + ": " + RegionCount + " regions, regions list has " + regions.Length + " entries. Meshes: " + planeInfo, this);
    }

    // Region of a triangle (global id), or -1 if unknown.
    public int RegionOf(Collider col, int tri)
    {
        int m = System.Array.IndexOf(_colliders, col);
        if (m < 0 || _triRegions == null || _triRegions[m] == null || tri < 0 || tri >= _triRegions[m].Length) return -1;
        return _triRegions[m][tri];
    }

    // Region of every triangle, from its plane. Region Of Plane gives each plane its region (planes with the
    // same number form one region). Planes not listed keep their own region.
    [System.Serializable]
    public struct PlaneRegion
    {
        public string plane;  // the plane's GameObject name, e.g. Plane.002
        public int region;    // planes with the same region form one region
    }

    [Tooltip("Plane name -> region number. Same number = one region. Planes not listed are not paintable. Empty list = every mesh is its own region.")]
    public PlaneRegion[] regions = new PlaneRegion[0];

    int[] RegionsOfMesh(string meshName, int meshIndex, int triCount)
    {
        int region = -1;
        if (regions.Length == 0) region = meshIndex;
        else
            foreach (var pr in regions)
                if (pr.plane == meshName) { region = pr.region; break; }

        var result = new int[triCount];
        for (int tri = 0; tri < triCount; tri++) result[tri] = region;
        return result;
    }

    // Grey overlay on the region under the cursor (selection mode).
    readonly List<GameObject> _hoverObjs = new List<GameObject>();
    int _hoverRegion = -1;
    Material _hoverMat;

    public void ShowRegionHover(int region)
    {
        if (region == _hoverRegion) return;
        HideRegionHover();
        if (region < 0 || _triRegions == null) return;
        _hoverRegion = region;

        if (_hoverMat == null)
        {
            _hoverMat = new Material(Shader.Find("Sprites/Default"));
            _hoverMat.color = new Color(0.55f, 0.55f, 0.55f, 0.55f);
        }
        for (int m = 0; m < _colliders.Length; m++)
        {
            Mesh mesh = MeshOf(_colliders[m]);
            if (mesh == null || _triRegions[m] == null) continue;
            Mesh overlay = BuildRegionMesh(mesh, _triRegions[m], region);
            if (overlay == null) continue;

            var go = new GameObject("RegionHover");
            go.transform.SetParent(_colliders[m].transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = overlay;
            go.AddComponent<MeshRenderer>().sharedMaterial = _hoverMat;
            _hoverObjs.Add(go);
        }
    }

    public void HideRegionHover()
    {
        foreach (var go in _hoverObjs) if (go != null) Destroy(go);
        _hoverObjs.Clear();
        _hoverRegion = -1;
    }

    // The triangles of one region, lifted slightly off the surface.
    static Mesh BuildRegionMesh(Mesh mesh, int[] triRegion, int region)
    {
        Vector3[] v = mesh.vertices;
        int[] t = mesh.triangles;
        var points = new List<Vector3>();
        var indices = new List<int>();
        for (int tri = 0; tri < triRegion.Length; tri++)
        {
            if (triRegion[tri] != region) continue;
            Vector3 a = v[t[tri * 3]], b = v[t[tri * 3 + 1]], c = v[t[tri * 3 + 2]];
            Vector3 lift = Vector3.Cross(b - a, c - a).normalized * 0.002f;
            foreach (var p in new[] { a, b, c })
            {
                indices.Add(points.Count);
                points.Add(p + lift);
            }
        }
        if (points.Count == 0) return null;

        var overlay = new Mesh { name = "Region hover" };
        overlay.indexFormat = points.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        overlay.SetVertices(points);
        overlay.SetTriangles(indices, 0);
        overlay.RecalculateBounds();
        return overlay;
    }

    // One-side mode: outlines the boundary of the chosen region so the player sees the area to paint.
    readonly List<GameObject> _outlines = new List<GameObject>();

    public void ShowRegionOutline(int region)
    {
        HideRegionOutline();
        if (!OneSide) return;

        Material mat = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color"));
        mat.color = Color.yellow;
        for (int m = 0; m < _colliders.Length; m++)
        {
            Mesh mesh = MeshOf(_colliders[m]);
            if (mesh == null || _triSides[m] == null) continue;
            Mesh lines = BuildSideEdgeMesh(mesh, _triRegions[m], region);
            if (lines == null) continue;

            var go = new GameObject("SideOutline");
            go.transform.SetParent(_colliders[m].transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = lines;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            _outlines.Add(go);
        }
    }

    public void HideRegionOutline()
    {
        foreach (var go in _outlines) if (go != null) Destroy(go);
        _outlines.Clear();
    }

    class EdgeInfo { public Vector3 A, B, N; public int Count; }

    // Boundary edges of one side: edges used by exactly one triangle of that side. Drawn as a line mesh.
    static Mesh BuildSideEdgeMesh(Mesh mesh, int[] triSide, int side)
    {
        Vector3[] v = mesh.vertices;
        int[] t = mesh.triangles;
        var edges = new Dictionary<(Vector3Int, Vector3Int), EdgeInfo>();
        for (int tri = 0; tri < triSide.Length; tri++)
        {
            if (triSide[tri] != side) continue;
            Vector3 a = v[t[tri * 3]], b = v[t[tri * 3 + 1]], c = v[t[tri * 3 + 2]];
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            Vector3[] corners = { a, b, c };
            for (int e = 0; e < 3; e++)
            {
                Vector3 p = corners[e], q = corners[(e + 1) % 3];
                Vector3Int kp = Quantize(p), kq = Quantize(q);
                bool kpFirst = kp.x != kq.x ? kp.x < kq.x : kp.y != kq.y ? kp.y < kq.y : kp.z <= kq.z;
                var key = kpFirst ? (kp, kq) : (kq, kp);
                if (!edges.TryGetValue(key, out EdgeInfo info))
                {
                    info = new EdgeInfo { A = p, B = q, N = n };
                    edges[key] = info;
                }
                info.Count++;
            }
        }

        var points = new List<Vector3>();
        var indices = new List<int>();
        foreach (var info in edges.Values)
        {
            if (info.Count != 1) continue; // shared by two triangles of this side: inside the side
            Vector3 lift = info.N * 0.003f; // lift the line off the surface so it does not hide
            indices.Add(points.Count); points.Add(info.A + lift);
            indices.Add(points.Count); points.Add(info.B + lift);
        }
        if (points.Count == 0) return null;

        var lineMesh = new Mesh { name = "Side outline" };
        lineMesh.indexFormat = points.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        lineMesh.SetVertices(points);
        lineMesh.SetIndices(indices.ToArray(), MeshTopology.Lines, 0);
        lineMesh.RecalculateBounds();
        return lineMesh;
    }

    static Vector3Int Quantize(Vector3 p) => new Vector3Int(
        Mathf.RoundToInt(p.x * 10000f), Mathf.RoundToInt(p.y * 10000f), Mathf.RoundToInt(p.z * 10000f));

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
        other.regions = regions;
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
        fresh.ComputeRegions(); // the copy's own regions come from the copied list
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
    public void Paint(Vector2 prevUv, Vector2 uv, Color color, int radius, int tri = -1)
    {
        if (_texture == null) return;
        if (tri < 0 || _owner == null) Line(_texture, prevUv * TextureSize, uv * TextureSize, radius, color);
        else LineMasked(_texture, prevUv * TextureSize, uv * TextureSize, radius, color, tri);
        _dirty = true; // uploaded in LateUpdate (throttled), so painting stays responsive
    }

    void LateUpdate()
    {
        if (_dirty && Time.time - _lastApply >= 0.05f) ApplyPaint();
    }

    // Uploads the painted texture now (called when a stroke ends).
    public void ApplyPaint()
    {
        if (!_dirty || _texture == null) return;
        _texture.Apply(false);
        _dirty = false;
        _lastApply = Time.time;
    }

    // Triangle key of a hit triangle on this object (-1 if unknown).
    public int TriangleKey(Collider col, int tri)
    {
        int m = System.Array.IndexOf(_colliders, col);
        if (m < 0 || _triOffsets == null) return -1;
        return _triOffsets[m] + tri;
    }

    // Marks, per texel, which triangle owns it, by rasterizing every triangle in UV space.
    void BuildOwnerMap()
    {
        if (!CanPaint) return;
        _owner = new int[TextureSize * TextureSize];
        System.Array.Fill(_owner, -1);
        _owner2 = new int[TextureSize * TextureSize];
        System.Array.Fill(_owner2, -1);
        _triOffsets = new int[_colliders.Length];
        int offset = 0;
        for (int m = 0; m < _colliders.Length; m++)
        {
            _triOffsets[m] = offset;
            Mesh mesh = MeshOf(_colliders[m]);
            if (mesh == null) continue;
            Vector2[] uv = mesh.uv;
            int[] tris = mesh.triangles;
            int triCount = tris.Length / 3;
            for (int t = 0; t < triCount; t++)
            {
                Vector2 ua = uv[tris[t * 3]], ub = uv[tris[t * 3 + 1]], uc = uv[tris[t * 3 + 2]];
                if (!RasterizeTriangle(ua, ub, uc, offset + t))
                {
                    // Too small to contain a texel center: claim the texel at its center instead.
                    Vector2 center = (ua + ub + uc) / 3f * TextureSize;
                    int cx = Mathf.Clamp(Mathf.FloorToInt(center.x), 0, TextureSize - 1);
                    int cy = Mathf.Clamp(Mathf.FloorToInt(center.y), 0, TextureSize - 1);
                    Claim(cy * TextureSize + cx, offset + t);
                }
            }
            offset += triCount;
        }
        FillGaps();
    }

    // Unclaimed texels next to a claimed one take that owner (closes hairline gaps on thin edges).
    void FillGaps()
    {
        for (int pass = 0; pass < 2; pass++)
        {
            int[] before = (int[])_owner.Clone();
            for (int y = 0; y < TextureSize; y++)
                for (int x = 0; x < TextureSize; x++)
                {
                    int idx = y * TextureSize + x;
                    if (before[idx] != -1) continue;
                    int found = -1;
                    if (x > 0 && before[idx - 1] != -1) found = before[idx - 1];
                    else if (x < TextureSize - 1 && before[idx + 1] != -1) found = before[idx + 1];
                    else if (y > 0 && before[idx - TextureSize] != -1) found = before[idx - TextureSize];
                    else if (y < TextureSize - 1 && before[idx + TextureSize] != -1) found = before[idx + TextureSize];
                    if (found != -1) _owner[idx] = found;
                }
        }
    }

    void Claim(int idx, int key)
    {
        if (_owner[idx] == -1) _owner[idx] = key;
        else if (_owner[idx] != key && _owner2[idx] == -1) _owner2[idx] = key;
    }

    bool Owns(int idx, int tri) => _owner[idx] == tri || _owner2[idx] == tri;

    static Mesh MeshOf(Collider col)
    {
        var mf = col.GetComponent<MeshFilter>();
        if (mf != null) return mf.sharedMesh;
        var sk = col.GetComponent<SkinnedMeshRenderer>();
        return sk != null ? sk.sharedMesh : null;
    }

    bool RasterizeTriangle(Vector2 a, Vector2 b, Vector2 c, int key)
    {
        bool any = false;
        a *= TextureSize; b *= TextureSize; c *= TextureSize;
        int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), 0, TextureSize - 1);
        int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))), 0, TextureSize - 1);
        int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), 0, TextureSize - 1);
        int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))), 0, TextureSize - 1);
        float den = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
        if (Mathf.Abs(den) < 1e-9f) return false;

        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float u = ((b.y - c.y) * (px - c.x) + (c.x - b.x) * (py - c.y)) / den;
                float v = ((c.y - a.y) * (px - c.x) + (a.x - c.x) * (py - c.y)) / den;
                float w = 1f - u - v;
                if (u >= -1e-4f && v >= -1e-4f && w >= -1e-4f)
                {
                    Claim(y * TextureSize + x, key);
                    any = true;
                }
            }
        return any;
    }

    void LineMasked(Texture2D tex, Vector2 a, Vector2 b, int radius, Color color, int tri)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / Mathf.Max(1, radius * 0.5f)));
        for (int s = 0; s <= steps; s++)
            StampMasked(tex, Vector2.Lerp(a, b, s / (float)steps), radius, color, tri);
    }

    // Like Stamp, but only writes texels owned by the given triangle.
    void StampMasked(Texture2D tex, Vector2 center, int r, Color color, int tri)
    {
        int cx = Mathf.FloorToInt(center.x), cy = Mathf.FloorToInt(center.y);
        int x0 = Mathf.Clamp(cx - r, 0, TextureSize - 1), x1 = Mathf.Clamp(cx + r, 0, TextureSize - 1);
        int y0 = Mathf.Clamp(cy - r, 0, TextureSize - 1), y1 = Mathf.Clamp(cy + r, 0, TextureSize - 1);
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        Color[] px = tex.GetPixels(x0, y0, w, h);
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int ix = x0 + i, iy = y0 + j;
                float dx = ix + 0.5f - center.x, dy = iy + 0.5f - center.y;
                if (dx * dx + dy * dy > r * r) continue;
                if (_owner != null && !Owns(iy * TextureSize + ix, tri)) continue;
                px[j * w + i] = color;
            }
        tex.SetPixels(x0, y0, w, h, px);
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

    // Replays a saved stroke: each point paints on its own triangle, continuing from that triangle's last point.
    public void ReplayStroke(Vector2[] points, int[] tris, Color color, int radius)
    {
        if (points == null || points.Length == 0 || _texture == null) return; // not set up (inactive object)
        var last = new Dictionary<int, Vector2>();
        for (int i = 0; i < points.Length; i++)
        {
            int key = TriAt(tris, i);
            Vector2 cur = points[i];
            bool had = last.TryGetValue(key, out Vector2 lp);
            if (had && Vector2.Distance(lp, cur) < 1e-4f) continue;
            Vector2 prev = had ? lp : cur;
            if (key < 0 || _owner == null) Line(_texture, prev * TextureSize, cur * TextureSize, radius, color);
            else LineMasked(_texture, prev * TextureSize, cur * TextureSize, radius, color, key);
            last[key] = cur;
        }
        _texture.Apply(false);
    }

    static int TriAt(int[] tris, int i) => tris != null && i < tris.Length ? tris[i] : -1;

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

        int cell = meshIndex * 12 + side * 2; // left cell of the side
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
