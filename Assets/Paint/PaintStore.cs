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
    [Table("claims")]
    class ClaimRow
    {
        [PrimaryKey, AutoIncrement] public int Id { get; set; }
        public string CubeId { get; set; }
        public int Side { get; set; }
        public string PlayerId { get; set; }
    }

    [Table("strokes")]
    class StrokeRow
    {
        [PrimaryKey, AutoIncrement] public int Id { get; set; }
        public string CubeId { get; set; }
        public int Side { get; set; }
        public string PlayerId { get; set; }
        public string Color { get; set; }
        public int Radius { get; set; }
        public string PointsJson { get; set; }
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
            }
            return _db;
        }
    }

    // One side per player per object. Returns the player's side, a random free side, or -1 if none is left.
    public static IEnumerator Claim(PaintableCube cube, string playerId, Action<int> done)
    {
        done(ClaimSide(cube, playerId));
        yield break;
    }

    static int ClaimSide(PaintableCube cube, string playerId)
    {
        string cubeId = cube.CubeId;
        var mine = Db.Table<ClaimRow>().FirstOrDefault(r => r.CubeId == cubeId && r.PlayerId == playerId);
        if (mine != null)
        {
            cube.RecordClaim(mine.Side, playerId);
            return mine.Side;
        }

        var taken = new HashSet<int>(Db.Table<ClaimRow>().Where(r => r.CubeId == cubeId).Select(r => r.Side));
        var free = new List<int>();
        for (int s = 0; s < 6; s++)
            if (!taken.Contains(s)) free.Add(s);
        if (free.Count == 0) return -1;

        int pick = free[UnityEngine.Random.Range(0, free.Count)];
        Db.Insert(new ClaimRow { CubeId = cubeId, Side = pick, PlayerId = playerId });
        cube.RecordClaim(pick, playerId);
        return pick;
    }

    // Adds one finished stroke to the log.
    public static IEnumerator Save(PaintableCube cube, int side, string playerId, Color color, int radius, Vector2[] points)
    {
        Db.Insert(new StrokeRow
        {
            CubeId = cube.CubeId, Side = side, PlayerId = playerId,
            Color = ColorUtility.ToHtmlStringRGB(color), Radius = radius,
            PointsJson = JsonUtility.ToJson(new PointList { items = points })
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
                cube.ReplayStroke(JsonUtility.FromJson<PointList>(s.PointsJson).items, c, s.Radius);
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
