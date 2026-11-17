using UnityEngine;

// Zoekt bereikbare kubussen en controleert de gekozen zijde.
internal sealed class TextureDrawerTargeting
{
    readonly Transform playerRoot;
    Collider[] nearbyColliders = new Collider[32];

    internal TextureDrawerTargeting(Transform playerRoot)
    {
        this.playerRoot = playerRoot;
    }

    // Vindt de dichtstbijzijnde kubus of het dichtstbijzijnde paintable mesh.
    internal void FindNearbyTarget(Vector3 playerPosition, float interactionDistance,
        out BoxCollider closestCube, out PaintableCube closestPaintable)
    {
        int colliderCount;
        do
        {
            colliderCount = Physics.OverlapSphereNonAlloc(playerPosition, interactionDistance, nearbyColliders);
            if (colliderCount < nearbyColliders.Length)
            {
                break;
            }

            System.Array.Resize(ref nearbyColliders, nearbyColliders.Length * 2);
        }
        while (true);

        float closestDistance = float.MaxValue;
        closestCube = null;
        closestPaintable = null;

        for (int i = 0; i < colliderCount; i++)
        {
            Collider candidate = nearbyColliders[i];
            if (candidate == null || candidate.transform == playerRoot || candidate.transform.IsChildOf(playerRoot))
            {
                continue;
            }

            PaintableCube paintable = candidate.GetComponentInParent<PaintableCube>();
            BoxCollider box = candidate as BoxCollider;
            if (paintable != null)
            {
                if (!paintable.CanPaint)
                {
                    continue;
                }
                box = null;
            }
            else if (box == null)
            {
                continue;
            }

            float distance = Vector3.Distance(playerPosition, candidate.ClosestPoint(playerPosition));
            if (distance < closestDistance)
            {
                closestDistance = distance;
                closestCube = box;
                closestPaintable = paintable;
            }
        }
    }

    // Meet de kortste afstand tot het gekozen object.
    internal float DistanceToTarget(BoxCollider cube, PaintableCube paintable, Vector3 playerPosition)
    {
        if (paintable != null)
        {
            return paintable.DistanceTo(playerPosition);
        }
        return cube == null ? float.MaxValue : Vector3.Distance(playerPosition, cube.ClosestPoint(playerPosition));
    }

    // Raakt alleen de gekozen zijde van de geselecteerde kubus of het mesh.
    internal bool TryGetPaintTarget(Ray ray, float maxDistance, BoxCollider selectedCube,
        PaintableCube selectedPaintable, int selectedFace, out RaycastHit closestHit)
    {
        closestHit = default;
        if (selectedPaintable != null)
        {
            if (!selectedPaintable.TryRaycast(ray, maxDistance, out closestHit))
            {
                return false;
            }

            int hitFace = PaintableSideToMenuFace(
                selectedPaintable.SideOf(closestHit.collider, closestHit.triangleIndex));
            return hitFace == selectedFace;
        }

        if (selectedCube == null || !selectedCube.Raycast(ray, out closestHit, maxDistance))
        {
            return false;
        }

        return IsSelectedFace(selectedCube, selectedFace, closestHit.normal);
    }

    // Zet de menuzijde om naar de volgorde van PaintableCube.
    internal static int MenuFaceToPaintableSide(int face)
    {
        switch (face)
        {
            case 0: return 4;
            case 1: return 5;
            case 2: return 1;
            case 3: return 0;
            case 4: return 2;
            default: return 3;
        }
    }

    static int PaintableSideToMenuFace(int side)
    {
        switch (side)
        {
            case 4: return 0;
            case 5: return 1;
            case 1: return 2;
            case 0: return 3;
            case 2: return 4;
            default: return 5;
        }
    }

    static bool IsSelectedFace(BoxCollider selectedCube, int selectedFace, Vector3 worldNormal)
    {
        Vector3 localNormal = selectedCube.transform.localToWorldMatrix.transpose
            .MultiplyVector(worldNormal).normalized;
        return Vector3.Dot(localNormal, GetFaceNormal(selectedFace)) > 0.9f;
    }

    // Koppelt het menu-indexnummer aan een lokale richting.
    internal static Vector3 GetFaceNormal(int face)
    {
        switch (face)
        {
            case 0: return Vector3.forward;
            case 1: return Vector3.back;
            case 2: return Vector3.left;
            case 3: return Vector3.right;
            case 4: return Vector3.up;
            default: return Vector3.down;
        }
    }
}
