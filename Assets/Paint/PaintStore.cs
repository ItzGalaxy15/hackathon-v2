using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SQLite;
using UnityEngine;

// Local paint storage in one SQLite file on this PC (Application.persistentDataPath/paint.db).
// Holds the side claims, the stroke log, and the finished origami with their pose.
public static class PaintStore
{
    [Table("claims_v3")] // claims per region, with a Done flag
    class ClaimRow
    {
        [PrimaryKey, AutoIncrement] public int Id { get; set; }
        public string CubeId { get; set; }
        public int Side { get; set; } // the region
        public string PlayerId { get; set; }
        public bool Done { get; set; }
    }

    [Table("strokes_v2")] // new table: the paint layout changed, old rows do not match
    class StrokeRow
    {
        [PrimaryKey, AutoIncrement] public int Id { get; set; }
        public string CubeId { get; set; }
        public int Side { get; set; }
        public string PlayerId { get; set; }
        public string Color { get; set; }
        public int Radius { get; set; }
        public string PointsJson { get; set; }
        public string TrisJson { get; set; }
    }

    [Table("modes")]
    class ModeRow
    {
        [PrimaryKey] public string CubeId { get; set; }
        public bool OneSide { get; set; }
    }

    [Table("finished")]
    class FinishedRow
    {
        [PrimaryKey] public string CubeId { get; set; }
        public string ParentId { get; set; }
        public int Effect { get; set; }
        public bool HasPose { get; set; }
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float RotX { get; set; }
        public float RotY { get; set; }
        public float RotZ { get; set; }
        public float RotW { get; set; }
    }

    [Serializable] class PointList { public Vector2[] items; }
    [Serializable] class IntList { public int[] items; }

    static SQLiteConnection _db;
    static SQLiteConnection Db
    {
        get
        {
            if (_db == null)
            {
                _db = new SQLiteConnection(System.IO.Path.Combine(Application.persistentDataPath, "paint.db"));
                _db.CreateTable<ClaimRow>();
                _db.CreateTable<StrokeRow>();
                _db.CreateTable<FinishedRow>();
                _db.CreateTable<ModeRow>();
            }
            return _db;
        }
    }

    // The player claims one region of this object. Returns the region, or -1 if it is taken
    // by someone else or the player already has a different region here.
    public static IEnumerator ClaimRegion(PaintableCube cube, string playerId, int region, Action<int> done)
    {
        string cubeId = cube.CubeId;
        var open = Db.Table<ClaimRow>().FirstOrDefault(r => r.CubeId == cubeId && r.PlayerId == playerId && !r.Done);
        if (open != null)
        {
            done(open.Side == region ? region : -1); // finish the open region first
            yield break;
        }

        bool taken = Db.Table<ClaimRow>().Any(r => r.CubeId == cubeId && r.Side == region);
        if (taken)
        {
            done(-1);
            yield break;
        }

        Db.Insert(new ClaimRow { CubeId = cubeId, Side = region, PlayerId = playerId, Done = false });
        done(region);
    }

    // The region this player is drawing now (claimed and not finished), or -1.
    public static int MyRegion(PaintableCube cube, string playerId)
    {
        string cubeId = cube.CubeId;
        var open = Db.Table<ClaimRow>().FirstOrDefault(r => r.CubeId == cubeId && r.PlayerId == playerId && !r.Done);
        return open != null ? open.Side : -1;
    }

    // The player finished their region: it stays taken.
    public static void MarkRegionDone(PaintableCube cube, string playerId, int region)
    {
        string cubeId = cube.CubeId;
        var row = Db.Table<ClaimRow>().FirstOrDefault(r => r.CubeId == cubeId && r.PlayerId == playerId && r.Side == region);
        if (row == null) return;
        row.Done = true;
        Db.Update(row);
    }

    // How many regions of this object are finished.
    public static int DoneCount(PaintableCube cube)
    {
        string cubeId = cube.CubeId;
        return Db.Table<ClaimRow>().Count(r => r.CubeId == cubeId && r.Done);
    }

    // Who owns a region of this object (null if it is free).
    public static string RegionOwner(PaintableCube cube, int region)
    {
        string cubeId = cube.CubeId;
        return Db.Table<ClaimRow>().FirstOrDefault(r => r.CubeId == cubeId && r.Side == region)?.PlayerId;
    }

    // The mode of an object, set by the first person who interacts with it. False if not chosen yet.
    public static bool HasMode(PaintableCube cube, out bool oneSide)
    {
        var row = Db.Table<ModeRow>().FirstOrDefault(r => r.CubeId == cube.CubeId);
        oneSide = row != null && row.OneSide;
        return row != null;
    }

    public static void SetMode(PaintableCube cube, bool oneSide)
    {
        Db.InsertOrReplace(new ModeRow { CubeId = cube.CubeId, OneSide = oneSide });
    }

    // Adds one finished stroke to the log.
    public static IEnumerator Save(PaintableCube cube, int side, string playerId, Color color, int radius, Vector2[] points, int[] tris)
    {
        Db.Insert(new StrokeRow
        {
            CubeId = cube.CubeId, Side = side, PlayerId = playerId,
            Color = ColorUtility.ToHtmlStringRGB(color), Radius = radius,
            PointsJson = JsonUtility.ToJson(new PointList { items = points }),
            TrisJson = JsonUtility.ToJson(new IntList { items = tris })
        });
        yield break;
    }

    // Replays every stroke of an object (in order). If the object is finished, it is locked too.
    public static IEnumerator Load(PaintableCube cube)
    {
        string cubeId = cube.CubeId;
        foreach (var s in Db.Table<StrokeRow>().Where(r => r.CubeId == cubeId).OrderBy(r => r.Id).ToList())
        {
            if (ColorUtility.TryParseHtmlString("#" + s.Color, out Color c))
                cube.ReplayStroke(JsonUtility.FromJson<PointList>(s.PointsJson).items,
                    string.IsNullOrEmpty(s.TrisJson) ? null : JsonUtility.FromJson<IntList>(s.TrisJson).items, c, s.Radius);
        }

        var fin = Db.Table<FinishedRow>().FirstOrDefault(r => r.CubeId == cubeId);
        if (fin != null) cube.Finish(fin.Effect, false);
        cube.RemoteLoaded = true;
        yield break;
    }

    // Saves a finished object's current pose. One row per object (replaced on each save).
    public static IEnumerator SavePose(PaintableCube cube)
    {
        Vector3 p = cube.transform.position;
        Quaternion q = cube.transform.rotation;
        Db.InsertOrReplace(new FinishedRow
        {
            CubeId = cube.CubeId, ParentId = cube.ParentId ?? "", Effect = cube.FinishEffectIndex, HasPose = true,
            PosX = p.x, PosY = p.y, PosZ = p.z,
            RotX = q.x, RotY = q.y, RotZ = q.z, RotW = q.w
        });
        yield break;
    }

    // On start: finished origami are placed at their saved pose, locked, and their paint is replayed.
    // Respawned origami that are not in the scene are rebuilt. A blank base origami is kept on its spot.
    public static IEnumerator ApplyAllFinished()
    {
        var cubes = UnityEngine.Object.FindObjectsByType<PaintableCube>(FindObjectsSortMode.None);
        foreach (var row in Db.Table<FinishedRow>().ToList())
        {
            PaintableCube match = cubes.FirstOrDefault(c => c.CubeId == row.CubeId && c.gameObject.activeInHierarchy);
            var pos = new Vector3(row.PosX, row.PosY, row.PosZ);
            var rot = new Quaternion(row.RotX, row.RotY, row.RotZ, row.RotW);

            if (match != null)
            {
                // Pose first, so the flight starts from where the origami was left in the air.
                if (row.HasPose) match.transform.SetPositionAndRotation(pos, rot);
                match.Finish(row.Effect, false); // restored: locks it and flies, without replaying the effect
                yield return Load(match);
                continue;
            }

            // A respawned origami that is not in the scene: rebuild it at its saved pose.
            if (string.IsNullOrEmpty(row.ParentId) || !row.HasPose) continue;
            PaintableCube source = cubes.FirstOrDefault(c => c.HasRespawnPrefab);
            if (source == null) continue;

            var copy = PaintableCube.SpawnCopy(source, pos, rot, row.CubeId, row.ParentId, false);
            if (copy == null) continue;
            copy.Finish(row.Effect, false);
            yield return Load(copy);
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
}
