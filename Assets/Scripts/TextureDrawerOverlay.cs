using UnityEngine;
using UnityEngine.InputSystem;

// Kiest welke tekeninterface of hint zichtbaar is.
internal static class TextureDrawerOverlay
{
    static GUIStyle statusBoxStyle;

    // Geeft menuacties terug aan de TextureDrawer-controller.
    internal static TextureDrawerMenu.Result Draw(bool menuOpen, Color paintColor, bool eraserActive,
        string cubeName, bool hasSelectedFace, int selectedFace, bool drawingMode, bool hasPaintTarget,
        float crosshairSize, bool showInteractionPrompt, bool showFacePrompt, bool showCompletionPrompt)
    {
        if (!menuOpen && !drawingMode && Event.current.type != EventType.Repaint)
        {
            return default;
        }

        if (menuOpen)
        {
            return TextureDrawerMenu.Draw(paintColor, eraserActive, cubeName, hasSelectedFace, selectedFace);
        }

        if (drawingMode)
        {
            if (showCompletionPrompt)
            {
                return TextureDrawerMenu.DrawCompletionPrompt();
            }

            TextureDrawerMenu.Result drawingControls = TextureDrawerMenu.DrawDrawingControls(
                paintColor,
                eraserActive,
                hasSelectedFace,
                selectedFace);
            if (hasPaintTarget)
            {
                DrawPointCrosshair(crosshairSize);
            }
            return drawingControls;
        }

        if (showInteractionPrompt)
        {
            GUI.Box(new Rect(Screen.width * 0.5f - 150f, Screen.height - 70f, 300f, 32f),
                "Press E to paint this object", GetStatusBoxStyle());
        }
        else if (showFacePrompt)
        {
            GUI.Box(new Rect(Screen.width * 0.5f - 180f, Screen.height - 70f, 360f, 32f),
                "Side: " + TextureDrawerMenu.GetFaceName(selectedFace) +
                "  |  E: settings  |  Esc: exit", GetStatusBoxStyle());
        }

        return default;
    }

    // Maakt de witte stijl voor hintteksten.
    static GUIStyle GetStatusBoxStyle()
    {
        if (statusBoxStyle == null)
        {
            statusBoxStyle = new GUIStyle(GUI.skin.box);
            statusBoxStyle.normal.textColor = Color.white;
        }

        return statusBoxStyle;
    }

    // Tekent het vizier op de huidige muispositie.
    static void DrawPointCrosshair(float crosshairSize)
    {
        if (Mouse.current == null)
        {
            return;
        }

        Vector2 mousePosition = Mouse.current.position.ReadValue();
        float centerX = mousePosition.x;
        float centerY = Screen.height - mousePosition.y;
        float size = Mathf.Max(crosshairSize, 2f);
        DrawRect(new Rect(centerX - size * 0.5f - 1f, centerY - size * 0.5f - 1f, size + 2f, size + 2f), Color.black);
        DrawRect(new Rect(centerX - size * 0.5f, centerY - size * 0.5f, size, size), Color.green);
    }

    static void DrawRect(Rect rect, Color color)
    {
        Color previousColor = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previousColor;
    }
}
