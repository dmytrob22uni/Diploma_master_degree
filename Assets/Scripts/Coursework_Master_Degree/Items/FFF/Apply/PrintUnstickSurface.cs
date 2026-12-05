using System.Collections.Generic;
using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.Apply
{
    public sealed class PrintUnstickPointState
    {
        public PrintUnstickPointState(Vector3 localPosition)
        {
            LocalPosition = localPosition;
        }

        public Vector3 LocalPosition { get; }
        public bool IsUnstuck { get; private set; }

        public void MarkUnstuck()
        {
            IsUnstuck = true;
        }
    }

    /// <summary>
    /// Builds and owns the temporary separator key-point markers for one
    /// printed object. The points themselves live on the print so leaving the
    /// apply state does not lose partial progress.
    /// </summary>
    public sealed class PrintUnstickSurface
    {
        private const int MinimumPointCount = 5;
        private const int MaximumPointCount = 10;
        private const float MarkerWorldDiameter = 0.0045f;
        private const float PointInsetFromEdge = 0.0015f;

        private static Material fallbackMaterial;

        private readonly List<GameObject> pointViews = new List<GameObject>();
        private PrintedObjectDataHolder target;

        public void Begin(PrintedObjectDataHolder printedObject)
        {
            End();
            target = printedObject;

            if (target == null)
            {
                return;
            }

            EnsurePoints(target);
            CreatePointViews();
        }

        public void End()
        {
            for (int index = 0; index < pointViews.Count; index++)
            {
                if (pointViews[index] != null)
                {
                    Object.Destroy(pointViews[index]);
                }
            }

            pointViews.Clear();
            target = null;
        }

        public int TryUnstick(
            Vector3 worldPoint,
            float radius,
            out int removedCount)
        {
            removedCount = 0;

            if (target == null ||
                !target.RequiresSeparator ||
                target.IsUnstuck)
            {
                return 0;
            }

            removedCount = target.UnstickAt(worldPoint, radius);

            if (removedCount <= 0)
            {
                return 0;
            }

            for (int index = 0; index < pointViews.Count; index++)
            {
                if (index < target.UnstickPoints.Count &&
                    target.UnstickPoints[index].IsUnstuck &&
                    pointViews[index] != null)
                {
                    pointViews[index].SetActive(false);
                }
            }

            return removedCount;
        }

        private static void EnsurePoints(PrintedObjectDataHolder printedObject)
        {
            if (printedObject.HasUnstickPoints)
            {
                return;
            }

            List<PrintUnstickPointState> points =
                BuildPoints(printedObject);
            printedObject.SetUnstickPoints(points);
        }

        private static List<PrintUnstickPointState> BuildPoints(
            PrintedObjectDataHolder printedObject)
        {
            List<PrintUnstickPointState> points =
                new List<PrintUnstickPointState>();

            if (printedObject == null)
            {
                return points;
            }

            Bounds localBounds;
            List<Vector3> vertices = null;

            if (printedObject.MeshData != null &&
                printedObject.MeshData.IsValid)
            {
                localBounds = printedObject.MeshData.LocalBounds;
                vertices = printedObject.MeshData.Vertices;
            }
            else
            {
                Bounds worldBounds =
                    PostProcess.PostProcessBoundsUtility.CalculateWorldBounds(
                        printedObject.gameObject,
                        0.05f);
                localBounds = WorldToLocalBounds(
                    printedObject.transform,
                    worldBounds);
            }

            float minY = localBounds.min.y;
            float height = Mathf.Max(0.001f, localBounds.size.y);
            float footBand = Mathf.Max(0.0015f, height * 0.12f);
            List<Vector2> footprint = new List<Vector2>();

            if (vertices != null)
            {
                for (int index = 0; index < vertices.Count; index++)
                {
                    Vector3 vertex = vertices[index];

                    if (vertex.y <= minY + footBand)
                    {
                        footprint.Add(new Vector2(vertex.x, vertex.z));
                    }
                }
            }

            if (footprint.Count < 3)
            {
                AddBoundsFootprint(localBounds, footprint);
            }

            List<Vector2> hull = ConvexHull(footprint);

            if (hull.Count < 3)
            {
                AddBoundsFootprint(localBounds, hull);
            }

            if (hull.Count < 3)
            {
                return points;
            }

            Vector2 center = Vector2.zero;

            for (int index = 0; index < hull.Count; index++)
            {
                center += hull[index];
            }

            center /= hull.Count;

            int count = Mathf.Clamp(
                Mathf.CeilToInt(Perimeter(hull) / 0.03f),
                MinimumPointCount,
                MaximumPointCount);
            float totalLength = Mathf.Max(0.0001f, Perimeter(hull));
            float spacing = totalLength / count;
            float walked = spacing * 0.5f;

            for (int pointIndex = 0; pointIndex < count; pointIndex++)
            {
                Vector2 point = PointAtDistance(hull, walked);
                Vector2 outward = point - center;

                if (outward.sqrMagnitude > 0.0000001f)
                {
                    point += outward.normalized * PointInsetFromEdge;
                }

                points.Add(new PrintUnstickPointState(new Vector3(
                    point.x,
                    minY + 0.0008f,
                    point.y)));
                walked += spacing;
            }

            return points;
        }

        private static Bounds WorldToLocalBounds(
            Transform target,
            Bounds worldBounds)
        {
            Vector3 center = target.InverseTransformPoint(
                worldBounds.center);
            Vector3 extents = worldBounds.extents;
            Vector3 lossy = target.lossyScale;
            Vector3 localSize = new Vector3(
                Mathf.Abs(lossy.x) > 0.0001f
                    ? extents.x * 2.0f / Mathf.Abs(lossy.x)
                    : extents.x * 2.0f,
                Mathf.Abs(lossy.y) > 0.0001f
                    ? extents.y * 2.0f / Mathf.Abs(lossy.y)
                    : extents.y * 2.0f,
                Mathf.Abs(lossy.z) > 0.0001f
                    ? extents.z * 2.0f / Mathf.Abs(lossy.z)
                    : extents.z * 2.0f);

            return new Bounds(center, localSize);
        }

        private static void AddBoundsFootprint(
            Bounds bounds,
            List<Vector2> footprint)
        {
            float minX = bounds.min.x;
            float maxX = bounds.max.x;
            float minZ = bounds.min.z;
            float maxZ = bounds.max.z;

            footprint.Add(new Vector2(minX, minZ));
            footprint.Add(new Vector2(maxX, minZ));
            footprint.Add(new Vector2(maxX, maxZ));
            footprint.Add(new Vector2(minX, maxZ));
        }

        private static List<Vector2> ConvexHull(List<Vector2> points)
        {
            if (points == null || points.Count < 3)
            {
                return points != null
                    ? new List<Vector2>(points)
                    : new List<Vector2>();
            }

            points.Sort((a, b) =>
                Mathf.Approximately(a.x, b.x)
                    ? a.y.CompareTo(b.y)
                    : a.x.CompareTo(b.x));

            List<Vector2> hull = new List<Vector2>(points.Count * 2);

            foreach (Vector2 point in points)
            {
                while (hull.Count >= 2 &&
                    Cross(
                        hull[hull.Count - 2],
                        hull[hull.Count - 1],
                        point) <= 0.0f)
                {
                    hull.RemoveAt(hull.Count - 1);
                }

                hull.Add(point);
            }

            int lowerCount = hull.Count + 1;

            for (int index = points.Count - 2; index >= 0; index--)
            {
                Vector2 point = points[index];

                while (hull.Count >= lowerCount &&
                    Cross(
                        hull[hull.Count - 2],
                        hull[hull.Count - 1],
                        point) <= 0.0f)
                {
                    hull.RemoveAt(hull.Count - 1);
                }

                hull.Add(point);
            }

            hull.RemoveAt(hull.Count - 1);
            return hull;
        }

        private static float Cross(
            Vector2 origin,
            Vector2 a,
            Vector2 b)
        {
            return (a.x - origin.x) * (b.y - origin.y) -
                (a.y - origin.y) * (b.x - origin.x);
        }

        private static float Perimeter(List<Vector2> hull)
        {
            float length = 0.0f;

            for (int index = 0; index < hull.Count; index++)
            {
                length += Vector2.Distance(
                    hull[index],
                    hull[(index + 1) % hull.Count]);
            }

            return length;
        }

        private static Vector2 PointAtDistance(
            List<Vector2> hull,
            float distance)
        {
            for (int index = 0; index < hull.Count; index++)
            {
                Vector2 start = hull[index];
                Vector2 end = hull[(index + 1) % hull.Count];
                float segmentLength = Vector2.Distance(start, end);

                if (distance <= segmentLength)
                {
                    return Vector2.Lerp(
                        start,
                        end,
                        segmentLength <= 0.0001f
                            ? 0.0f
                            : distance / segmentLength);
                }

                distance -= segmentLength;
            }

            return hull[hull.Count - 1];
        }

        private void CreatePointViews()
        {
            float scale = Mathf.Max(
                0.0001f,
                Mathf.Max(
                    Mathf.Abs(target.transform.lossyScale.x),
                    Mathf.Max(
                        Mathf.Abs(target.transform.lossyScale.y),
                        Mathf.Abs(target.transform.lossyScale.z))));
            float localDiameter = MarkerWorldDiameter / scale;
            Material material = ResolveMaterial();

            for (int index = 0; index < target.UnstickPoints.Count; index++)
            {
                PrintUnstickPointState point =
                    target.UnstickPoints[index];
                GameObject view = GameObject.CreatePrimitive(
                    PrimitiveType.Sphere);
                view.name = "unstick_point";
                view.layer = LayerMask.NameToLayer("Ignore Raycast");
                view.transform.SetParent(target.transform, false);
                view.transform.localPosition = point.LocalPosition;
                view.transform.localRotation = Quaternion.identity;
                view.transform.localScale = Vector3.one * localDiameter;

                Collider collider = view.GetComponent<Collider>();

                if (collider != null)
                {
                    collider.enabled = false;
                    Object.Destroy(collider);
                }

                MeshRenderer renderer = view.GetComponent<MeshRenderer>();

                if (renderer != null && material != null)
                {
                    renderer.sharedMaterial = material;
                }

                view.SetActive(!point.IsUnstuck);
                pointViews.Add(view);
            }
        }

        private static Material ResolveMaterial()
        {
            if (fallbackMaterial != null)
            {
                return fallbackMaterial;
            }

            fallbackMaterial = RuntimeTransparentMaterial.Create(
                "print_unstick_point",
                new Color(1.0f, 0.38f, 0.18f, 0.8f));

            return fallbackMaterial;
        }
    }
}
