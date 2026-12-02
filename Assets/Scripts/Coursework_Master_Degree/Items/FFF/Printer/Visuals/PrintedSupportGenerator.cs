using System.Collections.Generic;
using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// One vertical support column in the printed object's root-local space.
    /// </summary>
    internal readonly struct PrintedSupportSpan
    {
        public readonly float X;
        public readonly float Z;
        public readonly float Bottom;
        public readonly float Top;

        public PrintedSupportSpan(
            float x,
            float z,
            float bottom,
            float top)
        {
            X = x;
            Z = z;
            Bottom = bottom;
            Top = top;
        }
    }

    /// <summary>
    /// Grid-based support pass. For every N x N point over the object's XZ
    /// footprint it casts a vertical ray through the captured mesh, keeps the
    /// solid spans, and turns every air gap below an overhang into a support.
    /// The grid and all spans are in the object's root-local space; metric
    /// settings are converted with the placement scale by the caller.
    /// </summary>
    internal static class PrintedSupportGenerator
    {
        private const float RayMarginMeters = 0.001f;
        private const float HitEpsilon = 0.000001f;
        private const float NormalEpsilon = 0.000001f;

        private readonly struct Hit
        {
            public readonly float Y;
            public readonly bool Entering;

            public Hit(float y, bool entering)
            {
                Y = y;
                Entering = entering;
            }
        }

        private readonly struct SolidSpan
        {
            public readonly float Bottom;
            public readonly float Top;

            public SolidSpan(float bottom, float top)
            {
                Bottom = bottom;
                Top = top;
            }
        }

        private static readonly List<Hit> hits = new List<Hit>();
        private static readonly List<SolidSpan> solidSpans =
            new List<SolidSpan>();

        public static void Build(
            PrintedMeshData mesh,
            Bounds localBounds,
            int gridResolution,
            float contactGapLocal,
            float minimumHeightLocal,
            List<PrintedSupportSpan> results)
        {
            results.Clear();

            if (mesh == null ||
                !mesh.IsValid ||
                gridResolution <= 0 ||
                localBounds.size.y <= HitEpsilon)
            {
                return;
            }

            int resolution = Mathf.Clamp(gridResolution, 2, 64);
            float windingSign = GetWindingSign(mesh);
            float margin = RayMarginMeters / Mathf.Max(
                0.0001f,
                Mathf.Max(
                    localBounds.size.x,
                    Mathf.Max(localBounds.size.y, localBounds.size.z)));
            float rayStart = localBounds.min.y - margin;
            float rayLength = localBounds.size.y + margin * 2.0f;
            float mergeEpsilon = Mathf.Max(
                HitEpsilon,
                localBounds.size.y * 0.00001f);

            for (int zIndex = 0; zIndex < resolution; zIndex++)
            {
                float z = Mathf.Lerp(
                    localBounds.min.z,
                    localBounds.max.z,
                    (zIndex + 0.5f) / resolution);

                for (int xIndex = 0; xIndex < resolution; xIndex++)
                {
                    float x = Mathf.Lerp(
                        localBounds.min.x,
                        localBounds.max.x,
                        (xIndex + 0.5f) / resolution);

                    CollectHits(
                        mesh,
                        x,
                        z,
                        rayStart,
                        rayLength,
                        windingSign);

                    if (hits.Count < 2)
                    {
                        continue;
                    }

                    hits.Sort(CompareHits);
                    BuildSolidSpans(mergeEpsilon);
                    AddGapSupports(
                        x,
                        z,
                        contactGapLocal,
                        minimumHeightLocal,
                        results);
                }
            }
        }

        private static void CollectHits(
            PrintedMeshData mesh,
            float x,
            float z,
            float rayStart,
            float rayLength,
            float windingSign)
        {
            hits.Clear();

            Vector3 origin = new Vector3(x, rayStart, z);

            for (int index = 0; index < mesh.Triangles.Count; index += 3)
            {
                Vector3 a = mesh.Vertices[mesh.Triangles[index]];
                Vector3 b = mesh.Vertices[mesh.Triangles[index + 1]];
                Vector3 c = mesh.Vertices[mesh.Triangles[index + 2]];

                // Cheap XZ rejection before the full ray/triangle test.
                if (x < Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - HitEpsilon ||
                    x > Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + HitEpsilon ||
                    z < Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - HitEpsilon ||
                    z > Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + HitEpsilon)
                {
                    continue;
                }

                if (!TryIntersectUp(
                        origin,
                        rayLength,
                        a,
                        b,
                        c,
                        out float y,
                        out float normalY))
                {
                    continue;
                }

                if (Mathf.Abs(normalY) <= NormalEpsilon)
                {
                    continue;
                }

                hits.Add(new Hit(y, normalY * windingSign < 0.0f));
            }
        }

        private static float GetWindingSign(PrintedMeshData mesh)
        {
            // Closed meshes have a signed volume; its sign tells us whether
            // the authored winding points outward or inward. Keeping the
            // correction makes the entry/exit classification independent of
            // the source file's winding convention.
            double volume = 0.0;

            for (int index = 0; index < mesh.Triangles.Count; index += 3)
            {
                Vector3 a = mesh.Vertices[mesh.Triangles[index]];
                Vector3 b = mesh.Vertices[mesh.Triangles[index + 1]];
                Vector3 c = mesh.Vertices[mesh.Triangles[index + 2]];
                volume += Vector3.Dot(a, Vector3.Cross(b, c));
            }

            return volume < 0.0 ? -1.0f : 1.0f;
        }

        private static bool TryIntersectUp(
            Vector3 origin,
            float rayLength,
            Vector3 a,
            Vector3 b,
            Vector3 c,
            out float y,
            out float normalY)
        {
            y = 0.0f;
            normalY = 0.0f;

            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 direction = Vector3.up;
            Vector3 p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, p);

            if (Mathf.Abs(determinant) <= NormalEpsilon)
            {
                return false;
            }

            float inverse = 1.0f / determinant;
            Vector3 offset = origin - a;
            float u = Vector3.Dot(offset, p) * inverse;

            if (u < -HitEpsilon || u > 1.0f + HitEpsilon)
            {
                return false;
            }

            Vector3 q = Vector3.Cross(offset, edge1);
            float v = Vector3.Dot(direction, q) * inverse;

            if (v < -HitEpsilon || u + v > 1.0f + HitEpsilon)
            {
                return false;
            }

            float distance = Vector3.Dot(edge2, q) * inverse;

            if (distance <= HitEpsilon || distance >= rayLength)
            {
                return false;
            }

            y = origin.y + distance;
            normalY = Vector3.Cross(edge1, edge2).y;

            return true;
        }

        private static void BuildSolidSpans(float mergeEpsilon)
        {
            solidSpans.Clear();

            bool inside = false;
            float entryY = 0.0f;

            for (int index = 0; index < hits.Count; index++)
            {
                Hit hit = hits[index];

                if (hit.Entering)
                {
                    if (!inside)
                    {
                        entryY = hit.Y;
                        inside = true;
                    }
                }
                else if (inside)
                {
                    if (hit.Y - entryY > mergeEpsilon)
                    {
                        solidSpans.Add(new SolidSpan(entryY, hit.Y));
                    }

                    inside = false;
                }
            }

            // Some imported meshes use reversed winding. If the normals gave
            // us nothing, fall back to an even-odd pairing from the bottom.
            if (solidSpans.Count == 0 && hits.Count >= 2)
            {
                for (int index = 0; index + 1 < hits.Count; index += 2)
                {
                    float bottom = hits[index].Y;
                    float top = hits[index + 1].Y;

                    if (top - bottom > mergeEpsilon)
                    {
                        solidSpans.Add(new SolidSpan(bottom, top));
                    }
                }
            }
        }

        private static void AddGapSupports(
            float x,
            float z,
            float contactGapLocal,
            float minimumHeightLocal,
            List<PrintedSupportSpan> results)
        {
            // The printed object's origin sits on the print plate, so the bed
            // plane is local Y = 0. Never start a support below it.
            float lowerTop = 0.0f;

            for (int index = 0; index < solidSpans.Count; index++)
            {
                SolidSpan span = solidSpans[index];

                if (span.Top <= lowerTop)
                {
                    lowerTop = Mathf.Max(lowerTop, span.Top);
                    continue;
                }

                float gapBottom = Mathf.Max(lowerTop, 0.0f);
                float gapTop = span.Bottom - contactGapLocal;

                if (gapTop - gapBottom >= minimumHeightLocal)
                {
                    results.Add(new PrintedSupportSpan(
                        x,
                        z,
                        gapBottom,
                        gapTop));
                }

                lowerTop = Mathf.Max(lowerTop, span.Top);
            }
        }

        private static int CompareHits(Hit left, Hit right)
        {
            return left.Y.CompareTo(right.Y);
        }
    }
}
