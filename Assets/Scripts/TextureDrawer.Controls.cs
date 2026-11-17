using UnityEngine;

// Beheert het menu en tijdelijk gedrag van de speler.
public partial class TextureDrawer
{
    // Gebruikt de positie van de invoercomponent, indien aanwezig.
    Vector3 GetPlayerPosition()
    {
        return starterInputs != null ? starterInputs.transform.position : transform.position;
    }

    // Zet beweging en cursor goed voor het menu.
    void SetMenuOpen(bool open)
    {
        if (menuOpen == open)
        {
            return;
        }

        menuOpen = open;
        previousTarget = null;

        if (menuOpen)
        {
            previousCursorLocked = starterInputs == null || starterInputs.cursorLocked;
            previousCursorInputForLook = starterInputs == null || starterInputs.cursorInputForLook;
            previousControllerEnabled = thirdPersonController != null && thirdPersonController.enabled;
            if (starterInputs != null)
            {
                starterInputs.cursorLocked = false;
                starterInputs.cursorInputForLook = false;
                starterInputs.look = Vector2.zero;
                starterInputs.move = Vector2.zero;
            }
            if (thirdPersonController != null)
            {
                thirdPersonController.enabled = false;
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else
        {
            if (starterInputs != null)
            {
                starterInputs.cursorLocked = previousCursorLocked;
                starterInputs.cursorInputForLook = previousCursorInputForLook;
            }
            if (thirdPersonController != null)
            {
                thirdPersonController.enabled = previousControllerEnabled;
            }
            Cursor.lockState = previousCursorLocked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !previousCursorLocked;
        }
    }

    // Zet de camera op de gekozen zijde en pauzeert de speler.
    void EnterDrawingMode()
    {
        drawingMode = true;
        drawingControllerWasEnabled = thirdPersonController != null && thirdPersonController.enabled;
        if (thirdPersonController != null)
        {
            thirdPersonController.enabled = false;
        }
        if (starterInputs != null)
        {
            starterInputs.cursorLocked = false;
            starterInputs.cursorInputForLook = false;
            starterInputs.look = Vector2.zero;
        }
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = false;
        activePaintLayer = null;
        activePaintTarget = null;
        Camera cameraToUse = playerCamera != null ? playerCamera : Camera.main;
        if (!drawingView.Enter(cameraToUse, selectedCube, selectedPaintable, selectedFace))
        {
            Debug.LogError("TextureDrawer could not position the drawing view. Check the camera and selected cube.", this);
            RestorePlayerControls();
            return;
        }
        previousTarget = null;
    }

    // Herstelt camera, cursor en spelerbesturing.
    void RestorePlayerControls()
    {
        if (drawingMode)
        {
            drawingView.Restore();
        }
        if (drawingMode && thirdPersonController != null)
        {
            thirdPersonController.enabled = drawingControllerWasEnabled;
        }
        drawingMode = false;
        if (starterInputs != null)
        {
            starterInputs.cursorLocked = initialCursorLocked;
            starterInputs.cursorInputForLook = initialCursorInputForLook;
            starterInputs.look = Vector2.zero;
        }
        Cursor.lockState = initialCursorLocked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !initialCursorLocked;
    }

    // Sluit de tekenmodus en maakt de kubuskeuze ongedaan.
    void CancelSelection()
    {
        if (menuOpen)
        {
            SetMenuOpen(false);
        }
        completionPromptOpen = false;
        selectedCube = null;
        selectedPaintable = null;
        hasSelectedFace = false;
        previousTarget = null;
        previousPaintTarget = null;
        previousPaintCollider = null;
        hasPaintTarget = false;
        RestorePlayerControls();
    }

    // Start de vlucht en sluit de tekenmodus af.
    void CompleteDrawing()
    {
        completionPromptOpen = false;
        if (selectedPaintable != null)
        {
            OrigamiFlightPath flightPath = selectedPaintable.GetComponent<OrigamiFlightPath>();
            if (flightPath != null)
            {
                flightPath.StartFlight();
            }
            else
            {
                Debug.LogError("The selected paintable has no OrigamiFlightPath component.", selectedPaintable);
            }
        }

        CancelSelection();
    }

    // Tekent de interface en verwerkt knopkeuzes.
    void OnGUI()
    {
        TextureDrawerMenu.Result result = TextureDrawerOverlay.Draw(
            menuOpen,
            paintColor,
            eraserActive,
            selectedCube != null ? selectedCube.name :
                selectedPaintable != null ? selectedPaintable.name : "Kubus",
            hasSelectedFace,
            selectedFace,
            drawingMode,
            hasPaintTarget,
            crosshairSize,
            selectedCube == null && selectedPaintable == null &&
                (nearbyCube != null || nearbyPaintable != null),
            (selectedCube != null || selectedPaintable != null) && hasSelectedFace,
            completionPromptOpen);
        if (result.notFinished)
        {
            notFinishedDrawingRequested = true;
        }
        if (result.finishDrawing)
        {
            finishDrawingRequested = true;
        }
        if (result.colorSelected)
        {
            bool colorChanged = eraserActive || !((Color32)paintColor).Equals((Color32)result.color);
            paintColor = result.color;
            eraserActive = false;
            if (colorChanged && drawingMode)
            {
                ResetActivePaintLayer();
            }
        }
        if (result.eraserSelected && !eraserActive)
        {
            eraserActive = true;
            ResetActivePaintLayer();
        }
        if (result.faceSelected)
        {
            if (!hasSelectedFace || selectedFace != result.faceIndex)
            {
                selectedFace = result.faceIndex;
                hasSelectedFace = true;
                if (drawingMode)
                {
                    drawingFaceChangeRequested = true;
                }
            }
        }
        if (result.startDrawing && hasSelectedFace)
        {
            startDrawingRequested = true;
        }
        if (result.cancel)
        {
            cancelSelectionRequested = true;
        }
    }
}
