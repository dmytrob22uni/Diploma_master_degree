using System;
using UnityEngine;

namespace Coursework_Master_Degree.Items.Binding
{
    /// <summary>
    /// Shared targeting math for aimed bind modes. Domain targeting scripts
    /// still decide which objects are candidates and which colliders to ignore.
    /// </summary>
    public static class BindTargetingUtility
    {
        public static Ray GetCenterScreenRay(Camera camera)
        {
            return camera != null
                ? camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0.0f))
                : new Ray(Vector3.zero, Vector3.forward);
        }

        public static bool TryGetSphereEntry(
            Vector3 origin,
            Vector3 direction,
            Vector3 center,
            float radius,
            out float entry)
        {
            Vector3 toCenter = center - origin;
            float projected = Vector3.Dot(toCenter, direction);
            float sqrDistance =
                toCenter.sqrMagnitude - projected * projected;
            float sqrRadius = radius * radius;

            if (sqrDistance > sqrRadius)
            {
                entry = 0.0f;
                return false;
            }

            float halfChord = Mathf.Sqrt(
                Mathf.Max(0.0f, sqrRadius - sqrDistance));

            entry = projected - halfChord;

            if (entry < 0.0f)
            {
                entry = projected + halfChord;
            }

            return entry >= 0.0f;
        }

        public static bool TryGetBoundsEntry(
            Ray ray,
            Bounds bounds,
            out float entry)
        {
            if (bounds.IntersectRay(ray, out entry))
            {
                return entry >= 0.0f;
            }

            entry = 0.0f;
            return false;
        }

        public static bool IsOccluded(
            Ray ray,
            float distance,
            LayerMask raycastMask,
            RaycastHit[] hits,
            Func<Collider, bool> isIgnoredCollider)
        {
            if (distance <= 0.001f || hits == null)
            {
                return false;
            }

            int hitCount = Physics.RaycastNonAlloc(
                ray,
                hits,
                distance,
                raycastMask,
                QueryTriggerInteraction.Ignore);

            for (int index = 0; index < hitCount; index++)
            {
                Collider hitCollider = hits[index].collider;

                if (hitCollider == null ||
                    (isIgnoredCollider != null &&
                     isIgnoredCollider(hitCollider)))
                {
                    continue;
                }

                return true;
            }

            return false;
        }
    }
}
