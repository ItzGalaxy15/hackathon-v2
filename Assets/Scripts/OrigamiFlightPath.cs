using System;
using UnityEngine;

// Laat het origami opstijgen en willekeurige punten binnen de vluchtzone volgen.
public class OrigamiFlightPath : MonoBehaviour
{
    const string flightBoundaryName = "FLy_Collision";
    const string flyingClipName = "Armature|Flying"; // clip from the Zubi origami bird model

    [SerializeField] Collider flightBoundary;
    [SerializeField, Min(0.1f)] float flightSpeed = 7f;
    [SerializeField, Min(1f)] float turnSpeed = 180f;
    [SerializeField, Min(0f)] float takeoffHeight = 3f;
    [SerializeField, Min(0f)] float flightAltitude = 6f;

    Bounds flightBounds;
    Vector3 destination;
    bool isFlying;

    void Update()
    {
        if (!isFlying)
        {
            return;
        }

        if (flightBoundary == null || !flightBoundary.enabled ||
            !flightBoundary.gameObject.activeInHierarchy)
        {
            isFlying = false;
            Debug.LogError("OrigamiFlightPath stopped because its flight boundary is unavailable.", this);
            return;
        }

        MoveTowardsDestination();
        if (Vector3.Distance(transform.position, destination) > 0.15f)
        {
            return;
        }

        if (!TryChooseDestination(out destination))
        {
            isFlying = false;
            Debug.LogError("OrigamiFlightPath could not find a point inside FLy_Collision.", flightBoundary);
        }
    }

    // Loops the bird's Flying clip while it flies (only if the model has one).
    void PlayFlyingAnimation()
    {
        var animator = GetComponentInChildren<Animator>(true);
        if (animator != null) animator.enabled = true; // Animator was off while painting

        var anim = GetComponentInChildren<Animation>();
        if (anim == null || anim.GetClip(flyingClipName) == null) return;
        anim.wrapMode = WrapMode.Loop;
        anim.Play(flyingClipName);
    }

    // Copies the flight settings to another origami (used when a new origami respawns).
    public void CopySettingsTo(OrigamiFlightPath other)
    {
        other.flightBoundary = flightBoundary;
        other.flightSpeed = flightSpeed;
        other.turnSpeed = turnSpeed;
        other.takeoffHeight = takeoffHeight;
        other.flightAltitude = flightAltitude;
    }

    public bool StartFlight()
    {
        if (isFlying)
        {
            return true;
        }

        if (!TryResolveFlightBoundary())
        {
            Debug.LogError("OrigamiFlightPath could not find an active collider named FLy_Collision.", this);
            return false;
        }

        if (!TryGetFlightBounds(out flightBounds))
        {
            Debug.LogError("FLy_Collision is too small to contain the origami.", flightBoundary);
            return false;
        }

        if (!IsInsideFlightBounds(transform.position))
        {
            Vector3 closestPoint = flightBounds.ClosestPoint(transform.position);
            if (!IsInsideFlightBounds(closestPoint))
            {
                Debug.LogError("OrigamiFlightPath could not place the origami inside FLy_Collision.", flightBoundary);
                return false;
            }

            transform.position = closestPoint;
        }

        Vector3 takeoffDestination = transform.position + Vector3.up * takeoffHeight;
        if (takeoffHeight > 0f && IsInsideFlightBounds(takeoffDestination))
        {
            destination = takeoffDestination;
        }
        else if (!TryChooseDestination(out destination))
        {
            Debug.LogError("OrigamiFlightPath could not find a point inside FLy_Collision.", flightBoundary);
            return false;
        }

        isFlying = true;
        PlayFlyingAnimation();
        return true;
    }

    void MoveTowardsDestination()
    {
        Vector3 direction = destination - transform.position;
        if (direction.sqrMagnitude > 0.001f)
        {
            Quaternion targetRotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation,
                targetRotation,
                turnSpeed * Time.deltaTime);
        }

        Vector3 nextPosition = Vector3.MoveTowards(
            transform.position,
            destination,
            flightSpeed * Time.deltaTime);
        if (!IsInsideFlightBounds(nextPosition))
        {
            nextPosition = flightBounds.ClosestPoint(nextPosition);
            if (!IsInsideFlightBounds(nextPosition))
            {
                isFlying = false;
                Debug.LogError("OrigamiFlightPath could not keep the origami inside FLy_Collision.", flightBoundary);
                return;
            }

            transform.position = nextPosition;
            if (!TryChooseDestination(out destination))
            {
                isFlying = false;
                Debug.LogError("OrigamiFlightPath could not find a point inside FLy_Collision.", flightBoundary);
            }
            return;
        }

        transform.position = nextPosition;
    }

    bool TryChooseDestination(out Vector3 point)
    {
        Bounds bounds = flightBounds;
        for (int attempt = 0; attempt < 128; attempt++)
        {
            float x = UnityEngine.Random.Range(bounds.min.x, bounds.max.x);
            float z = UnityEngine.Random.Range(bounds.min.z, bounds.max.z);
            float y = Mathf.Clamp(GetSurfaceHeight(x, z) + flightAltitude, bounds.min.y, bounds.max.y);
            Vector3 candidate = new Vector3(x, y, z);
            if (IsInsideFlightBounds(candidate))
            {
                point = candidate;
                return true;
            }
        }

        point = default;
        return false;
    }

    float GetSurfaceHeight(float x, float z)
    {
        float rayOriginY = flightBounds.max.y + 100f;
        float rayDistance = rayOriginY - flightBounds.min.y + 100f;
        RaycastHit[] hits = Physics.RaycastAll(
            new Vector3(x, rayOriginY, z),
            Vector3.down,
            rayDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        float surfaceHeight = flightBounds.min.y;
        for (int i = 0; i < hits.Length; i++)
        {
            Transform hitTransform = hits[i].collider.transform;
            if (hitTransform == transform || hitTransform.IsChildOf(transform))
            {
                continue;
            }

            if (hits[i].distance < nearestDistance)
            {
                nearestDistance = hits[i].distance;
                surfaceHeight = hits[i].point.y;
            }
        }

        return surfaceHeight;
    }

    bool IsInsideFlightBounds(Vector3 point)
    {
        return flightBounds.Contains(point);
    }

    bool TryGetFlightBounds(out Bounds bounds)
    {
        Bounds boundaryBounds = flightBoundary.bounds;
        float objectRadius = 0f;
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (!renderers[i].enabled || !renderers[i].gameObject.activeInHierarchy)
            {
                continue;
            }

            // Size of the mesh itself. Measuring from the pivot would count a far-away pivot as size.
            Bounds rendererBounds = renderers[i].bounds;
            float radius = rendererBounds.extents.magnitude;
            objectRadius = Mathf.Max(objectRadius, radius);
        }

        Vector3 innerSize = boundaryBounds.size - Vector3.one * (objectRadius * 2f);
        if (innerSize.x <= 0f || innerSize.y <= 0f || innerSize.z <= 0f)
        {
            Debug.LogError("Flight check: FLy_Collision world size " + boundaryBounds.size +
                ", origami radius " + objectRadius + " (renderers " + renderers.Length + ").", this);
            bounds = default;
            return false;
        }

        bounds = new Bounds(boundaryBounds.center, innerSize);
        return true;
    }

    bool TryResolveFlightBoundary()
    {
        if (flightBoundary != null && flightBoundary.enabled &&
            flightBoundary.gameObject.activeInHierarchy)
        {
            return true;
        }

        Transform[] sceneTransforms = FindObjectsByType<Transform>(FindObjectsSortMode.None);
        for (int i = 0; i < sceneTransforms.Length; i++)
        {
            if (!string.Equals(sceneTransforms[i].name, flightBoundaryName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Collider[] colliders = sceneTransforms[i].GetComponentsInChildren<Collider>(true);
            for (int colliderIndex = 0; colliderIndex < colliders.Length; colliderIndex++)
            {
                if (colliders[colliderIndex].enabled && colliders[colliderIndex].gameObject.activeInHierarchy)
                {
                    flightBoundary = colliders[colliderIndex];
                    return true;
                }
            }
        }

        return false;
    }
}
