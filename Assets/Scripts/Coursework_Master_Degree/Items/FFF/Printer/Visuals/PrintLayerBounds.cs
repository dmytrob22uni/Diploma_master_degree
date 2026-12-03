using System.Collections.Generic;
using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Bed-local XZ bounds of one printed layer. The motion path stays inside
    /// these bounds so it follows the object's silhouette instead of the full
    /// object bounding box on every layer.
    /// </summary>
    internal readonly struct PrintLayerBounds
    {
        public readonly Vector2 Min;
        public readonly Vector2 Max;

        public PrintLayerBounds(Vector2 min, Vector2 max)
        {
            Min = min;
            Max = max;
        }
    }

    /// <summary>
    /// Precomputes per-layer XZ bounds from the captured mesh and the
    /// generated support columns, transformed through the actual
    /// printed-object-to-bed matrix. The bounds are conservative: a triangle
    /// or support column contributes to every layer its Y range crosses, so
    /// the head never leaves the printed geometry because of a vertex-only
    /// sampling gap.
    /// </summary>
    internal static class PrintLayerBoundsBuilder
    {
        public static PrintLayerBounds[] Build(
            PrintedMeshData mesh,
            Bounds localBounds,
            Matrix4x4 localToBed,
            float layerHeight,
            Vector3 buildVolume,
            IReadOnlyList<PrintedSupportSpan> supports,
            float supportColumnWidthLocal,
            out Bounds bedBounds)
        {
            bedBounds = TransformBounds(localBounds, localToBed);

            float height = Mathf.Max(0.0f, bedBounds.size.y);
            float layer = Mathf.Max(0.00001f, layerHeight);
            int layerCount = Mathf.Max(
                1,
                Mathf.CeilToInt(height / layer));

            ClampToVolume(
                new Vector2(bedBounds.min.x, bedBounds.min.z),
                new Vector2(bedBounds.max.x, bedBounds.max.z),
                buildVolume,
                out Vector2 fallbackMin,
                out Vector2 fallbackMax);

            if (mesh == null ||
                !mesh.IsValid ||
                height <= 0.0001f ||
                layerCount <= 0)
            {
                return new[]
                {
                    new PrintLayerBounds(fallbackMin, fallbackMax)
                };
            }

            float[] minX = new float[layerCount];
            float[] maxX = new float[layerCount];
            float[] minZ = new float[layerCount];
            float[] maxZ = new float[layerCount];
            bool[] hasGeometry = new bool[layerCount];

            for (int i = 0; i < layerCount; i++)
            {
                minX[i] = float.PositiveInfinity;
                maxX[i] = float.NegativeInfinity;
                minZ[i] = float.PositiveInfinity;
                maxZ[i] = float.NegativeInfinity;
            }

            for (int t = 0; t < mesh.Triangles.Count; t += 3)
            {
                Vector3 a = localToBed.MultiplyPoint3x4(
                    mesh.Vertices[mesh.Triangles[t]]);
                Vector3 b = localToBed.MultiplyPoint3x4(
                    mesh.Vertices[mesh.Triangles[t + 1]]);
                Vector3 c = localToBed.MultiplyPoint3x4(
                    mesh.Vertices[mesh.Triangles[t + 2]]);

                float triangleMinY = Mathf.Min(
                    a.y,
                    Mathf.Min(b.y, c.y));
                float triangleMaxY = Mathf.Max(
                    a.y,
                    Mathf.Max(b.y, c.y));

                int firstLayer = Mathf.Clamp(
                    Mathf.FloorToInt(
                        (triangleMinY - bedBounds.min.y) / layer),
                    0,
                    layerCount - 1);
                int lastLayer = Mathf.Clamp(
                    Mathf.FloorToInt(
                        (triangleMaxY - bedBounds.min.y) / layer),
                    0,
                    layerCount - 1);

                if (lastLayer < firstLayer)
                {
                    int swap = firstLayer;
                    firstLayer = lastLayer;
                    lastLayer = swap;
                }

                float triangleMinX = Mathf.Min(
                    a.x,
                    Mathf.Min(b.x, c.x));
                float triangleMaxX = Mathf.Max(
                    a.x,
                    Mathf.Max(b.x, c.x));
                float triangleMinZ = Mathf.Min(
                    a.z,
                    Mathf.Min(b.z, c.z));
                float triangleMaxZ = Mathf.Max(
                    a.z,
                    Mathf.Max(b.z, c.z));

                for (int i = firstLayer; i <= lastLayer; i++)
                {
                    hasGeometry[i] = true;
                    minX[i] = Mathf.Min(minX[i], triangleMinX);
                    maxX[i] = Mathf.Max(maxX[i], triangleMaxX);
                    minZ[i] = Mathf.Min(minZ[i], triangleMinZ);
                    maxZ[i] = Mathf.Max(maxZ[i], triangleMaxZ);
                }
            }

            AddSupportBounds(
                supports,
                supportColumnWidthLocal,
                localToBed,
                bedBounds.min.y,
                layer,
                layerCount,
                minX,
                maxX,
                minZ,
                maxZ,
                hasGeometry);

            int firstPopulated = -1;

            for (int i = 0; i < layerCount; i++)
            {
                if (!hasGeometry[i])
                {
                    continue;
                }

                if (firstPopulated < 0)
                {
                    firstPopulated = i;
                }
            }

            if (firstPopulated < 0)
            {
                return new[]
                {
                    new PrintLayerBounds(fallbackMin, fallbackMax)
                };
            }

            // Empty bands inherit the nearest populated layer. This happens
            // at the top of a tapered object or between disconnected islands.
            for (int i = 0; i < firstPopulated; i++)
            {
                minX[i] = minX[firstPopulated];
                maxX[i] = maxX[firstPopulated];
                minZ[i] = minZ[firstPopulated];
                maxZ[i] = maxZ[firstPopulated];
            }

            for (int i = firstPopulated + 1; i < layerCount; i++)
            {
                if (hasGeometry[i])
                {
                    continue;
                }

                minX[i] = minX[i - 1];
                maxX[i] = maxX[i - 1];
                minZ[i] = minZ[i - 1];
                maxZ[i] = maxZ[i - 1];
            }

            PrintLayerBounds[] result = new PrintLayerBounds[layerCount];

            for (int i = 0; i < layerCount; i++)
            {
                ClampToVolume(
                    new Vector2(minX[i], minZ[i]),
                    new Vector2(maxX[i], maxZ[i]),
                    buildVolume,
                    out Vector2 bedMin,
                    out Vector2 bedMax);

                result[i] = new PrintLayerBounds(bedMin, bedMax);
            }

            return result;
        }

        /// <summary>
        /// Adds every generated support column to the layers it occupies.
        /// Supports sit below overhangs, where the current layer silhouette
        /// can be narrower than its bounding box, so without this pass the
        /// head would stay over the object and never visit the support area.
        /// </summary>
        private static void AddSupportBounds(
            IReadOnlyList<PrintedSupportSpan> supports,
            float columnWidthLocal,
            Matrix4x4 localToBed,
            float baseY,
            float layer,
            int layerCount,
            float[] minX,
            float[] maxX,
            float[] minZ,
            float[] maxZ,
            bool[] hasGeometry)
        {
            if (supports == null || supports.Count == 0)
            {
                return;
            }

            float halfWidth = Mathf.Max(0.0f, columnWidthLocal * 0.5f);

            for (int supportIndex = 0;
                 supportIndex < supports.Count;
                 supportIndex++)
            {
                PrintedSupportSpan support = supports[supportIndex];
                float supportMinY = float.PositiveInfinity;
                float supportMaxY = float.NegativeInfinity;
                float supportMinX = float.PositiveInfinity;
                float supportMaxX = float.NegativeInfinity;
                float supportMinZ = float.PositiveInfinity;
                float supportMaxZ = float.NegativeInfinity;

                // Transform all eight column corners so a rotated placement
                // cannot make the conservative layer box smaller than the
                // visible support.
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 local = new Vector3(
                        support.X + ((corner & 1) == 0
                            ? -halfWidth
                            : halfWidth),
                        (corner & 2) == 0
                            ? support.Bottom
                            : support.Top,
                        support.Z + ((corner & 4) == 0
                            ? -halfWidth
                            : halfWidth));
                    Vector3 bed = localToBed.MultiplyPoint3x4(local);

                    supportMinY = Mathf.Min(supportMinY, bed.y);
                    supportMaxY = Mathf.Max(supportMaxY, bed.y);
                    supportMinX = Mathf.Min(supportMinX, bed.x);
                    supportMaxX = Mathf.Max(supportMaxX, bed.x);
                    supportMinZ = Mathf.Min(supportMinZ, bed.z);
                    supportMaxZ = Mathf.Max(supportMaxZ, bed.z);
                }

                int firstLayer = Mathf.Clamp(
                    Mathf.FloorToInt((supportMinY - baseY) / layer),
                    0,
                    layerCount - 1);
                int lastLayer = Mathf.Clamp(
                    Mathf.FloorToInt((supportMaxY - baseY) / layer),
                    0,
                    layerCount - 1);

                for (int i = firstLayer; i <= lastLayer; i++)
                {
                    hasGeometry[i] = true;
                    minX[i] = Mathf.Min(minX[i], supportMinX);
                    maxX[i] = Mathf.Max(maxX[i], supportMaxX);
                    minZ[i] = Mathf.Min(minZ[i], supportMinZ);
                    maxZ[i] = Mathf.Max(maxZ[i], supportMaxZ);
                }
            }
        }

        private static Bounds TransformBounds(
            Bounds localBounds,
            Matrix4x4 localToBed)
        {
            Vector3 min = localBounds.min;
            Vector3 max = localBounds.max;
            Vector3 bedMin = localToBed.MultiplyPoint3x4(min);
            Vector3 bedMax = bedMin;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);
                Vector3 bedCorner = localToBed.MultiplyPoint3x4(corner);

                bedMin = Vector3.Min(bedMin, bedCorner);
                bedMax = Vector3.Max(bedMax, bedCorner);
            }

            return new Bounds(
                (bedMin + bedMax) * 0.5f,
                bedMax - bedMin);
        }

        private static void ClampToVolume(
            Vector2 min,
            Vector2 max,
            Vector3 buildVolume,
            out Vector2 clampedMin,
            out Vector2 clampedMax)
        {
            float limitX = Mathf.Max(0.0f, buildVolume.x * 0.5f);
            float limitZ = Mathf.Max(0.0f, buildVolume.z * 0.5f);

            float minX = Mathf.Clamp(min.x, -limitX, limitX);
            float maxX = Mathf.Clamp(max.x, -limitX, limitX);
            float minZ = Mathf.Clamp(min.y, -limitZ, limitZ);
            float maxZ = Mathf.Clamp(max.y, -limitZ, limitZ);

            if (minX > maxX)
            {
                float center = Mathf.Clamp(
                    (min.x + max.x) * 0.5f,
                    -limitX,
                    limitX);
                minX = maxX = center;
            }

            if (minZ > maxZ)
            {
                float center = Mathf.Clamp(
                    (min.y + max.y) * 0.5f,
                    -limitZ,
                    limitZ);
                minZ = maxZ = center;
            }

            clampedMin = new Vector2(minX, minZ);
            clampedMax = new Vector2(maxX, maxZ);
        }
    }
}
