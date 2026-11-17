using UnityEngine;

// Put on a Cube. Builds one quad per side so each side has its own paintable texture.
public class PaintableCube : MonoBehaviour
{
    const int TextureSize = 256;

    static readonly Vector3[] FacePos =
    {
        new Vector3(0, 0, 0.5f), new Vector3(0, 0, -0.5f),
        new Vector3(0.5f, 0, 0), new Vector3(-0.5f, 0, 0),
        new Vector3(0, 0.5f, 0), new Vector3(0, -0.5f, 0),
    };

    static readonly Vector3[] FaceEuler =
    {
        new Vector3(0, 180, 0), Vector3.zero,
        new Vector3(0, -90, 0), new Vector3(0, 90, 0),
        new Vector3(90, 0, 0), new Vector3(-90, 0, 0),
    };

    Texture2D[] _textures = new Texture2D[6];
    readonly string[] _sideOwner = new string[6]; // player id per side, null = free

    // Stable id for this cube in the database. Generated once; cleared copies get a new one.
    [SerializeField] string cubeId;
    public string CubeId => cubeId;

    void OnValidate()
    {
        if (string.IsNullOrEmpty(cubeId)) cubeId = System.Guid.NewGuid().ToString("N");
    }

    // Records a claim that was saved elsewhere (e.g. Supabase) so local state matches.
    public void RecordClaim(int side, string playerId)
    {
        if (side >= 0 && side < 6) _sideOwner[side] = playerId;
    }
    Collider[] _colliders = new Collider[6];

    void Awake()
    {
        var cubeRenderer = GetComponent<MeshRenderer>();
        if (cubeRenderer) cubeRenderer.enabled = false; // quads replace the look

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        for (int i = 0; i < 6; i++)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Face " + i;
            quad.transform.SetParent(transform, false);
            quad.transform.localPosition = FacePos[i];
            quad.transform.localRotation = Quaternion.Euler(FaceEuler[i]);

            var tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false); // no mips: painted pixels show at any distance
            var pixels = new Color[TextureSize * TextureSize];
            for (int p = 0; p < pixels.Length; p++) pixels[p] = Color.white;
            tex.SetPixels(pixels);
            tex.Apply();

            var mat = new Material(shader);
            mat.mainTexture = tex;
            quad.GetComponent<MeshRenderer>().material = mat;

            _textures[i] = tex;
            _colliders[i] = quad.GetComponent<Collider>();
        }
    }

    // Returns side index 0-5, or -1 if the collider is not one of our sides.
    public int FaceIndex(Collider col)
    {
        for (int i = 0; i < _colliders.Length; i++)
            if (_colliders[i] == col) return i;
        return -1;
    }

    // One side per player: returns their side (same every time), or a random free side, or -1 if none left.
    public int ClaimSide(string playerId)
    {
        for (int i = 0; i < 6; i++)
            if (_sideOwner[i] == playerId) return i;

        var free = new System.Collections.Generic.List<int>();
        for (int i = 0; i < 6; i++)
            if (_sideOwner[i] == null) free.Add(i);
        if (free.Count == 0) return -1;

        int pick = free[Random.Range(0, free.Count)];
        _sideOwner[pick] = playerId;
        return pick;
    }

    // Outward normal of a side (the quads face outward).
    public Vector3 FaceNormal(int i) => _colliders[i].transform.rotation * Vector3.back;

    // Head-on orthographic view of a side: camera pose and half-height of the view.
    public void GetFaceView(int i, float distance, out Vector3 pos, out Quaternion rot, out float halfHeight)
    {
        Vector3 center = _colliders[i].transform.position;
        Vector3 n = FaceNormal(i);
        Vector3 up = Mathf.Abs(n.y) > 0.9f ? Vector3.forward : Vector3.up;
        pos = center + n * distance;
        rot = Quaternion.LookRotation(-n, up);
        halfHeight = Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z) * 0.75f;
    }

    // Draws a line of stamps from prevUv to uv (uv 0-1 on the side). Pass prevUv = uv for a single dab.
    public void Paint(int face, Vector2 prevUv, Vector2 uv, Color color, int radius)
    {
        var tex = _textures[face];
        Line(tex, prevUv * TextureSize, uv * TextureSize, radius, color);
        tex.Apply(false);
    }

    // Replays a saved stroke (UV points on one side) exactly as it was drawn.
    public void ReplayStroke(int face, Vector2[] points, Color color, int radius)
    {
        if (points == null || points.Length == 0) return;
        var tex = _textures[face];
        Vector2 prev = points[0] * TextureSize;
        Stamp(tex, prev, radius, color);
        for (int i = 1; i < points.Length; i++)
        {
            Vector2 cur = points[i] * TextureSize;
            Line(tex, prev, cur, radius, color);
            prev = cur;
        }
        tex.Apply(false);
    }

    // True once strokes from the database were replayed onto this cube.
    public bool RemoteLoaded;

    static void Line(Texture2D tex, Vector2 a, Vector2 b, int radius, Color color)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / Mathf.Max(1, radius * 0.5f)));
        for (int s = 0; s <= steps; s++)
            Stamp(tex, Vector2.Lerp(a, b, s / (float)steps), radius, color);
    }

    static void Stamp(Texture2D tex, Vector2 center, int r, Color color)
    {
        int cx = Mathf.FloorToInt(center.x), cy = Mathf.FloorToInt(center.y);
        int x0 = Mathf.Clamp(cx - r, 0, TextureSize - 1), x1 = Mathf.Clamp(cx + r, 0, TextureSize - 1);
        int y0 = Mathf.Clamp(cy - r, 0, TextureSize - 1), y1 = Mathf.Clamp(cy + r, 0, TextureSize - 1);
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
}
