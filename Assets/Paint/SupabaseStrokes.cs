using System;
using System.Collections;
using UnityEngine;

// Stroke log in the Supabase table "strokes". One row per finished stroke.
// Points are UVs (0-1) on the object's paint layout, so strokes stay sharp at any texture size.
// Finished objects are kept in "finished_objects" (one row per object, with its last pose in the air).
public static class SupabaseStrokes
{
    [Serializable] class StrokeRow { public string cube_id; public int side; public string player_id; public string color; public int radius; public Vector2[] points; }
    [Serializable] class StrokeRead { public int side; public string color; public int radius; public Vector2[] points; }
    [Serializable] class StrokeList { public StrokeRead[] items; }
    [Serializable] class FinishRead { public int effect; }
    [Serializable] class FinishList { public FinishRead[] items; }

    [Serializable]
    class PoseRow
    {
        public string cube_id; public string parent_id; public int effect; public bool has_pose;
        public float pos_x; public float pos_y; public float pos_z;
        public float rot_x; public float rot_y; public float rot_z; public float rot_w;
    }

    [Serializable]
    class FinishAllRow
    {
        public string cube_id; public string parent_id; public int effect; public bool has_pose;
        public float pos_x; public float pos_y; public float pos_z;
        public float rot_x; public float rot_y; public float rot_z; public float rot_w;
    }
    [Serializable] class FinishAllList { public FinishAllRow[] items; }

    // Saves a finished object's current pose (position and rotation). Upserts, so repeated saves update one row.
    public static IEnumerator SavePose(SupabaseConfig cfg, PaintableCube cube)
    {
        if (cfg == null || !cfg.IsSet) yield break;

        Vector3 p = cube.transform.position;
        Quaternion q = cube.transform.rotation;
        var row = new PoseRow
        {
            cube_id = cube.CubeId, parent_id = cube.ParentId ?? "", effect = cube.FinishEffectIndex, has_pose = true,
            pos_x = p.x, pos_y = p.y, pos_z = p.z,
            rot_x = q.x, rot_y = q.y, rot_z = q.z, rot_w = q.w
        };
        // Update this object's existing row (one row per object).
        string json = JsonUtility.ToJson(row);
        var upd = new SupabaseSideClaims.Resp();
        yield return SupabaseSideClaims.Patch(cfg, $"finished_objects?cube_id=eq.{cube.CubeId}", json, upd);
        if (upd.Code == 200 && upd.Body.Trim() != "[]") yield break; // updated

        // No row yet (first save of this object): insert it once.
        var ins = new SupabaseSideClaims.Resp();
        yield return SupabaseSideClaims.Post(cfg, "finished_objects", json, ins);
        if (ins.Code != 201 && ins.Code != 200 && ins.Code != 409) // 409: row already exists
            Debug.LogWarning("Pose save failed (HTTP " + ins.Code + "): " + ins.Body);
    }

    // On scene start: every finished object is placed at its saved pose, locked, and its paint is replayed.
    public static IEnumerator ApplyAllFinished(SupabaseConfig cfg)
    {
        if (cfg == null || !cfg.IsSet) yield break;
        var resp = new SupabaseSideClaims.Resp();
        yield return SupabaseSideClaims.Get(cfg, "finished_objects?select=cube_id,parent_id,effect,has_pose,pos_x,pos_y,pos_z,rot_x,rot_y,rot_z,rot_w", resp);
        if (resp.Code != 200)
        {
            Debug.LogWarning("Finished objects load failed (HTTP " + resp.Code + "): " + resp.Body);
            yield break;
        }

        var list = JsonUtility.FromJson<FinishAllList>("{\"items\":" + resp.Body + "}");
        if (list?.items == null) yield break;
        var cubes = UnityEngine.Object.FindObjectsByType<PaintableCube>(FindObjectsSortMode.None);
        foreach (var row in list.items)
        {
            PaintableCube match = null;
            foreach (var cube in cubes)
                if (cube.CubeId == row.cube_id && cube.gameObject.activeInHierarchy) { match = cube; break; }

            var pos = new Vector3(row.pos_x, row.pos_y, row.pos_z);
            var rot = new Quaternion(row.rot_x, row.rot_y, row.rot_z, row.rot_w);

            if (match != null)
            {
                // Pose first, so the flight starts from where the origami was left in the air.
                if (row.has_pose) match.transform.SetPositionAndRotation(pos, rot);
                match.Finish(row.effect, false); // restored: locks it and flies, without replaying the effect
                yield return Load(cfg, match); // replays the paint
                continue;
            }

            // A respawned origami that is not in the scene: rebuild it at its saved pose.
            if (string.IsNullOrEmpty(row.parent_id) || !row.has_pose) continue;
            PaintableCube source = null;
            foreach (var cube in cubes)
                if (cube.HasRespawnPrefab) { source = cube; break; }
            if (source == null) continue;

            var copy = PaintableCube.SpawnCopy(source, pos, rot, row.cube_id, row.parent_id, false);
            if (copy == null) continue;
            copy.Finish(row.effect, false);
            yield return Load(cfg, copy);
        }

        // Keep one blank base origami on its spot: if no unfinished base is in the scene, put a fresh one there.
        bool hasBlankBase = false;
        PaintableCube baseSource = null;
        foreach (var cube in cubes)
        {
            if (!string.IsNullOrEmpty(cube.ParentId)) continue;
            if (!cube.Finished) hasBlankBase = true;
            if (baseSource == null && cube.HasRespawnPrefab) baseSource = cube;
        }
        if (!hasBlankBase && baseSource != null)
            PaintableCube.SpawnCopy(baseSource, baseSource.StartPosition, baseSource.StartRotation,
                System.Guid.NewGuid().ToString("N"), "", false);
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

        // If the object was already finished, lock it (no-op if it already is).
        var fin = new SupabaseSideClaims.Resp();
        yield return SupabaseSideClaims.Get(cfg, $"finished_objects?cube_id=eq.{cube.CubeId}&select=effect", fin);
        if (fin.Code == 200)
        {
            var finList = JsonUtility.FromJson<FinishList>("{\"items\":" + fin.Body + "}");
            if (finList?.items != null && finList.items.Length > 0) cube.Finish(finList.items[0].effect, false);
        }
        cube.RemoteLoaded = true;
    }
}
