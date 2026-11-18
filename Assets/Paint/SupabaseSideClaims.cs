using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

// Side claims stored in the Supabase table side_claims (see the SQL in the project notes).
// Claim flow: check for an existing claim, read taken sides, insert a free one.
// The table's primary key (cube_id, side) rejects a second claim on the same side (HTTP 409), so we retry.
public static class SupabaseSideClaims
{
    const int MaxAttempts = 5;

    [Serializable] class ClaimRow { public string cube_id; public int side; public string player_id; }
    [Serializable] class SideRow { public int side; }
    [Serializable] class SideList { public SideRow[] items; }

    public class Resp { public long Code; public string Body = ""; }

    // Calls done(side) with this player's side, or done(-1) if none is available.
    public static IEnumerator Claim(SupabaseConfig cfg, PaintableCube cube, string playerId, Action<int> done)
    {
        if (cfg == null || !cfg.IsSet)
        {
            done(cube.ClaimSide(playerId)); // offline: in-memory claims only
            yield break;
        }

        string cubeId = cube.CubeId;
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            // 1. Already has a side on this cube?
            var mine = new Resp();
            yield return Get(cfg, $"side_claims?cube_id=eq.{cubeId}&player_id=eq.{playerId}&select=side", mine);
            if (mine.Code != 200) { Fail(mine, cube, playerId, done); yield break; }
            var mySides = ParseSides(mine.Body);
            if (mySides.Count > 0)
            {
                cube.RecordClaim(mySides[0], playerId);
                done(mySides[0]);
                yield break;
            }

            // 2. Which sides are taken?
            var taken = new Resp();
            yield return Get(cfg, $"side_claims?cube_id=eq.{cubeId}&select=side", taken);
            if (taken.Code != 200) { Fail(taken, cube, playerId, done); yield break; }
            var takenSides = ParseSides(taken.Body);

            var free = new System.Collections.Generic.List<int>();
            for (int s = 0; s < 6; s++)
                if (!takenSides.Contains(s)) free.Add(s);
            if (free.Count == 0) { done(-1); yield break; }

            // 3. Insert a free side. 409 means someone else got it first: try again.
            int pick = free[UnityEngine.Random.Range(0, free.Count)];
            var insert = new Resp();
            var row = new ClaimRow { cube_id = cubeId, side = pick, player_id = playerId };
            yield return Post(cfg, "side_claims", JsonUtility.ToJson(row), insert);
            if (insert.Code == 201 || insert.Code == 200)
            {
                cube.RecordClaim(pick, playerId);
                done(pick);
                yield break;
            }
            if (insert.Code != 409) { Fail(insert, cube, playerId, done); yield break; }
        }

        done(-1);
    }

    static void Fail(Resp r, PaintableCube cube, string playerId, Action<int> done)
    {
        // Network or auth problem: fall back to local claims so painting still works offline.
        Debug.LogWarning("Supabase claim failed (HTTP " + r.Code + "): " + r.Body + ". Using local claim.");
        done(cube.ClaimSide(playerId));
    }

    static System.Collections.Generic.List<int> ParseSides(string json)
    {
        var result = new System.Collections.Generic.List<int>();
        if (string.IsNullOrEmpty(json) || json == "[]") return result;
        var list = JsonUtility.FromJson<SideList>("{\"items\":" + json + "}");
        if (list?.items != null)
            foreach (var r in list.items) result.Add(r.side);
        return result;
    }

    public static IEnumerator Get(SupabaseConfig cfg, string path, Resp resp)
    {
        using (var req = UnityWebRequest.Get(cfg.RestUrl + path))
        {
            Headers(req, cfg);
            yield return req.SendWebRequest();
            Fill(req, resp);
        }
    }

    public static IEnumerator Post(SupabaseConfig cfg, string table, string json, Resp resp, string prefer = "return=minimal")
    {
        using (var req = new UnityWebRequest(cfg.RestUrl + table, "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            Headers(req, cfg);
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Prefer", prefer);
            yield return req.SendWebRequest();
            Fill(req, resp);
        }
    }

    // Updates the rows matched by pathWithQuery (e.g. "finished_objects?cube_id=eq.X"). resp.Body is "[]" if none matched.
    public static IEnumerator Patch(SupabaseConfig cfg, string pathWithQuery, string json, Resp resp)
    {
        using (var req = new UnityWebRequest(cfg.RestUrl + pathWithQuery, "PATCH"))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            Headers(req, cfg);
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Prefer", "return=representation");
            yield return req.SendWebRequest();
            Fill(req, resp);
        }
    }

    static void Headers(UnityWebRequest req, SupabaseConfig cfg)
    {
        req.SetRequestHeader("apikey", cfg.anonKey);
        req.SetRequestHeader("Authorization", "Bearer " + cfg.anonKey);
    }

    static void Fill(UnityWebRequest req, Resp resp)
    {
        resp.Code = req.responseCode;
        resp.Body = req.downloadHandler != null ? req.downloadHandler.text : "";
    }
}
