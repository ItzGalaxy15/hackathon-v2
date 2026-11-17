using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StarterAssets
{
    // Put on the Player (same object as ThirdPersonController).
    // Look at a cube, press E: a random side is picked and shown head-on in 2D.
    // LMB draws with the cursor on that side only. 1-6 pick color. E or Esc exits.
    public class CubePaintTool : MonoBehaviour
    {
        [SerializeField] float reach = 5f;
        [SerializeField] float aimRadius = 0.2f; // forgiveness around the aim point
        [SerializeField] float aimDistance = 100f; // how far the camera ray searches
        [SerializeField] float paintViewDistance = 10f; // 2D camera distance from the side
        [SerializeField] int brushRadius = 10;
        [SerializeField] Color[] palette = { Color.red, Color.green, Color.blue, Color.yellow, Color.white, Color.black };
        [SerializeField] SupabaseConfig config; // leave empty to use local claims only

        const string PlayerIdKey = "PaintPlayerId";

        // Stable id for this player on this machine (for multiplayer, use the account id instead).
        static string PlayerId
        {
            get
            {
                if (!PlayerPrefs.HasKey(PlayerIdKey))
                    PlayerPrefs.SetString(PlayerIdKey, System.Guid.NewGuid().ToString("N"));
                return PlayerPrefs.GetString(PlayerIdKey);
            }
        }

        static readonly Key[] ColorKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6 };

        Camera _playerCam;  // third-person camera
        Camera _paintCam;   // orthographic head-on view of the chosen side
        Camera _cam;        // camera used for aiming right now
        StarterAssetsInputs _input;
        bool _paintMode;
        bool _claiming;
        int _color;
        PaintableCube _paintCube;   // the cube this paint session is on
        int _paintFace = -1;        // the side picked at random for this session
        bool _hasLast;
        readonly List<Vector2> _points = new List<Vector2>(); // UVs of the stroke in progress
        Color _strokeColor;
        Vector2 _lastUv;

        void Awake()
        {
            // The rendering camera is the Player's camera (tag MainCamera).
            _playerCam = Camera.main ? Camera.main : transform.root.GetComponentInChildren<Camera>();
            _cam = _playerCam;
            _input = GetComponent<StarterAssetsInputs>();

            var go = new GameObject("PaintCamera");
            _paintCam = go.AddComponent<Camera>();
            _paintCam.orthographic = true;
            _paintCam.enabled = false;
        }

        void OnDestroy()
        {
            if (_paintCam) Destroy(_paintCam.gameObject);
        }

        void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null || _cam == null) return;

            if (_paintMode)
            {
                if (kb.eKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)
                {
                    ExitPaint();
                    return;
                }

                // Hold the body still in the 2D view.
                if (_input != null)
                {
                    _input.look = Vector2.zero;
                    _input.move = Vector2.zero;
                }

                for (int i = 0; i < ColorKeys.Length && i < palette.Length; i++)
                    if (kb[ColorKeys[i]].wasPressedThisFrame) _color = i;

                if (!mouse.leftButton.isPressed)
                {
                    FlushStroke();
                    _hasLast = false;
                }
                else
                {
                    Ray ray = _cam.ScreenPointToRay(mouse.position.ReadValue());
                    bool hit = TryHit(ray, out var cube, out int face, out Vector2 uv);
                    if (hit && cube == _paintCube && face == _paintFace)
                    {
                        if (_points.Count == 0) _strokeColor = palette[_color]; // color fixed per stroke
                        Vector2 prev = _hasLast ? _lastUv : uv;
                        _paintCube.Paint(_paintFace, prev, uv, _strokeColor, brushRadius);
                        if (_points.Count == 0 || Vector2.Distance(_points[_points.Count - 1], uv) > 0.001f)
                            _points.Add(uv);
                        _lastUv = uv;
                        _hasLast = true;
                    }
                    else
                    {
                        FlushStroke(); // cursor left the side: the stroke ends here
                        _hasLast = false;
                    }
                }
            }
            else if (kb.eKey.wasPressedThisFrame)
            {
                if (_claiming) return;
                if (TryHit(CenterRay(), out var cube, out _, out _)) StartCoroutine(BeginPaint(cube));
                else Debug.LogWarning("CubePaintTool: E pressed, no paintable cube side in reach (" + reach + "m).");
            }
        }

        Ray CenterRay() => _cam.ScreenPointToRay(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));

        // Finds the nearest paintable side within a small sphere around the aim ray.
        bool TryHit(Ray ray, out PaintableCube cube, out int face, out Vector2 uv)
        {
            cube = null; face = -1; uv = default;
            float best = float.MaxValue;
            Vector3 point = default;
            Collider bestCol = null;
            foreach (var hit in Physics.SphereCastAll(ray, aimRadius, aimDistance))
            {
                if (hit.distance >= best) continue;
                var c = hit.collider.GetComponentInParent<PaintableCube>();
                if (c == null) continue;
                int f = c.FaceIndex(hit.collider);
                if (f < 0) continue;
                best = hit.distance; point = hit.point; bestCol = hit.collider;
                cube = c; face = f;
            }
            if (cube == null) return false;
            // Reach is measured from the Player, not the camera (the camera can sit far behind).
            if (Vector3.Distance(point, transform.position) > reach)
            {
                cube = null; face = -1;
                return false;
            }

            // SphereCast gives no UV, so raycast at the same spot to read it.
            Vector3 dir = point - ray.origin;
            foreach (var r in Physics.RaycastAll(ray.origin, dir.normalized, dir.magnitude + 0.1f))
            {
                if (r.collider != bestCol) continue;
                uv = r.textureCoord;
                return true;
            }
            cube = null; face = -1;
            return false;
        }

        IEnumerator BeginPaint(PaintableCube cube)
        {
            _claiming = true;
            if (!cube.RemoteLoaded)
                yield return StartCoroutine(SupabaseStrokes.Load(config, cube));

            int side = -1;
            yield return StartCoroutine(SupabaseSideClaims.Claim(config, cube, PlayerId, s => side = s));
            _claiming = false;

            if (side < 0)
            {
                Debug.LogWarning("CubePaintTool: all sides of this cube are taken.");
                yield break;
            }
            StartSession(cube, side);
        }

        void StartSession(PaintableCube cube, int side)
        {
            _paintMode = true;
            _paintCube = cube;
            _paintFace = side; // your side on this cube
            _hasLast = false;

            cube.GetFaceView(_paintFace, paintViewDistance, out Vector3 pos, out Quaternion rot, out float halfHeight);
            _paintCam.transform.SetPositionAndRotation(pos, rot);
            _paintCam.orthographicSize = halfHeight;
            _playerCam.enabled = false;
            _paintCam.enabled = true;
            _cam = _paintCam;

            Cursor.lockState = CursorLockMode.None; // mouse becomes the brush
            Cursor.visible = true;
        }

        // Sends the stroke in progress to the database and starts a new one.
        void FlushStroke()
        {
            if (_points.Count > 0 && _paintCube != null)
                StartCoroutine(SupabaseStrokes.Save(config, _paintCube, _paintFace, PlayerId, _strokeColor, brushRadius, _points.ToArray()));
            _points.Clear();
        }

        void ExitPaint()
        {
            FlushStroke();
            _paintMode = false;
            _paintCube = null;
            _paintFace = -1;
            _hasLast = false;

            _paintCam.enabled = false;
            _playerCam.enabled = true;
            _cam = _playerCam;

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void OnGUI()
        {
            if (_paintMode)
            {
                GUI.Label(new Rect(16, 16, 600, 24), "PAINT side " + _paintFace + "  LMB draw with cursor  1-6 color  E / Esc exit");
                for (int i = 0; i < palette.Length; i++)
                {
                    var old = GUI.color;
                    GUI.color = palette[i];
                    GUI.Box(new Rect(16 + i * 40, 44, 32, 32), i == _color ? "*" : "");
                    GUI.color = old;
                }
                return;
            }

            if (_cam == null) return;

            // Crosshair dot at screen center
            GUI.Box(new Rect(Screen.width / 2 - 3, Screen.height / 2 - 3, 6, 6), "");
            if (TryHit(CenterRay(), out _, out _, out _))
                GUI.Label(new Rect(Screen.width / 2 - 80, Screen.height / 2 + 30, 200, 24), "Press E to paint");
        }
    }
}
