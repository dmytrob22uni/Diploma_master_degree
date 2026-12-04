using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    /// <summary>
    /// Finds the office window surface and stages a printed object just inside
    /// it. The player then inspects the object against the city instead of in
    /// the middle of the room. The playable office prefab owns the only
    /// authored window surface in the project.
    /// </summary>
    internal static class PostProcessWindowStaging
    {
        private const string GlazingObjectName = "office_glazing";
        private const string FrameObjectName = "office_window_frames";
        private const float EdgeMarginMeters = 0.75f;
        private const float ProbeStepMeters = 0.35f;
        private const float ProbeHeightFraction = 0.62f;

        public static bool TryStage(
            PrintedObjectDataHolder target,
            Vector3 viewSource,
            float insetMeters,
            float heightMeters,
            out Vector3 viewPosition,
            out Plane windowPlane)
        {
            viewPosition = default;
            windowPlane = default;

            if (target == null)
            {
                return false;
            }

            Collider window = FindWindowCollider();

            if (window == null)
            {
                return false;
            }

            Bounds windowBounds = window.bounds;

            if (windowBounds.size.sqrMagnitude <= 0.0000001f)
            {
                return false;
            }

            Vector3 toView = viewSource - windowBounds.center;
            toView.y = 0.0f;
            Vector3 inward = GetWindowInwardDirection(
                windowBounds,
                toView);

            Vector3 along = Vector3.Cross(Vector3.up, inward);

            if (along.sqrMagnitude <= 0.0001f)
            {
                along = Vector3.right;
            }

            along.Normalize();

            float halfLength = Mathf.Abs(
                Vector3.Dot(along, windowBounds.extents));
            float margin = Mathf.Min(EdgeMarginMeters, halfLength * 0.5f);
            float minCoordinate = -halfLength + margin;
            float maxCoordinate = halfLength - margin;

            if (maxCoordinate < minCoordinate)
            {
                return false;
            }

            float sourceCoordinate = Mathf.Clamp(
                Vector3.Dot(viewSource - windowBounds.center, along),
                minCoordinate,
                maxCoordinate);
            float probeHeight = Mathf.Lerp(
                windowBounds.min.y,
                windowBounds.max.y,
                ProbeHeightFraction);
            Collider blocker = FindCollider(FrameObjectName);
            Bounds objectBounds = PostProcessBoundsUtility.CalculateWorldBounds(
                target.gameObject,
                0.05f);
            float objectHalfLength = Mathf.Abs(
                Vector3.Dot(along, objectBounds.extents));
            float frameClearance = Mathf.Max(
                0.05f,
                objectHalfLength + 0.03f);

            if (!TryFindWindowPoint(
                    window,
                    blocker,
                    windowBounds.center,
                    inward,
                    along,
                    probeHeight,
                    sourceCoordinate,
                    minCoordinate,
                    maxCoordinate,
                    frameClearance,
                    out Vector3 windowPoint))
            {
                return false;
            }

            Vector3 desiredCenter = windowPoint +
                inward * Mathf.Max(0.0f, insetMeters);
            desiredCenter.y = heightMeters;

            target.transform.position += desiredCenter - objectBounds.center;

            Bounds stagedBounds = PostProcessBoundsUtility.CalculateWorldBounds(
                target.gameObject,
                0.05f);
            float viewDistance = Mathf.Max(
                1.0f,
                stagedBounds.extents.magnitude * 2.0f);

            viewPosition = stagedBounds.center +
                inward * viewDistance +
                Vector3.up * 0.25f;
            windowPlane = new Plane(inward, windowPoint);
            return true;
        }

        private static bool TryFindWindowPoint(
            Collider window,
            Collider blocker,
            Vector3 windowCenter,
            Vector3 inward,
            Vector3 along,
            float probeHeight,
            float sourceCoordinate,
            float minCoordinate,
            float maxCoordinate,
            float frameClearance,
            out Vector3 windowPoint)
        {
            windowPoint = default;
            float maxOffset = Mathf.Max(
                Mathf.Abs(maxCoordinate - sourceCoordinate),
                Mathf.Abs(sourceCoordinate - minCoordinate));
            int stepCount = Mathf.CeilToInt(
                maxOffset / Mathf.Max(0.01f, ProbeStepMeters));

            for (int step = 0; step <= stepCount; step++)
            {
                float offset = step * ProbeStepMeters;

                if (TryProbeWindow(
                        window,
                        blocker,
                        windowCenter,
                        inward,
                        along,
                        probeHeight,
                        sourceCoordinate + offset,
                        minCoordinate,
                        maxCoordinate,
                        frameClearance,
                        out windowPoint))
                {
                    return true;
                }

                if (step > 0 &&
                    TryProbeWindow(
                        window,
                        blocker,
                        windowCenter,
                        inward,
                        along,
                        probeHeight,
                        sourceCoordinate - offset,
                        minCoordinate,
                        maxCoordinate,
                        frameClearance,
                        out windowPoint))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryProbeWindow(
            Collider window,
            Collider blocker,
            Vector3 windowCenter,
            Vector3 inward,
            Vector3 along,
            float probeHeight,
            float coordinate,
            float minCoordinate,
            float maxCoordinate,
            float frameClearance,
            out Vector3 windowPoint)
        {
            windowPoint = default;

            if (coordinate < minCoordinate || coordinate > maxCoordinate)
            {
                return false;
            }

            Vector3 origin = windowCenter + along * coordinate;
            origin.y = probeHeight;
            Ray ray = new Ray(origin + inward * 0.5f, -inward);

            if (!window.Raycast(ray, out RaycastHit hit, 2.0f))
            {
                return false;
            }

            if (IsBlockedByFrame(
                    blocker,
                    windowCenter,
                    inward,
                    along,
                    probeHeight,
                    coordinate,
                    frameClearance,
                    hit.distance))
            {
                // A mullion or frame in front of the glass would cut through
                // the staged object, so try the next pane position.
                return false;
            }

            windowPoint = hit.point;
            return true;
        }

        private static bool IsBlockedByFrame(
            Collider blocker,
            Vector3 windowCenter,
            Vector3 inward,
            Vector3 along,
            float probeHeight,
            float coordinate,
            float clearance,
            float windowDistance)
        {
            if (blocker == null)
            {
                return false;
            }

            const int sampleCount = 4;
            float radius = Mathf.Max(0.02f, clearance);

            for (int sample = 0; sample <= sampleCount; sample++)
            {
                float offset = Mathf.Lerp(
                    -radius,
                    radius,
                    (float)sample / sampleCount);
                Vector3 origin = windowCenter +
                    along * (coordinate + offset);
                origin.y = probeHeight;
                Ray ray = new Ray(origin + inward * 0.5f, -inward);

                if (blocker.Raycast(ray, out RaycastHit hit, 2.0f) &&
                    hit.distance <= windowDistance + 0.0001f)
                {
                    return true;
                }
            }

            return false;
        }

        private static Vector3 GetWindowInwardDirection(
            Bounds windowBounds,
            Vector3 toView)
        {
            // A window pane is thin along its normal. Using the thinnest
            // horizontal axis avoids making the probe ray diagonal when the
            // player stands far along the window wall.
            if (Mathf.Abs(windowBounds.extents.x) <=
                Mathf.Abs(windowBounds.extents.z))
            {
                return toView.x >= 0.0f
                    ? Vector3.right
                    : Vector3.left;
            }

            return toView.z >= 0.0f
                ? Vector3.forward
                : Vector3.back;
        }

        private static Collider FindWindowCollider()
        {
            return FindCollider(GlazingObjectName);
        }

        private static Collider FindCollider(string objectName)
        {
            GameObject windowObject = GameObject.Find(objectName);

            return windowObject != null
                ? windowObject.GetComponent<Collider>()
                : null;
        }
    }
}
