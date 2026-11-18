using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StarterAssets
{
    // Put on the Player (same object as ThirdPersonController).
    // Look at a PaintableCube and press E.
    //   One side mode: you get your own side (head-on 2D view); only that side paints.
    //   Whole object mode: the whole object paints, zoomed in; RMB orbits, wheel zooms.
    // LMB draws with the cursor. Color wheel, value and size sliders are bottom-left. 1-6 quick colors. E or Esc exits.
    public class CubePaintTool : MonoBehaviour
    {
        [SerializeField] float reach = 5f;
        [SerializeField] float aimRadius = 0.2f; // forgiveness around the aim point
        [SerializeField] float aimDistance = 100f; // how far the camera ray searches
        [SerializeField] float paintViewDistance = 10f; // 2D camera distance from the side
        [SerializeField] int brushRadius = 10; // starting brush size (px)
        [SerializeField] Color[] palette = { Color.red, Color.green, Color.blue, Color.yellow, Color.white, Color.black };

        const string PlayerIdKey = "PaintPlayerId";
        const int WheelPx = 256;
        const int MinBrush = 2, MaxBrush = 40;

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

        // View buttons (from the drawing menu): Front, Left, Right, Top. Side indices: +X, -X, +Y, -Y, +Z, -Z.
        static readonly string[] ViewNames = { "Front", "Left", "Right", "Top" };
        static readonly int[] ViewSides = { 4, 1, 0, 2 };

        static readonly Key[] ColorKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6 };

        Camera _playerCam;  // third-person camera
        Camera _paintCam;   // side view (ortho) or orbit view (perspective)
        Camera _cam;        // camera used for aiming right now
        StarterAssetsInputs _input;
        bool _paintMode;
        bool _claiming;
        bool _selecting;               // one-side mode: choosing a side first
        bool _choosingMode;            // first interaction: pick One side or Free draw
        PaintableCube _modeCube;
        bool _modeOneSide = true;
        PaintableCube _selectCube;
        bool _eraser;          // eraser paints the white base back, with the same brush size
        PaintableCube _paintCube;   // the object this paint session is on
        int _paintFace = -1;        // the side for this session (0 in whole object mode)
        readonly List<Vector2> _points = new List<Vector2>(); // UVs of the stroke in progress
        readonly List<int> _pointTris = new List<int>();     // triangle key of each point (only its triangle paints)
        Color _strokeColor;
        int _strokeRadius;
        readonly Dictionary<int, Vector2> _lastUvByKey = new Dictionary<int, Vector2>(); // last point per triangle in this stroke
        readonly List<PaintHit> _hits = new List<PaintHit>();

        // Whole-object paint camera: orbits the object around _orbitCenter.
        float _orbitYaw, _orbitPitch, _orbitDistance;
        Vector3 _orbitCenter;

        // Brush settings from the UI.
        Color _brushColor = Color.red;
        float _hue, _sat = 1f, _val = 1f;
        int _brushSize;
        Texture2D _wheelTex;

        enum Drag { None, Wheel, Value, Size }
        Drag _drag;

        // UI layout in GUI coordinates (origin top-left).
        const int WheelSize = 240;
        // Upper-left panel, below the PAINT label
        const int PanelTop = 50;
        Rect WheelRect => new Rect(20, PanelTop, WheelSize, WheelSize);
        Rect ValueRect => new Rect(276, PanelTop, 36, WheelSize);
        Rect PreviewRect => new Rect(326, PanelTop, 64, 64);
        Rect SizeRect => new Rect(20, PanelTop + WheelSize + 24, 300, 22);
        Rect EraserRect => new Rect(332, PanelTop + WheelSize + 18, 110, 34);
        Rect ViewRect(int i) => new Rect(20 + i * 76, PanelTop + WheelSize + 60, 72, 32);
        Rect FinishRect => new Rect(20, PanelTop + WheelSize + 102, 300, 40);

        void Start()
        {
            // Finished drawings stay finished after a reload: back at their saved place in the air, with their paint.
            StartCoroutine(PaintStore.ApplyAllFinished());
            StartCoroutine(PoseSaveLoop());
        }

        // Saves the pose of finished origami every 10 seconds, so they can be restored in the air.
        IEnumerator PoseSaveLoop()
        {
            var wait = new WaitForSeconds(10f);
            while (true)
            {
                yield return wait;
                foreach (var cube in FindObjectsByType<PaintableCube>(FindObjectsSortMode.None))
                    if (cube.Finished) StartCoroutine(PaintStore.SavePose(cube));
            }
        }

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

            _brushSize = Mathf.Clamp(brushRadius, MinBrush, MaxBrush);
            if (palette.Length > 0) SetBrushColor(palette[0]);
            _wheelTex = BuildWheel();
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

            // Keep the cursor usable while a paint panel is open (focus changes can re-lock it).
            if (_paintMode || _selecting || _choosingMode)
            {
                if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
                if (!Cursor.visible) Cursor.visible = true;
            }

            if (_choosingMode)
            {
                HandleModeChoice(kb, mouse);
                return;
            }

            if (_selecting)
            {
                HandleSelect(kb, mouse);
                return;
            }

            if (_paintMode)
            {
                if (kb.eKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)
                {
                    ExitPaint();
                    return;
                }

                // Hold the body still while painting.
                if (_input != null)
                {
                    _input.look = Vector2.zero;
                    _input.move = Vector2.zero;
                }
                OrbitPaintCamera(mouse); // RMB rotates and the wheel / middle drag zooms, in every mode

                for (int i = 0; i < ColorKeys.Length && i < palette.Length; i++)
                    if (kb[ColorKeys[i]].wasPressedThisFrame) SetBrushColor(palette[i]);

                // UI first: a click on the wheel or sliders never paints.
                Vector2 gp = GuiMouse(mouse);
                if (mouse.leftButton.wasPressedThisFrame && HandlePanelClick(gp)) return;
                if (mouse.leftButton.wasPressedThisFrame) _drag = DragAt(gp);
                if (!mouse.leftButton.isPressed) _drag = Drag.None;
                if (_drag != Drag.None) ApplyDrag(gp);
                bool overUi = _drag != Drag.None || IsOverUi(gp);

                if (!mouse.leftButton.isPressed || overUi)
                {
                    FlushStroke();
                }
                else
                {
                    // Paint every surface under the cursor (overlapping layers included), each on its own triangle.
                    Ray ray = _cam.ScreenPointToRay(mouse.position.ReadValue());
                    bool any = false;
                    foreach (var hit in CollectHits(ray))
                    {
                        if (hit.Cube != _paintCube || (_paintCube.OneSide && hit.Region != _paintFace)) continue;
                        bool had = _lastUvByKey.TryGetValue(hit.Key, out Vector2 lp);
                        any = true;
                        if (had && Vector2.Distance(lp, hit.Uv) < 1e-4f) continue; // cursor still on this spot
                        if (_points.Count == 0)
                        {
                            _strokeColor = _eraser ? Color.white : _brushColor; // color (or eraser) and size fixed per stroke
                            _strokeRadius = _brushSize;
                        }
                        _paintCube.Paint(had ? lp : hit.Uv, hit.Uv, _strokeColor, _strokeRadius, hit.Key);
                        _points.Add(hit.Uv);
                        _pointTris.Add(hit.Key);
                        _lastUvByKey[hit.Key] = hit.Uv;
                    }
                    if (!any) FlushStroke(); // nothing of this object under the cursor: the stroke ends
                }
            }
            else if (kb.eKey.wasPressedThisFrame)
            {
                if (_claiming) return;
                if (TryHit(CenterRay(), out var cube, out _, out _)) StartCoroutine(BeginPaint(cube));
                else Debug.LogWarning("CubePaintTool: E pressed, no paintable object in reach (" + reach + "m).");
            }
        }

        Ray CenterRay() => _cam.ScreenPointToRay(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));

        struct PaintHit
        {
            public PaintableCube Cube;
            public int Key;
            public int Region;
            public Vector2 Uv;
        }

        // Every paintable surface under the cursor (all layers), with its triangle key and UV at that point.
        List<PaintHit> CollectHits(Ray ray)
        {
            _hits.Clear();
            foreach (var h in Physics.RaycastAll(ray, aimDistance))
            {
                var c = h.collider.GetComponentInParent<PaintableCube>();
                if (c == null || !c.CanPaint || !c.OwnsCollider(h.collider)) continue;
                if (Vector3.Distance(h.point, transform.position) > reach) continue;
                _hits.Add(new PaintHit
                {
                    Cube = c,
                    Key = c.TriangleKey(h.collider, h.triangleIndex),
                    Region = c.RegionOf(h.collider, h.triangleIndex),
                    Uv = h.textureCoord
                });
            }
            return _hits;
        }

        // Finds the nearest paintable surface within a small sphere around the aim ray.
        // Returns the object, the side under the aim (0 in whole object mode) and the UV there.
        bool TryHit(Ray ray, out PaintableCube cube, out int side, out Vector2 uv)
        {
            cube = null; side = -1; uv = default;
            float best = float.MaxValue;
            Vector3 point = default;
            Collider bestCol = null;
            foreach (var hit in Physics.SphereCastAll(ray, aimRadius, aimDistance))
            {
                if (hit.distance >= best) continue;
                var c = hit.collider.GetComponentInParent<PaintableCube>();
                if (c == null || !c.CanPaint || !c.OwnsCollider(hit.collider)) continue;
                best = hit.distance; point = hit.point; bestCol = hit.collider;
                cube = c;
            }
            if (cube == null) return false;

            // Reach is measured from the Player, not the camera (the camera can sit far behind).
            if (Vector3.Distance(point, transform.position) > reach)
            {
                cube = null;
                return false;
            }

            // SphereCast gives no UV or triangle, so raycast at the same spot to read them.
            Vector3 dir = point - ray.origin;
            foreach (var r in Physics.RaycastAll(ray.origin, dir.normalized, dir.magnitude + 0.1f))
            {
                if (r.collider != bestCol) continue;
                side = cube.SideOf(r.collider, r.triangleIndex);
                uv = r.textureCoord;
                return true;
            }
            cube = null;
            return false;
        }

        IEnumerator BeginPaint(PaintableCube cube)
        {
            _claiming = true;
            if (!cube.RemoteLoaded)
                yield return StartCoroutine(PaintStore.Load(cube));
            _claiming = false;

            if (cube.Finished)
            {
                Debug.Log("CubePaintTool: this drawing is finished.");
                yield break;
            }

            if (!PaintStore.HasMode(cube, out bool oneSide))
            {
                StartModeChoice(cube); // the first person decides how this object is drawn
                yield break;
            }

            cube.SetOneSide(oneSide);
            if (cube.OneSide)
            {
                int mine = PaintStore.MyRegion(cube, PlayerId);
                if (mine >= 0)
                {
                    EnterOrbit(cube); // already has a side here: back to it
                    StartSession(cube, mine);
                    yield break;
                }
                StartSelect(cube); // one-side: choose a side first
                yield break;
            }

            EnterOrbit(cube);
            StartSession(cube, 0);
        }

        void StartModeChoice(PaintableCube cube)
        {
            _choosingMode = true;
            _modeCube = cube;
            _modeOneSide = true;
            EnterOrbit(cube);
            SetPlayerVisible(false);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        Rect ModeToggleRect => new Rect(Screen.width / 2f - 110f, Screen.height / 2f + 40f, 220f, 40f);
        Rect ModeStartRect => new Rect(Screen.width / 2f - 110f, Screen.height / 2f + 92f, 220f, 40f);

        void HandleModeChoice(Keyboard kb, Mouse mouse)
        {
            if (kb.escapeKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame)
            {
                _choosingMode = false;
                _modeCube = null;
                ExitCamera();
                return;
            }

            OrbitPaintCamera(mouse);
            if (!mouse.leftButton.wasPressedThisFrame) return;

            Vector2 gp = GuiMouse(mouse);
            if (ModeToggleRect.Contains(gp))
            {
                _modeOneSide = !_modeOneSide;
            }
            else if (ModeStartRect.Contains(gp))
            {
                PaintableCube cube = _modeCube;
                _choosingMode = false;
                _modeCube = null;
                StartCoroutine(ConfirmMode(cube, _modeOneSide));
            }
        }

        IEnumerator ConfirmMode(PaintableCube cube, bool oneSide)
        {
            PaintStore.SetMode(cube, oneSide);
            cube.SetOneSide(oneSide);
            if (cube.OneSide)
            {
                StartSelect(cube);
            }
            else
            {
                EnterOrbit(cube);
                StartSession(cube, 0);
            }
            yield break;
        }

        // Selection mode: the camera orbits, the region under the cursor is shown grey, LMB picks it.
        void StartSelect(PaintableCube cube)
        {
            _selecting = true;
            _selectCube = cube;
            EnterOrbit(cube);
            SetPlayerVisible(false);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void HandleSelect(Keyboard kb, Mouse mouse)
        {
            if (kb.eKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)
            {
                CancelSelect();
                return;
            }

            OrbitPaintCamera(mouse);
            Ray ray = _cam.ScreenPointToRay(mouse.position.ReadValue());
            int region = -1;
            foreach (var hit in CollectHits(ray))
                if (hit.Cube == _selectCube) { region = hit.Region; break; }

            // A region someone else has is not offered.
            if (region >= 0 && PaintStore.RegionOwner(_selectCube, region) != null)
                region = -1; // already claimed or finished
            _selectCube.ShowRegionHover(region);

            if (mouse.leftButton.wasPressedThisFrame && region >= 0)
                StartCoroutine(SelectRegion(_selectCube, region));
        }

        IEnumerator SelectRegion(PaintableCube cube, int region)
        {
            _selecting = false;
            cube.HideRegionHover();

            int claimed = -1;
            yield return StartCoroutine(PaintStore.ClaimRegion(cube, PlayerId, region, r => claimed = r));
            if (claimed < 0)
            {
                Debug.LogWarning("CubePaintTool: that side is taken, or you already have a side on this object.");
                CancelSelect();
                yield break;
            }
            _selectCube = null;
            StartSession(cube, claimed);
        }

        void CancelSelect()
        {
            _selectCube?.HideRegionHover();
            _selecting = false;
            _selectCube = null;
            ExitCamera();
        }

        // Orbit camera around the object (used by selection and whole-object painting).
        void EnterOrbit(PaintableCube cube)
        {
            cube.GetOrbitView(out _orbitCenter, out float radius);
            _orbitDistance = Mathf.Max(radius * 2.5f, 0.5f);
            Quaternion look = Quaternion.LookRotation(-(_playerCam.transform.position - _orbitCenter).normalized);
            _orbitYaw = look.eulerAngles.y;
            _orbitPitch = Mathf.DeltaAngle(0f, look.eulerAngles.x);
            _paintCam.orthographic = false;
            _paintCam.fieldOfView = 50f;
            _playerCam.enabled = false;
            _paintCam.enabled = true;
            _cam = _paintCam;
            UpdateOrbitCamera();
        }

        void StartSession(PaintableCube cube, int region)
        {
            _paintMode = true;
            _paintCube = cube;
            _paintFace = region;
            if (cube.OneSide) cube.ShowRegionOutline(region); // show the area to paint
            _lastUvByKey.Clear();
            _drag = Drag.None;

            SetPlayerVisible(false); // the Player must not block the camera
            Cursor.lockState = CursorLockMode.None; // mouse becomes the brush
            Cursor.visible = true;
        }

        void ExitCamera()
        {
            SetPlayerVisible(true);
            _paintCam.enabled = false;
            _playerCam.enabled = true;
            _cam = _playerCam;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        // Sends the stroke in progress to the database and starts a new one.
        void FlushStroke()
        {
            _paintCube?.ApplyPaint(); // upload what was painted in this stroke
            _lastUvByKey.Clear();
            if (_points.Count > 0 && _paintCube != null)
                StartCoroutine(PaintStore.Save(_paintCube, _paintFace, PlayerId, _strokeColor, _strokeRadius, _points.ToArray(), _pointTris.ToArray()));
            _points.Clear();
            _pointTris.Clear();
        }

        // Ends the drawing: picks an effect, locks the object, saves the state and leaves paint mode.
        void FinishDrawing()
        {
            FlushStroke();
            var cube = _paintCube;

            if (cube.OneSide)
            {
                // One plane is finished for this player: it stays taken. The object only finishes when all are done.
                PaintStore.MarkRegionDone(cube, PlayerId, _paintFace);
                if (PaintStore.DoneCount(cube) < cube.RegionCount)
                {
                    ExitPaint(); // leave drawing mode; press E again to pick another plane
                    return;
                }
            }

            int effect = cube.RandomEffect();
            cube.Finish(effect);
            cube.ScheduleRespawn();
            StartCoroutine(PaintStore.SavePose(cube));

            ExitPaint();
        }

        // Handles clicks on the finish, eraser and view buttons. Returns true if a button was hit.
        bool HandlePanelClick(Vector2 gp)
        {
            if (FinishRect.Contains(gp)) { FinishDrawing(); return true; }
            if (EraserRect.Contains(gp)) { _eraser = !_eraser; return true; }
            for (int i = 0; i < ViewNames.Length; i++)
                if (ViewRect(i).Contains(gp)) { SnapView(ViewSides[i]); return true; }
            return false;
        }

        // Turns the orbit camera to look at a side. Only in whole-object mode (one-side mode uses the claimed side).
        void SnapView(int side)
        {
            if (_paintCube == null) return;
            Vector3 forward = -_paintCube.SideDirection(side);
            Vector3 up = Mathf.Abs(forward.y) > 0.9f ? Vector3.forward : Vector3.up;
            Quaternion look = Quaternion.LookRotation(forward, up);
            _orbitYaw = look.eulerAngles.y;
            _orbitPitch = Mathf.DeltaAngle(0f, look.eulerAngles.x);
            UpdateOrbitCamera();
        }

        void OrbitPaintCamera(Mouse mouse)
        {
            if (mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue();
                _orbitYaw += d.x * 0.2f;
                _orbitPitch = Mathf.Clamp(_orbitPitch - d.y * 0.2f, -89f, 89f);
            }
            // Middle mouse drag up/down zooms in and out (the scroll wheel works too).
            if (mouse.middleButton.isPressed)
            {
                float dy = mouse.delta.ReadValue().y;
                _orbitDistance = Mathf.Max(0.3f, _orbitDistance * (1f - dy * 0.01f));
            }
            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0) _orbitDistance = Mathf.Max(0.3f, _orbitDistance * (1f - Mathf.Sign(scroll) * 0.1f));
            UpdateOrbitCamera();
        }

        void UpdateOrbitCamera()
        {
            Quaternion rot = Quaternion.Euler(_orbitPitch, _orbitYaw, 0f);
            Vector3 pos = _orbitCenter - rot * Vector3.forward * _orbitDistance;
            _paintCam.transform.SetPositionAndRotation(pos, rot);
        }

        void SetPlayerVisible(bool visible)
        {
            foreach (var r in transform.root.GetComponentsInChildren<Renderer>(true)) r.enabled = visible;
        }

        void ExitPaint()
        {
            FlushStroke();
            _paintCube?.HideRegionOutline();
            _paintCube?.HideRegionHover();
            SetPlayerVisible(true);
            _paintMode = false;
            _paintCube = null;
            _paintFace = -1;
            _lastUvByKey.Clear();
            _drag = Drag.None;

            _paintCam.enabled = false;
            _playerCam.enabled = true;
            _cam = _playerCam;

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        // ---- Color wheel and sliders ----

        // Mouse position in GUI coordinates (origin top-left).
        static Vector2 GuiMouse(Mouse mouse)
        {
            Vector2 mp = mouse.position.ReadValue();
            return new Vector2(mp.x, Screen.height - mp.y);
        }

        bool IsOverUi(Vector2 gp)
        {
            if (WheelRect.Contains(gp) || ValueRect.Contains(gp) || SizeRect.Contains(gp)) return true;
            if (FinishRect.Contains(gp) || EraserRect.Contains(gp)) return true;
            for (int i = 0; i < ViewNames.Length; i++)
                if (ViewRect(i).Contains(gp)) return true;
            return false;
        }

        Drag DragAt(Vector2 gp)
        {
            if (WheelRect.Contains(gp)) return Drag.Wheel;
            if (ValueRect.Contains(gp)) return Drag.Value;
            if (SizeRect.Contains(gp)) return Drag.Size;
            return Drag.None;
        }

        void ApplyDrag(Vector2 gp)
        {
            switch (_drag)
            {
                case Drag.Wheel:
                    // Wheel pixel -> hue (angle) and saturation (distance from center).
                    float px = (gp.x - WheelRect.x) / WheelRect.width * WheelPx;
                    float py = WheelPx - (gp.y - WheelRect.y) / WheelRect.height * WheelPx; // texture rows go up
                    float c = WheelPx / 2f;
                    float dx = (px - c) / c, dy = (py - c) / c;
                    _sat = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    _hue = Mathf.Repeat(Mathf.Atan2(dy, dx) / (2f * Mathf.PI) + 1f, 1f);
                    UpdateBrushColor();
                    break;
                case Drag.Value:
                    _val = Mathf.Clamp01((ValueRect.yMax - gp.y) / ValueRect.height);
                    UpdateBrushColor();
                    break;
                case Drag.Size:
                    float t = Mathf.Clamp01((gp.x - SizeRect.x) / SizeRect.width);
                    _brushSize = Mathf.RoundToInt(Mathf.Lerp(MinBrush, MaxBrush, t));
                    break;
            }
        }

        void SetBrushColor(Color color)
        {
            Color.RGBToHSV(color, out _hue, out _sat, out _val);
            _brushColor = color;
        }

        void UpdateBrushColor() => _brushColor = Color.HSVToRGB(_hue, _sat, _val);

        // Hue ring: angle = hue, distance from center = saturation. Value is set by the slider.
        static Texture2D BuildWheel()
        {
            var tex = new Texture2D(WheelPx, WheelPx, TextureFormat.RGBA32, false);
            var px = new Color[WheelPx * WheelPx];
            float c = WheelPx / 2f;
            for (int y = 0; y < WheelPx; y++)
                for (int x = 0; x < WheelPx; x++)
                {
                    float dx = (x + 0.5f - c) / c, dy = (y + 0.5f - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float hue = Mathf.Repeat(Mathf.Atan2(dy, dx) / (2f * Mathf.PI) + 1f, 1f);
                    px[y * WheelPx + x] = r <= 1f ? (r >= 0.96f ? Color.black : Color.HSVToRGB(hue, r, 1f)) : Color.clear;
                }
            tex.SetPixels(px);
            tex.Apply();
            tex.filterMode = FilterMode.Bilinear;
            return tex;
        }

        // Draws a solid rectangle with the given tint (uses the built-in white texture).
        static void DrawBox(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        // Fill with a 1-2 px black outline.
        static void DrawOutlined(Rect r, Color fill)
        {
            DrawBox(Grow(r, 1.5f), Color.black);
            DrawBox(r, fill);
        }

        static Rect Grow(Rect r, float by) => new Rect(r.x - by, r.y - by, r.width + by * 2, r.height + by * 2);

        // Bold white text with a 1 px black outline.
        static void OutlinedLabel(Rect r, string text, int size)
        {
            var style = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            style.normal.textColor = Color.black;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (dx != 0 || dy != 0)
                        GUI.Label(new Rect(r.x + dx, r.y + dy, r.width, r.height), text, style);
            style.normal.textColor = Color.white;
            GUI.Label(r, text, style);
        }

        // "Finished X/Y": how many planes of this object are finished.
        static string Progress(PaintableCube cube) =>
            cube == null ? "" : "Finished " + PaintStore.DoneCount(cube) + "/" + cube.RegionCount;

        void OnGUI()
        {
            if (_choosingMode)
            {
                OutlinedLabel(new Rect(16, 14, 900, 30), "First to draw here: choose how this object is shared", 18);
                DrawOutlined(ModeToggleRect, new Color(0.2f, 0.35f, 0.6f));
                OutlinedLabel(new Rect(ModeToggleRect.x + 40, ModeToggleRect.y + 8, ModeToggleRect.width, 30),
                    _modeOneSide ? "One side" : "Free draw", 18);
                DrawOutlined(ModeStartRect, new Color(0.2f, 0.55f, 0.3f));
                OutlinedLabel(new Rect(ModeStartRect.x + 80, ModeStartRect.y + 8, ModeStartRect.width, 30), "Start", 18);
                return;
            }

            if (_selecting)
            {
                OutlinedLabel(new Rect(16, 14, 1200, 30), "SELECT a side: hover to preview, LMB to choose, RMB rotate, E / Esc cancel   " + Progress(_selectCube), 18);
                return;
            }

            if (_paintMode)
            {
                string mode = _paintCube != null && _paintCube.OneSide ? "side " + _paintFace : "whole object";
                string hint = _paintCube != null && _paintCube.OneSide ? "" : "  RMB + mouse: rotate, wheel: zoom";
                OutlinedLabel(new Rect(16, 14, 900, 30), "PAINT " + mode + "  LMB draw with cursor" + hint + "  E / Esc exit", 18);

                // Color wheel (transparent outside the circle, black ring) with a marker at the current color
                GUI.DrawTexture(WheelRect, _wheelTex);
                float c = WheelRect.width / 2f;
                float ang = _hue * 2f * Mathf.PI;
                float mx = WheelRect.x + c + Mathf.Cos(ang) * _sat * c;
                float my = WheelRect.y + c - Mathf.Sin(ang) * _sat * c;
                DrawOutlined(new Rect(mx - 5, my - 5, 10, 10), Color.white);

                // Brightness bar: fixed gradient from light (top) to dark (bottom) in the current hue, with a handle
                DrawBox(Grow(ValueRect, 1.5f), Color.black);
                const int Steps = 32;
                for (int i = 0; i < Steps; i++)
                {
                    float v = 1f - i / (float)(Steps - 1);
                    float y = ValueRect.y + i * ValueRect.height / Steps;
                    DrawBox(new Rect(ValueRect.x, y, ValueRect.width, ValueRect.height / Steps + 1), Color.HSVToRGB(_hue, _sat, v));
                }
                float vy = ValueRect.yMax - _val * ValueRect.height;
                DrawOutlined(new Rect(ValueRect.x - 5, vy - 3, ValueRect.width + 10, 6), Color.white);

                // Color preview
                DrawOutlined(PreviewRect, _brushColor);

                // Brush size slider: dark track, light fill up to the handle, round-ish handle
                DrawOutlined(SizeRect, new Color(0.15f, 0.15f, 0.15f));
                float t = (_brushSize - MinBrush) / (float)(MaxBrush - MinBrush);
                float sx = SizeRect.x + t * SizeRect.width;
                DrawBox(new Rect(SizeRect.x, SizeRect.y, sx - SizeRect.x, SizeRect.height), new Color(0.85f, 0.85f, 0.85f));
                DrawOutlined(new Rect(sx - 6, SizeRect.y - 4, 12, SizeRect.height + 8), Color.white);
                GUI.color = Color.white;
                OutlinedLabel(new Rect(SizeRect.xMax + 10, SizeRect.y - 3, 120, 28), "Size " + _brushSize, 16);
                // Eraser: uses the brush size above
                DrawOutlined(EraserRect, _eraser ? new Color(0.8f, 0.25f, 0.25f) : new Color(0.25f, 0.25f, 0.25f));
                OutlinedLabel(new Rect(EraserRect.x + 14, EraserRect.y + 4, EraserRect.width, 28), "ERASER", 16);

                // Views: greyed out in one-side mode (the claimed side is used)
                for (int i = 0; i < ViewNames.Length; i++)
                {
                    Rect r = ViewRect(i);
                        DrawOutlined(r, new Color(0.2f, 0.35f, 0.6f));
                    OutlinedLabel(new Rect(r.x + 14, r.y + 4, r.width, 26), ViewNames[i], 14);
                }

                DrawOutlined(FinishRect, new Color(0.2f, 0.55f, 0.3f));
                string finishText = _paintCube != null
                    ? "Finish drawing   " + PaintStore.DoneCount(_paintCube) + "/" + _paintCube.RegionCount
                    : "Finish drawing";
                OutlinedLabel(new Rect(FinishRect.x + 12, FinishRect.y + 6, FinishRect.width, 28), finishText, 18);

                // Controls, bottom left. Camera controls only apply in whole-object mode.
                string[] help = _paintCube != null && _paintCube.OneSide
                    ? new[] { "Left mouse: paint" }
                    : new[] { "Right mouse: rotate camera", "Middle mouse: zoom in / out", "Left mouse: paint" };
                for (int i = 0; i < help.Length; i++)
                    OutlinedLabel(new Rect(16, Screen.height - 30 - (help.Length - 1 - i) * 26, 400, 26), help[i], 16);
                return;
            }

            if (_cam == null) return;

            // Crosshair dot at screen center
            GUI.Box(new Rect(Screen.width / 2 - 3, Screen.height / 2 - 3, 6, 6), "");
            if (TryHit(CenterRay(), out var hitCube, out _, out _))
                OutlinedLabel(new Rect(Screen.width / 2 - 300, Screen.height / 2 + 30, 600, 32), hitCube.Finished ? "Drawing finished" : "Press E to paint   " + Progress(hitCube), 22);
        }
    }
}
