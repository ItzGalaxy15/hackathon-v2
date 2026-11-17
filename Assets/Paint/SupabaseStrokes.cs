using System;
using System.Collections;
using UnityEngine;

// Stroke log in the Supabase table "strokes". One row per finished stroke.
// Points are UVs (0-1) on the object's paint layout, so strokes stay sharp at any texture size.
public static class SupabaseStrokes
{
    [Serializable] class StrokeRow { public string cube_id; public int side; public string player_id; public string color; public int radius; public Vector2[] points; }
    [Serializable] class StrokeRead { public int side; public string color; public int radius; public Vector2[] points; }
    [Serializable] class StrokeList { public StrokeRead[] items; }
    [Serializable] class FinishRow { public string cube_id; public int effect; }
    [Serializable] class FinishRead { public int effect; }
    [Serializable] class FinishList { public FinishRead[] items; }

    // Stores that the object is finished, with the effect that was played.
    public static IEnumerator SaveFinish(SupabaseConfig cfg, PaintableCube cube, int effect)
    {
        if (cfg == null || !cfg.IsSet) yield break;
        var row = new FinishRow { cube_id = cube.CubeId, effect = effect };
        var resp = new SupabaseSideClaims.Resp();
        yield return SupabaseSideClaims.Post(cfg, "finished_objects", JsonUtility.ToJson(row), resp);
        if (resp.Code != 201 && resp.Code != 200 && resp.Code != 409) // 409: already finished
            Debug.LogWarning("Finish save failed (HTTP " + resp.Code + "): " + resp.Body);
    }

    public static IEnumerator Save(SupabaseConfig cfg, PaintableCube cube, int side, string playerId, Color color, int radius, Vector2[] points)
    {
        if (cfg == null || !cfg.IsSet) yield break;

        var row = new StrokeRow
        {
            cube_id = cube.CubeId, side = side, player_id = playerId,
            color = ColorUtility.ToHtmlStringRGB(color), radius = radius, points = points
        };
        var resp = new SupabaseSideClaims.Resp();
        yield return SupabaseSideClaims.Post(cfg, "strokes", JsonUtility.ToJson(row), resp);
        if (resp.Code != 201 && resp.Code != 200)
            Debug.LogWarning("Stroke save failed (HTTP " + resp.Code + "): " + resp.Body);
    }

    // Loads every stroke of an object (in order) and replays it onto its texture.
    public static IEnumerator Load(SupabaseConfig cfg, PaintableCube cube)
    {
        if (cfg == null || !cfg.IsSet)
        {
            cube.RemoteLoaded = true;
            yield break;
        }

        var resp = new SupabaseSideClaims.Resp();
        yield return SupabaseSideClaims.Get(cfg, $"strokes?cube_id=eq.{cube.CubeId}&select=side,color,radius,points&order=id.asc", resp);
        if (resp.Code != 200)
        {
            Debug.LogWarning("Stroke load failed (HTTP " + resp.Code + "): " + resp.Body);
            yield break; // not marked loaded, so the next E press tries again
        }

        var list = JsonUtility.FromJson<StrokeList>("{\"items\":" + resp.Body + "}");
        if (list?.items != null)
        {
            foreach (var s in list.items)
                if (ColorUtility.TryParseHtmlString("#" + s.color, out Color c))
                    cube.ReplayStroke(s.points, c, s.radius);
        }
        // If the object was already finished, lock it and play the same effect.
        var fin = new SupabaseSideClaims.Resp();
        yield return SupabaseSideClaims.Get(cfg, $"finished_objects?cube_id=eq.{cube.CubeId}&select=effect", fin);
        if (fin.Code == 200)
        {
            var finList = JsonUtility.FromJson<FinishList>("{\"items\":" + fin.Body + "}");
            if (finList?.items != null && finList.items.Length > 0) cube.Finish(finList.items[0].effect);
        }
        cube.RemoteLoaded = true;
    }
}
