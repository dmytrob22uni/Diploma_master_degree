using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    /// <summary>
    /// Exact raycast against the captured raw print mesh. Printed prefabs use
    /// convex MeshColliders for cheap physics, which fill concavities and hide
    /// the real surface (and supports below overhangs). Post-processing uses
    /// this local-space triangle test instead so the tool lands on the mesh
    /// the player actually sees.
    /// </summary>
    internal static class PostProcessMeshRaycaster
    {
        private const float Epsilon = 0.000001f;

        public static bool TryRaycast(
            PrintedMeshData meshData,
            Transform target,
            Ray worldRay,
            float maxDistance,
            out Vector3 point,
            out Vector3 normal,
            out float distance)
        {
            point = default;
            normal = default;
            distance = default;

            if (meshData == null ||
                !meshData.IsValid ||
                target == null ||
                meshData.LocalBounds.size.sqrMagnitude <= Epsilon)
            {
                return false;
            }

            Matrix4x4 worldToLocal = target.worldToLocalMatrix;
            Vector3 localOrigin = worldToLocal.MultiplyPoint3x4(
                worldRay.origin);
            Vector3 localDirection = worldToLocal.MultiplyVector(
                worldRay.direction);

            if (localDirection.sqrMagnitude <= Epsilon)
            {
                return false;
            }

            Ray boundsRay = new Ray(
                localOrigin,
                localDirection.normalized);

            if (!meshData.LocalBounds.IntersectRay(boundsRay))
            {
                return false;
            }

            float nearest = maxDistance;
            bool found = false;
            Vector3 nearestLocalPoint = default;
            Vector3 nearestLocalNormal = default;

            for (int index = 0;
                index + 2 < meshData.Triangles.Count;
                index += 3)
            {
                Vector3 a = meshData.Vertices[
                    meshData.Triangles[index]];
                Vector3 b = meshData.Vertices[
                    meshData.Triangles[index + 1]];
                Vector3 c = meshData.Vertices[
                    meshData.Triangles[index + 2]];

                if (!TryIntersectTriangle(
                        localOrigin,
                        localDirection,
                        a,
                        b,
                        c,
                        out float triangleDistance,
                        out Vector3 triangleNormal))
                {
                    continue;
                }

                if (triangleDistance <= 0.0f ||
                    triangleDistance >= nearest)
                {
                    continue;
                }

                nearest = triangleDistance;
                nearestLocalPoint =
                    localOrigin + localDirection * triangleDistance;
                nearestLocalNormal = triangleNormal;
                found = true;
            }

            if (!found)
            {
                return false;
            }

            point = target.TransformPoint(nearestLocalPoint);
            normal = target.TransformDirection(
                nearestLocalNormal).normalized;

            if (normal.sqrMagnitude <= Epsilon)
            {
                normal = -worldRay.direction;
            }
            else if (Vector3.Dot(normal, worldRay.direction) > 0.0f)
            {
                // Backfaces are valid for thin/partial meshes; always present
                // the visible side to the tool.
                normal = -normal;
            }

            distance = Mathf.Max(
                0.0f,
                Vector3.Dot(point - worldRay.origin, worldRay.direction));

            return true;
        }

        private static bool TryIntersectTriangle(
            Vector3 origin,
            Vector3 direction,
            Vector3 a,
            Vector3 b,
            Vector3 c,
            out float distance,
            out Vector3 normal)
        {
            distance = 0.0f;
            normal = default;

            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, p);

            if (Mathf.Abs(determinant) <= Epsilon)
            {
                return false;
            }

            float inverse = 1.0f / determinant;
            Vector3 offset = origin - a;
            float u = Vector3.Dot(offset, p) * inverse;

            if (u < 0.0f || u > 1.0f)
            {
                return false;
            }

            Vector3 q = Vector3.Cross(offset, edge1);
            float v = Vector3.Dot(direction, q) * inverse;

            if (v < 0.0f || u + v > 1.0f)
            {
                return false;
            }

            distance = Vector3.Dot(edge2, q) * inverse;
            normal = Vector3.Cross(edge1, edge2);

            return distance > 0.0f;
        }
    }
}
