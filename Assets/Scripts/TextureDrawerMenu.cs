using UnityEngine;

// Tekent het A4-menu en de kleur- en zijdepaneelknoppen.
internal static class TextureDrawerMenu
{
    static readonly Color[] colors =
    {
        Color.red,
        Color.blue,
        Color.green,
        Color.yellow,
        new Color(1f, 0.45f, 0f),
        new Color(0.65f, 0.2f, 0.85f),
        Color.white,
        Color.black
    };

    static readonly string[] colorNames =
    {
        "Red", "Blue", "Green", "Yellow", "Orange", "Purple", "White", "Black"
    };

    static readonly string[] faceNames =
    {
        "Front", "Back", "Left", "Right", "Top", "Bottom"
    };

    static readonly int[] selectableFaces = { 0, 2, 3, 4 };

    static GUIStyle titleStyle;
    static GUIStyle subtitleStyle;
    static GUIStyle panelTitleStyle;
    static GUIStyle centerLabelStyle;
    static GUIStyle colorLabelStyle;
    static GUIStyle completionTitleStyle;
    static GUIStyle completionMessageStyle;

    internal struct Result
    {
        public bool colorSelected;
        public Color color;
        public bool eraserSelected;
        public bool faceSelected;
        public int faceIndex;
        public bool startDrawing;
        public bool cancel;
        public bool notFinished;
        public bool finishDrawing;
    }

    // Toont het volledige menu voordat het tekenen begint.
    internal static Result Draw(Color selectedColor, bool eraserActive, string cubeName, bool hasSelectedFace,
        int selectedFace)
    {
        EnsureStyles();

        Result result = new Result();
        DrawRect(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.025f, 0.04f, 0.07f, 0.82f));

        const float paperRatio = 210f / 297f;
        float sideWidth = Mathf.Clamp(Screen.width * 0.18f, 130f, 220f);
        float gap = 18f;
        float maxPaperWidth = Screen.width - 40f - sideWidth * 2f - gap * 2f;
        float paperHeight = Mathf.Min(680f, Screen.height - 60f, maxPaperWidth / paperRatio);
        float paperWidth = paperHeight * paperRatio;
        float totalWidth = sideWidth * 2f + paperWidth + gap * 2f;
        float startX = (Screen.width - totalWidth) * 0.5f;
        float top = (Screen.height - paperHeight) * 0.5f;

        Rect colorPanel = new Rect(startX, top, sideWidth, paperHeight);
        Rect paper = new Rect(colorPanel.xMax + gap, top, paperWidth, paperHeight);
        Rect facePanel = new Rect(paper.xMax + gap, top, sideWidth, paperHeight);

        DrawPanel(colorPanel, "COLORS");
        DrawColors(colorPanel, selectedColor, eraserActive, ref result);
        DrawPaper(paper, cubeName, hasSelectedFace, selectedFace);
        DrawPanel(facePanel, "SIDES");
        DrawFaces(facePanel, hasSelectedFace, selectedFace, ref result);
        DrawPaperButtons(paper, hasSelectedFace, ref result);

        return result;
    }

    // Toont alleen de bedieningspanelen tijdens het tekenen.
    internal static Result DrawDrawingControls(Color selectedColor, bool eraserActive, bool hasSelectedFace,
        int selectedFace)
    {
        EnsureStyles();
        GetDrawingPanelRects(out Rect colorPanel, out Rect facePanel);

        Result result = new Result();
        DrawPanel(colorPanel, "COLORS");
        DrawColors(colorPanel, selectedColor, eraserActive, ref result);
        DrawPanel(facePanel, "SIDES");
        DrawFaces(facePanel, hasSelectedFace, selectedFace, ref result);
        return result;
    }

    // Vraagt of de speler klaar is met tekenen.
    internal static Result DrawCompletionPrompt()
    {
        EnsureStyles();

        Result result = new Result();
        DrawRect(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.01f, 0.02f, 0.04f, 0.82f));

        float panelWidth = Mathf.Min(420f, Screen.width - 32f);
        Rect panel = new Rect(
            (Screen.width - panelWidth) * 0.5f,
            (Screen.height - 210f) * 0.5f,
            panelWidth,
            210f);
        DrawRect(panel, new Color(0.08f, 0.1f, 0.14f, 1f));
        DrawRect(new Rect(panel.x, panel.y, panel.width, 3f), new Color(0.24f, 0.67f, 0.95f));
        GUI.Label(new Rect(panel.x + 20f, panel.y + 28f, panel.width - 40f, 38f),
            "Are you finished drawing?", completionTitleStyle);
        GUI.Label(new Rect(panel.x + 20f, panel.y + 72f, panel.width - 40f, 28f),
            "Choose whether to keep drawing or let the origami fly.", completionMessageStyle);

        float buttonWidth = (panel.width - 54f) * 0.5f;
        Rect notFinishedButton = new Rect(panel.x + 18f, panel.y + 132f, buttonWidth, 42f);
        Rect doneButton = new Rect(notFinishedButton.xMax + 18f, notFinishedButton.y, buttonWidth, 42f);
        result.notFinished = GUI.Button(notFinishedButton, "NOT FINISHED");
        result.finishDrawing = GUI.Button(doneButton, "DONE");
        return result;
    }

    internal static bool IsPointerOverDrawingControls(Vector2 pointerPosition)
    {
        GetDrawingPanelRects(out Rect colorPanel, out Rect facePanel);
        Vector2 guiPosition = new Vector2(pointerPosition.x, Screen.height - pointerPosition.y);
        return colorPanel.Contains(guiPosition) || facePanel.Contains(guiPosition);
    }

    internal static string GetFaceName(int faceIndex)
    {
        return faceIndex >= 0 && faceIndex < faceNames.Length ? faceNames[faceIndex] : faceNames[0];
    }

    // Berekent vaste schermposities voor de zijpanelen.
    static void GetDrawingPanelRects(out Rect colorPanel, out Rect facePanel)
    {
        float sideWidth = Mathf.Clamp(Screen.width * 0.18f, 130f, 210f);
        float panelHeight = Mathf.Min(440f, Screen.height - 40f);
        float top = (Screen.height - panelHeight) * 0.5f;
        colorPanel = new Rect(12f, top, sideWidth, panelHeight);
        facePanel = new Rect(Screen.width - sideWidth - 12f, top, sideWidth, panelHeight);
    }

    static void DrawPanel(Rect panel, string title)
    {
        DrawRect(panel, new Color(0.08f, 0.1f, 0.14f, 0.98f));
        DrawRect(new Rect(panel.x, panel.y, panel.width, 3f), new Color(0.24f, 0.67f, 0.95f));
        GUI.Label(new Rect(panel.x + 8f, panel.y + 12f, panel.width - 16f, 30f), title, panelTitleStyle);
    }

    // Tekent de kleurkeuzes en de gumknop.
    static void DrawColors(Rect panel, Color selectedColor, bool eraserActive, ref Result result)
    {
        float rowHeight = Mathf.Min(44f, (panel.height - 142f) / colors.Length);
        for (int i = 0; i < colors.Length; i++)
        {
            Rect row = new Rect(panel.x + 12f, panel.y + 52f + i * rowHeight, panel.width - 24f, rowHeight - 5f);
            Color previousBackground = GUI.backgroundColor;
            Color previousContent = GUI.contentColor;
            GUI.backgroundColor = new Color(0.15f, 0.17f, 0.21f);
            GUI.contentColor = Color.white;
            if (GUI.Button(row, GUIContent.none))
            {
                result.colorSelected = true;
                result.color = colors[i];
            }
            GUI.backgroundColor = previousBackground;
            GUI.contentColor = previousContent;

            float swatchSize = Mathf.Min(22f, Mathf.Max(0f, row.height - 6f));
            Rect swatch = new Rect(row.x + 8f, row.y + (row.height - swatchSize) * 0.5f,
                swatchSize, swatchSize);
            DrawRect(swatch, colors[i]);
            DrawBorder(swatch, 1.5f, new Color(0.75f, 0.78f, 0.82f));
            float labelX = swatch.xMax + 10f;
            GUI.Label(new Rect(labelX, row.y, row.xMax - labelX, row.height),
                colorNames[i], colorLabelStyle);

            if (!eraserActive && ((Color32)selectedColor).Equals((Color32)colors[i]))
            {
                DrawBorder(row, 2f, Color.white);
            }
        }

        Rect eraserRow = new Rect(panel.x + 12f, panel.yMax - 48f, panel.width - 24f, 36f);
        Color previousEraserBackground = GUI.backgroundColor;
        Color previousEraserContent = GUI.contentColor;
        GUI.backgroundColor = new Color(0.15f, 0.17f, 0.21f);
        GUI.contentColor = Color.white;
        if (GUI.Button(eraserRow, "ERASER"))
        {
            result.eraserSelected = true;
        }
        GUI.backgroundColor = previousEraserBackground;
        GUI.contentColor = previousEraserContent;
        if (eraserActive)
        {
            DrawBorder(eraserRow, 2f, Color.white);
        }
    }

    // Tekent het A4-blad en de korte instructies.
    static void DrawPaper(Rect paper, string cubeName, bool hasSelectedFace, int selectedFace)
    {
        DrawRect(new Rect(paper.x + 7f, paper.y + 8f, paper.width, paper.height), new Color(0f, 0f, 0f, 0.35f));
        DrawRect(paper, new Color(0.97f, 0.965f, 0.94f, 1f));
        DrawBorder(paper, 1f, new Color(0.75f, 0.75f, 0.72f));

        GUI.Label(new Rect(paper.x + 20f, paper.y + 20f, paper.width - 40f, 34f), "A4  |  DRAWING SHEET", titleStyle);
        GUI.Label(new Rect(paper.x + 20f, paper.y + 54f, paper.width - 40f, 24f), cubeName, subtitleStyle);
        DrawRect(new Rect(paper.x + 22f, paper.y + 82f, paper.width - 44f, 1f), new Color(0.76f, 0.76f, 0.73f));

        Rect canvas = new Rect(paper.x + 24f, paper.y + 98f, paper.width - 48f, paper.height - 184f);
        DrawRect(canvas, Color.white);
        DrawBorder(canvas, 1f, new Color(0.86f, 0.86f, 0.83f));
        DrawCanvasGrid(canvas);

        string previewText = hasSelectedFace
            ? "Selected side: " + GetFaceName(selectedFace)
            : "Choose a side on the right";
        GUI.Label(new Rect(canvas.x + 12f, canvas.y + 18f, canvas.width - 24f, 28f), previewText, centerLabelStyle);
        GUI.Label(new Rect(canvas.x + 12f, canvas.yMax - 68f, canvas.width - 24f, 50f),
            "Choose a color on the left.\nClick 'Start Drawing' when you're ready.", centerLabelStyle);

    }

    // Geeft het tekenblad een licht raster.
    static void DrawCanvasGrid(Rect canvas)
    {
        Color gridColor = new Color(0.86f, 0.89f, 0.91f, 0.6f);
        for (int i = 1; i < 10; i++)
        {
            float y = canvas.y + canvas.height * i / 10f;
            DrawRect(new Rect(canvas.x + 1f, y, canvas.width - 2f, 1f), gridColor);
        }
        for (int i = 1; i < 7; i++)
        {
            float x = canvas.x + canvas.width * i / 7f;
            DrawRect(new Rect(x, canvas.y + 1f, 1f, canvas.height - 2f), gridColor);
        }
    }

    // Tekent de vier beschikbare kubuszijdes.
    static void DrawFaces(Rect panel, bool hasSelectedFace, int selectedFace, ref Result result)
    {
        float buttonHeight = Mathf.Min(62f, (panel.height - 104f) / 2f);
        float buttonWidth = (panel.width - 34f) * 0.5f;
        Color previousContent = GUI.contentColor;
        GUI.contentColor = Color.white;
        for (int i = 0; i < selectableFaces.Length; i++)
        {
            int faceIndex = selectableFaces[i];
            int column = i % 2;
            int row = i / 2;
            Rect button = new Rect(
                panel.x + 12f + column * (buttonWidth + 10f),
                panel.y + 56f + row * (buttonHeight + 10f),
                buttonWidth,
                buttonHeight);
            string label = faceNames[faceIndex];
            if (hasSelectedFace && selectedFace == faceIndex)
            {
                label = "> " + label;
            }
            if (GUI.Button(button, label))
            {
                result.faceSelected = true;
                result.faceIndex = faceIndex;
            }
        }
        GUI.contentColor = previousContent;
    }

    // Toont de start- en annuleerknoppen.
    static void DrawPaperButtons(Rect paper, bool hasSelectedFace, ref Result result)
    {
        float buttonWidth = paper.width - 44f;
        Rect startButton = new Rect(paper.x + 22f, paper.yMax - 64f, buttonWidth, 34f);
        bool previousEnabled = GUI.enabled;
        GUI.enabled = hasSelectedFace;
        if (GUI.Button(startButton, "START DRAWING"))
        {
            result.startDrawing = true;
        }
        GUI.enabled = previousEnabled;

        Rect cancelButton = new Rect(paper.x + 22f, paper.yMax - 26f, buttonWidth, 22f);
        if (GUI.Button(cancelButton, "Cancel (Esc)"))
        {
            result.cancel = true;
        }
    }

    // Maakt tekststijlen één keer aan.
    static void EnsureStyles()
    {
        if (titleStyle != null)
        {
            return;
        }

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 20,
            fontStyle = FontStyle.Bold
        };
        titleStyle.normal.textColor = new Color(0.12f, 0.14f, 0.18f);

        subtitleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 13,
            fontStyle = FontStyle.Bold
        };
        subtitleStyle.normal.textColor = new Color(0.18f, 0.22f, 0.28f);

        panelTitleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 14,
            fontStyle = FontStyle.Bold
        };
        panelTitleStyle.normal.textColor = Color.white;

        colorLabelStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 13
        };
        colorLabelStyle.normal.textColor = Color.white;

        centerLabelStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 13,
            wordWrap = true
        };
        centerLabelStyle.normal.textColor = new Color(0.32f, 0.35f, 0.4f);

        completionTitleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 21,
            fontStyle = FontStyle.Bold
        };
        completionTitleStyle.normal.textColor = Color.white;

        completionMessageStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 13
        };
        completionMessageStyle.normal.textColor = new Color(0.8f, 0.84f, 0.9f);
    }

    // Tekent een eenvoudige rand om een rechthoek.
    static void DrawBorder(Rect rect, float thickness, Color color)
    {
        DrawRect(new Rect(rect.x - thickness, rect.y - thickness, rect.width + thickness * 2f, thickness), color);
        DrawRect(new Rect(rect.x - thickness, rect.yMax, rect.width + thickness * 2f, thickness), color);
        DrawRect(new Rect(rect.x - thickness, rect.y, thickness, rect.height), color);
        DrawRect(new Rect(rect.xMax, rect.y, thickness, rect.height), color);
    }

    static void DrawRect(Rect rect, Color color)
    {
        Color previousColor = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previousColor;
    }
}
