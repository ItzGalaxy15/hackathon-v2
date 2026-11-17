using UnityEngine;
using UnityEngine.InputSystem;

// Verplaatst de camera voor tekenen en herstelt hem daarna.
internal sealed class TextureDrawerView
{
    readonly Transform playerRoot;
    Camera drawingCamera;
    Vector3 originalCameraPosition;
    Quaternion originalCameraRotation;
    float originalFieldOfView;
    float originalOrthographicSize;
    bool originalOrthographic;
    Renderer[] playerRenderers;
    bool[] originalRendererStates;
    bool isActive;

    internal TextureDrawerView(Transform playerRoot)
    {
        this.playerRoot = playerRoot;
    }

    // Bewaart de huidige weergave en richt de camera op de kubuszijde.
    internal bool Enter(Camera camera, BoxCollider cube, PaintableCube paintable, int face)
    {
        if (camera == null || (cube == null && paintable == null))
        {
            return false;
        }

        drawingCamera = camera;
        originalCameraPosition = camera.transform.position;
        originalCameraRotation = camera.transform.rotation;
        originalFieldOfView = camera.fieldOfView;
        originalOrthographic = camera.orthographic;
        originalOrthographicSize = camera.orthographicSize;

        isActive = true;
        PositionCamera(cube, paintable, face);

        playerRenderers = playerRoot.GetComponentsInChildren<Renderer>(true);
        originalRendererStates = new bool[playerRenderers.Length];
        for (int i = 0; i < playerRenderers.Length; i++)
        {
            originalRendererStates[i] = playerRenderers[i].enabled;
            playerRenderers[i].enabled = false;
        }

        WarpCursorToCenter();
        return true;
    }

    // Richt de camera opnieuw wanneer een andere zijde wordt gekozen.
    internal void ChangeFace(BoxCollider cube, PaintableCube paintable, int face)
    {
        if (!isActive || (cube == null && paintable == null))
        {
            return;
        }

        PositionCamera(cube, paintable, face);
    }

    // Plaatst de camera recht voor het midden van de zijde.
    void PositionCamera(BoxCollider cube, PaintableCube paintable, int face)
    {
        if (paintable != null)
        {
            paintable.GetOrbitView(out _, out float radius);
            paintable.GetFaceView(
                TextureDrawerTargeting.MenuFaceToPaintableSide(face),
                Mathf.Max(2f, radius * 2.5f),
                out Vector3 paintPosition,
                out Quaternion paintRotation,
                out float halfHeight);
            drawingCamera.transform.SetPositionAndRotation(paintPosition, paintRotation);
            drawingCamera.orthographic = true;
            drawingCamera.orthographicSize = halfHeight;
            return;
        }

        Vector3 localNormal = TextureDrawerTargeting.GetFaceNormal(face);
        Vector3 localFaceCenter = cube.center + Vector3.Scale(cube.size * 0.5f, localNormal);
        Vector3 faceCenter = cube.transform.TransformPoint(localFaceCenter);
        Vector3 faceNormal = cube.transform.TransformDirection(localNormal).normalized;
        float distance = Mathf.Max(2f, cube.bounds.extents.magnitude * 2.5f);
        Vector3 cameraPosition = faceCenter + faceNormal * distance;
        Vector3 cameraUp = Mathf.Abs(Vector3.Dot(faceNormal, Vector3.up)) > 0.95f
            ? Vector3.forward
            : Vector3.up;

        drawingCamera.transform.SetPositionAndRotation(
            cameraPosition,
            Quaternion.LookRotation(-faceNormal, cameraUp));
        drawingCamera.orthographic = originalOrthographic;
        drawingCamera.orthographicSize = originalOrthographicSize;
        drawingCamera.fieldOfView = Mathf.Max(originalFieldOfView, 35f);
    }

    // Zet de cursor in het midden zodat tekenen direct start.
    static void WarpCursorToCenter()
    {
        if (Mouse.current != null)
        {
            Mouse.current.WarpCursorPosition(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
        }
    }

    // Zet camera en spelerweergave terug naar de vorige staat.
    internal void Restore()
    {
        if (!isActive)
        {
            return;
        }

        if (drawingCamera != null)
        {
            drawingCamera.transform.SetPositionAndRotation(originalCameraPosition, originalCameraRotation);
            drawingCamera.fieldOfView = originalFieldOfView;
            drawingCamera.orthographic = originalOrthographic;
            drawingCamera.orthographicSize = originalOrthographicSize;
        }

        for (int i = 0; i < playerRenderers.Length; i++)
        {
            if (playerRenderers[i] != null)
            {
                playerRenderers[i].enabled = originalRendererStates[i];
            }
        }

        drawingCamera = null;
        playerRenderers = null;
        originalRendererStates = null;
        isActive = false;
    }
}
