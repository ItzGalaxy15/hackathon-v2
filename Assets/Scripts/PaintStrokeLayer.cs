using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Bouwt en wist verf als een meshlaag op één kubuszijde.
internal sealed class PaintStrokeLayer
{
    readonly Transform target;
    readonly BoxCollider faceCollider;
    readonly int face;
    readonly GameObject layerObject;
    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Vector3> normals = new List<Vector3>();
    readonly List<int> triangles = new List<int>();
    readonly List<PaintStamp> stamps = new List<PaintStamp>();
    readonly Mesh mesh;
    readonly Material material;
    readonly float layerOffset;

    internal bool IsEmpty => stamps.Count == 0;

    internal PaintStrokeLayer(Transform target, Color color, Material baseMaterial, float layerOffset,
        BoxCollider faceCollider, int face)
    {
        this.target = target;
        this.layerOffset = layerOffset;
        this.faceCollider = faceCollider;
        this.face = face;

        layerObject = new GameObject("Paint Layer");
        layerObject.transform.SetParent(target, false);

        mesh = new Mesh
        {
            name = "Runtime Paint",
            indexFormat = IndexFormat.UInt32
        };
        mesh.MarkDynamic();

        MeshFilter meshFilter = layerObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = mesh;
        material = new Material(baseMaterial)
        {
            color = color
        };

        MeshRenderer meshRenderer = layerObject.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = material;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
    }

    // Voegt één ronde verfafdruk toe.
    internal void AddStamp(Vector3 point, Vector3 normal, float radius, int brushSegments, float surfaceOffset)
    {
        PaintStamp stamp = new PaintStamp(point, normal, radius, brushSegments, surfaceOffset);
        stamps.Add(stamp);
        AppendStampGeometry(stamp);
        UpdateMesh();
    }

    // Verwijdert verfafdrukken binnen het bereik van de gum.
    internal void Erase(Vector3 point, float radius, int selectedFace)
    {
        if (selectedFace != face)
        {
            return;
        }

        bool removedStamp = false;
        for (int i = stamps.Count - 1; i >= 0; i--)
        {
            PaintStamp stamp = stamps[i];
            if (Vector3.Distance(stamp.point, point) <= radius + stamp.radius)
            {
                stamps.RemoveAt(i);
                removedStamp = true;
            }
        }

        if (!removedStamp)
        {
            return;
        }

        vertices.Clear();
        normals.Clear();
        triangles.Clear();
        foreach (PaintStamp stamp in stamps)
        {
            AppendStampGeometry(stamp);
        }
        UpdateMesh(true);
    }

    // Maakt de vertices en driehoeken voor één verfafdruk.
    void AppendStampGeometry(PaintStamp stamp)
    {
        int segments = Mathf.Clamp(stamp.brushSegments, 6, 32);
        Vector3 center = stamp.point + stamp.normal * (stamp.surfaceOffset + layerOffset);
        Vector3 tangent = Vector3.Cross(stamp.normal, Vector3.up);
        if (tangent.sqrMagnitude < 0.001f)
        {
            tangent = Vector3.Cross(stamp.normal, Vector3.right);
        }
        tangent.Normalize();
        Vector3 bitangent = Vector3.Cross(stamp.normal, tangent).normalized;
        Vector3 localNormal = target.localToWorldMatrix.transpose.MultiplyVector(stamp.normal).normalized;

        int firstVertex = vertices.Count;
        vertices.Add(ClampToFace(target.InverseTransformPoint(center), faceCollider, face));
        normals.Add(localNormal);

        for (int i = 0; i < segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            Vector3 offset = (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)) * stamp.radius;
            vertices.Add(ClampToFace(target.InverseTransformPoint(center + offset), faceCollider, face));
            normals.Add(localNormal);
        }

        for (int i = 0; i < segments; i++)
        {
            int current = firstVertex + 1 + i;
            int next = firstVertex + 1 + (i + 1) % segments;
            triangles.Add(firstVertex);
            triangles.Add(current);
            triangles.Add(next);
        }
    }

    // Zet de opgebouwde vertices om naar een zichtbare mesh.
    void UpdateMesh(bool clearFirst = false)
    {
        if (clearFirst || vertices.Count == 0)
        {
            mesh.Clear();
        }
        if (vertices.Count == 0)
        {
            return;
        }

        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
    }

    // Houdt alle verfvertices binnen de gekozen zijde.
    static Vector3 ClampToFace(Vector3 point, BoxCollider collider, int face)
    {
        Vector3 min = collider.center - collider.size * 0.5f;
        Vector3 max = collider.center + collider.size * 0.5f;
        switch (face)
        {
            case 0:
            case 1:
                point.x = Mathf.Clamp(point.x, min.x, max.x);
                point.y = Mathf.Clamp(point.y, min.y, max.y);
                break;
            case 2:
            case 3:
                point.y = Mathf.Clamp(point.y, min.y, max.y);
                point.z = Mathf.Clamp(point.z, min.z, max.z);
                break;
            case 4:
            case 5:
                point.x = Mathf.Clamp(point.x, min.x, max.x);
                point.z = Mathf.Clamp(point.z, min.z, max.z);
                break;
        }

        return point;
    }

    internal void Dispose()
    {
        Object.Destroy(layerObject);
        Object.Destroy(material);
        Object.Destroy(mesh);
    }

    readonly struct PaintStamp
    {
        internal readonly Vector3 point;
        internal readonly Vector3 normal;
        internal readonly float radius;
        internal readonly int brushSegments;
        internal readonly float surfaceOffset;

        internal PaintStamp(Vector3 point, Vector3 normal, float radius, int brushSegments, float surfaceOffset)
        {
            this.point = point;
            this.normal = normal;
            this.radius = radius;
            this.brushSegments = brushSegments;
            this.surfaceOffset = surfaceOffset;
        }
    }
}
