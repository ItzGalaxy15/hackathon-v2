using UnityEngine;

// Keeps the Player camera out of the ground and walls. Put on the camera pivot (the parent of the camera).
// Casts from the pivot toward the camera; if something blocks it, the camera moves in front of that point.
[DefaultExecutionOrder(1000)]
public class CameraCollision : MonoBehaviour
{
    [SerializeField] Transform cam;                       // the PlayerCamera
    [SerializeField] float radius = 0.3f;                 // size of the camera "body"
    [SerializeField] float margin = 0.1f;                 // stay this far from the surface
    [SerializeField] LayerMask blockingLayers = ~0;       // what the camera can not pass through

    Vector3 _localPos;

    void Awake()
    {
        if (cam != null) _localPos = cam.localPosition;
    }

    void LateUpdate()
    {
        if (cam == null) return;

        // Start from the normal offset every frame, then pull in if something blocks the view.
        cam.localPosition = _localPos;

        Vector3 from = transform.position;
        Vector3 offset = cam.position - from;
        float dist = offset.magnitude;
        if (dist < 0.001f) return;
        Vector3 dir = offset / dist;

        bool hit = false;
        RaycastHit best = default;
        foreach (var h in Physics.SphereCastAll(from, radius, dir, dist + radius, blockingLayers, QueryTriggerInteraction.Ignore))
        {
            if (h.collider.transform.IsChildOf(transform.root)) continue; // ignore the Player itself
            if (!hit || h.distance < best.distance)
            {
                best = h;
                hit = true;
            }
        }

        if (hit)
            cam.position = from + dir * Mathf.Max(0f, best.distance - margin);
    }
}
