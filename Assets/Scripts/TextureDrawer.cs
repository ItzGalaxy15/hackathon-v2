using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using StarterAssets;

// Verwerkt invoer, objectinteractie en de tekenlus.
public partial class TextureDrawer : MonoBehaviour
{
    static TextureDrawer activeInstance;

    public Camera playerCamera;
    public float raycastDistance = 5f;
    [Min(0.5f)] public float interactionDistance = 3f;
    public Color paintColor = Color.red;
    [Min(0.01f)] public float brushSize = 0.04f;
    [Range(6, 32)] public int brushSegments = 12;
    [Min(0f)] public float surfaceOffset = 0.002f;
    [Min(2f)] public float crosshairSize = 6f;

    const float paintLayerSpacing = 0.0005f;
    const float eraserRadius = 0.12f;
    readonly Dictionary<Transform, List<PaintStrokeLayer>> paintLayers =
        new Dictionary<Transform, List<PaintStrokeLayer>>();
    Material paintMaterial;
    TextureDrawerTargeting targeting;
    TextureDrawerView drawingView;
    PaintStrokeLayer activePaintLayer;
    Transform activePaintTarget;
    Transform previousTarget;
    Vector3 previousPoint;
    PaintableCube previousPaintTarget;
    Collider previousPaintCollider;
    Vector2 previousPaintUv;
    int previousPaintFace;
    BoxCollider nearbyCube;
    BoxCollider selectedCube;
    PaintableCube nearbyPaintable;
    PaintableCube selectedPaintable;
    int selectedFace;
    bool hasSelectedFace;
    bool eraserActive;
    bool menuOpen;
    bool hasPaintTarget;
    StarterAssetsInputs starterInputs;
    ThirdPersonController thirdPersonController;
    bool previousCursorLocked;
    bool previousCursorInputForLook;
    bool previousControllerEnabled;
    bool initialCursorLocked;
    bool initialCursorInputForLook;
    bool drawingMode;
    bool drawingControllerWasEnabled;
    bool duplicateInstance;
    bool startDrawingRequested;
    bool cancelSelectionRequested;
    bool drawingFaceChangeRequested;
    bool completionPromptOpen;
    bool finishDrawingRequested;
    bool notFinishedDrawingRequested;

    // Verwerkt invoer, richt de cursor en tekent of wist verf.
    void Update()
    {
        if (duplicateInstance)
        {
            return;
        }

        if (startDrawingRequested)
        {
            startDrawingRequested = false;
            if (menuOpen && hasSelectedFace)
            {
                SetMenuOpen(false);
                EnterDrawingMode();
            }
        }
        if (cancelSelectionRequested)
        {
            cancelSelectionRequested = false;
            CancelSelection();
        }
        if (notFinishedDrawingRequested)
        {
            notFinishedDrawingRequested = false;
            CancelSelection();
        }
        if (finishDrawingRequested)
        {
            finishDrawingRequested = false;
            CompleteDrawing();
        }
        if (drawingFaceChangeRequested)
        {
            drawingFaceChangeRequested = false;
            if (drawingMode && (selectedCube != null || selectedPaintable != null))
            {
                drawingView.ChangeFace(selectedCube, selectedPaintable, selectedFace);
                ResetActivePaintLayer();
            }
        }

        Camera cameraToUse = playerCamera != null ? playerCamera : Camera.main;
        if (cameraToUse == null)
        {
            hasPaintTarget = false;
            previousTarget = null;
            previousPaintTarget = null;
            previousPaintCollider = null;
            return;
        }

        targeting.FindNearbyTarget(
            GetPlayerPosition(), interactionDistance, out nearbyCube, out nearbyPaintable);
        if ((selectedCube != null || selectedPaintable != null) &&
            targeting.DistanceToTarget(selectedCube, selectedPaintable, GetPlayerPosition()) > interactionDistance)
        {
            CancelSelection();
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.escapeKey.wasPressedThisFrame && !completionPromptOpen)
            {
                if (drawingMode && selectedPaintable != null &&
                    selectedPaintable.GetComponent<OrigamiFlightPath>() != null)
                {
                    completionPromptOpen = true;
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                else
                {
                    CancelSelection();
                }
            }
            else if (!menuOpen && !drawingMode && keyboard.eKey.wasPressedThisFrame &&
                (nearbyCube != null || nearbyPaintable != null))
            {
                if (selectedCube != nearbyCube || selectedPaintable != nearbyPaintable)
                {
                    selectedCube = nearbyCube;
                    selectedPaintable = nearbyPaintable;
                    hasSelectedFace = false;
                }
                SetMenuOpen(true);
            }
        }

        Vector2 pointerPosition = Mouse.current != null
            ? Mouse.current.position.ReadValue()
            : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        Ray ray = cameraToUse.ScreenPointToRay(pointerPosition);
        bool pointerOverControls = drawingMode && (completionPromptOpen ||
            TextureDrawerMenu.IsPointerOverDrawingControls(pointerPosition));
        float maxRayDistance = raycastDistance;
        if (selectedCube != null)
        {
            float cameraToCube = Vector3.Distance(cameraToUse.transform.position, selectedCube.bounds.center);
            maxRayDistance = Mathf.Max(maxRayDistance, cameraToCube + selectedCube.bounds.extents.magnitude + 1f);
        }
        else if (selectedPaintable != null)
        {
            Bounds bounds = selectedPaintable.WorldBounds;
            float cameraToObject = Vector3.Distance(cameraToUse.transform.position, bounds.center);
            maxRayDistance = Mathf.Max(maxRayDistance, cameraToObject + bounds.extents.magnitude + 1f);
        }
        RaycastHit hit = default;
        hasPaintTarget = !pointerOverControls &&
            targeting.TryGetPaintTarget(ray, maxRayDistance, selectedCube, selectedPaintable, selectedFace, out hit);
        if (drawingMode)
        {
            Cursor.visible = !hasPaintTarget || pointerOverControls;
        }
        if (completionPromptOpen || menuOpen || (selectedCube == null && selectedPaintable == null) || !hasSelectedFace ||
            Mouse.current == null || !Mouse.current.leftButton.isPressed || !hasPaintTarget)
        {
            previousTarget = null;
            previousPaintTarget = null;
            previousPaintCollider = null;
            return;
        }

        if (selectedPaintable != null)
        {
            PaintOnMesh(hit);
            return;
        }

        Transform target = hit.collider.transform;
        if (!paintLayers.TryGetValue(target, out List<PaintStrokeLayer> targetLayers))
        {
            targetLayers = new List<PaintStrokeLayer>();
            paintLayers.Add(target, targetLayers);
        }

        if (eraserActive)
        {
            if (previousTarget == target)
            {
                float distance = Vector3.Distance(previousPoint, hit.point);
                int stamps = Mathf.Max(1, Mathf.CeilToInt(distance / (eraserRadius * 0.5f)));
                for (int i = 1; i <= stamps; i++)
                {
                    Vector3 point = Vector3.Lerp(previousPoint, hit.point, i / (float)stamps);
                    ErasePaintAt(targetLayers, point);
                }
            }
            else
            {
                ErasePaintAt(targetLayers, hit.point);
            }

            previousTarget = target;
            previousPoint = hit.point;
            return;
        }

        if (!EnsurePaintMaterial())
        {
            return;
        }

        if (activePaintLayer == null || activePaintTarget != target)
        {
            activePaintTarget = target;
            float layerOffset = targetLayers.Count * paintLayerSpacing;
            activePaintLayer = new PaintStrokeLayer(
                target, paintColor, paintMaterial, layerOffset, selectedCube, selectedFace);
            targetLayers.Add(activePaintLayer);
        }

        float radius = Mathf.Max(brushSize, 0.01f);
        float spacing = radius * 0.5f;
        if (previousTarget == target)
        {
            float distance = Vector3.Distance(previousPoint, hit.point);
            int stamps = Mathf.CeilToInt(distance / spacing);
            for (int i = 1; i <= stamps; i++)
            {
                Vector3 point = Vector3.Lerp(previousPoint, hit.point, i / (float)stamps);
                activePaintLayer.AddStamp(point, hit.normal, radius, brushSegments, surfaceOffset);
            }
        }
        else
        {
            activePaintLayer.AddStamp(hit.point, hit.normal, radius, brushSegments, surfaceOffset);
        }

        previousTarget = target;
        previousPoint = hit.point;
    }

    // Zoekt de spelercomponenten en maakt de tekenhulpen klaar.
    void Awake()
    {
        if (activeInstance != null && activeInstance != this)
        {
            duplicateInstance = true;
            enabled = false;
            Debug.LogWarning("A second TextureDrawer was disabled. Keep only one on the player.", this);
            return;
        }

        activeInstance = this;
        targeting = new TextureDrawerTargeting(transform.root);
        drawingView = new TextureDrawerView(transform.root);
        starterInputs = GetComponent<StarterAssetsInputs>();
        if (starterInputs == null)
        {
            starterInputs = GetComponentInParent<StarterAssetsInputs>();
        }
        if (starterInputs == null)
        {
            starterInputs = GetComponentInChildren<StarterAssetsInputs>();
        }

        thirdPersonController = GetComponent<ThirdPersonController>();
        if (thirdPersonController == null)
        {
            thirdPersonController = GetComponentInParent<ThirdPersonController>();
        }
        if (thirdPersonController == null)
        {
            thirdPersonController = GetComponentInChildren<ThirdPersonController>();
        }
        initialCursorLocked = starterInputs == null || starterInputs.cursorLocked;
        initialCursorInputForLook = starterInputs == null || starterInputs.cursorInputForLook;
    }

    // Herstelt spelersinstellingen en verwijdert tijdelijke verfmeshes.
    void OnDestroy()
    {
        if (duplicateInstance)
        {
            return;
        }

        SetMenuOpen(false);
        RestorePlayerControls();
        if (activeInstance == this)
        {
            activeInstance = null;
        }
        if (paintMaterial != null)
        {
            Destroy(paintMaterial);
        }
        foreach (List<PaintStrokeLayer> targetLayers in paintLayers.Values)
        {
            foreach (PaintStrokeLayer layer in targetLayers)
            {
                layer.Dispose();
            }
        }
    }

}
