using System.Collections.Generic;
using UnityEngine;

// Beheert verf- en gumlagen voor TextureDrawer.
public partial class TextureDrawer
{
    // Begint een nieuwe laag na een kleur- of zijdewisseling.
    void ResetActivePaintLayer()
    {
        activePaintLayer = null;
        activePaintTarget = null;
        previousTarget = null;
        previousPaintTarget = null;
        previousPaintCollider = null;
    }

    // Tekent op de UV-textuur van een mesh in plaats van een extra meshlaag.
    void PaintOnMesh(RaycastHit hit)
    {
        Vector2 uv = hit.textureCoord;
        bool continueStroke = previousPaintTarget == selectedPaintable &&
            previousPaintCollider == hit.collider && previousPaintFace == selectedFace;
        Vector2 startUv = continueStroke ? previousPaintUv : uv;
        int side = selectedPaintable.SideOf(hit.collider, hit.triangleIndex);
        int brushRadiusInPixels =
            selectedPaintable.GetBrushRadiusPixels(brushSize, hit.collider, side);
        if (eraserActive)
        {
            int eraserRadiusInPixels =
                Mathf.Max(brushRadiusInPixels,
                    selectedPaintable.GetBrushRadiusPixels(eraserRadius, hit.collider, side));
            selectedPaintable.Erase(startUv, uv, eraserRadiusInPixels, hit.collider, side);
        }
        else
        {
            selectedPaintable.Paint(startUv, uv, paintColor, brushRadiusInPixels, hit.collider, side);
        }

        previousPaintTarget = selectedPaintable;
        previousPaintCollider = hit.collider;
        previousPaintUv = uv;
        previousPaintFace = selectedFace;
    }

    // Gumt stempels van alle lagen op de gekozen kubuszijde.
    void ErasePaintAt(List<PaintStrokeLayer> targetLayers, Vector3 point)
    {
        for (int i = targetLayers.Count - 1; i >= 0; i--)
        {
            PaintStrokeLayer layer = targetLayers[i];
            layer.Erase(point, eraserRadius, selectedFace);
            if (layer.IsEmpty)
            {
                layer.Dispose();
                targetLayers.RemoveAt(i);
            }
        }
    }

    // Maakt een materiaal dat de verf zonder belichting toont.
    bool EnsurePaintMaterial()
    {
        if (paintMaterial != null)
        {
            return true;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
        {
            shader = Shader.Find("Unlit/Color");
        }

        if (shader == null)
        {
            Debug.LogError("TextureDrawer could not find a supported unlit shader for paint.", this);
            enabled = false;
            return false;
        }

        paintMaterial = new Material(shader);
        paintMaterial.color = paintColor;
        return true;
    }
}
