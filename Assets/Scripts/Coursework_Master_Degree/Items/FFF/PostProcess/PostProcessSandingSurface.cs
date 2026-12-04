using System.Collections.Generic;
using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    /// <summary>
    /// Builds and owns the sparse sanding markers for one printed object.
    /// Marker state lives on <see cref="PrintedObjectDataHolder"/>; this class
    /// only creates the temporary scene visuals shown while the player is in
    /// the post-process state.
    /// </summary>
    public sealed class PostProcessSandingSurface
    {
        private const int MaximumPoints = 140;
        private const float MarkerAlpha = 0.7f;

        private static readonly int BaseColorId =
            Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId =
            Shader.PropertyToID("_Color");
        private static readonly Color DefaultMarkerColor =
            new Color(1.0f, 0.55f, 0.2f, MarkerAlpha);

        private static Material fallbackMaterial;

        private readonly List<GameObject> pointViews = new List<GameObject>();

        private PrintedObjectDataHolder target;
        private float pointWorldDiameter;
        private Material pointMaterial;

        public int RemainingPointCount
        {
            get
            {
                if (target == null)
                {
                    return 0;
                }

                return target.SandingPoints.Count - target.SandedPointCount;
            }
        }

        public void Begin(
            PrintedObjectDataHolder printedObject,
            float spacingMeters,
            float diameterMeters,
            Material material)
        {
            End();

            target = printedObject;
            pointWorldDiameter = Mathf.Max(0.0005f, diameterMeters);
            pointMaterial = material;

            if (target == null)
            {
                return;
            }

            EnsurePoints(spacingMeters);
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
            pointMaterial = null;
        }

        public int Sand(Vector3 worldPoint, float radiusMeters)
        {
            if (target == null)
            {
                return 0;
            }

            int sanded = target.SandAt(
                worldPoint,
                Mathf.Max(0.0f, radiusMeters));

            if (sanded <= 0)
            {
                return 0;
            }

            for (int index = 0; index < pointViews.Count; index++)
            {
                if (index < target.SandingPoints.Count &&
                    target.SandingPoints[index].IsSanded &&
                    pointViews[index] != null)
                {
                    pointViews[index].SetActive(false);
                }
            }

            return sanded;
        }

        private void EnsurePoints(float spacingMeters)
        {
            if (target.HasSandingPoints)
            {
                return;
            }

            Bounds worldBounds = PostProcessBoundsUtility.CalculateWorldBounds(
                target.gameObject,
                0.05f);
            float diagonal = worldBounds.size.magnitude;
            float worldSpacing = spacingMeters > 0.0f
                ? spacingMeters
                : Mathf.Clamp(diagonal / 14.0f, 0.004f, 0.02f);

            List<SandingPointState> points = new List<SandingPointState>();
            HashSet<Vector3Int> occupiedCells = new HashSet<Vector3Int>();
            float scale = Mathf.Max(
                0.0001f,
                Mathf.Max(
                    Mathf.Abs(target.transform.lossyScale.x),
                    Mathf.Max(
                        Mathf.Abs(target.transform.lossyScale.y),
                        Mathf.Abs(target.transform.lossyScale.z))));
            float localCellSize = Mathf.Max(0.0001f, worldSpacing / scale);

            CollectMeshPoints(
                target,
                localCellSize,
                occupiedCells,
                points);

            if (points.Count == 0)
            {
                CollectBoundsPoints(
                    target,
                    worldBounds,
                    localCellSize,
                    ResolveObjectMarkerColor(target),
                    points);
            }

            target.SetSandingPoints(points);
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
            float localDiameter = pointWorldDiameter / scale;
            Material material = ResolveMaterial();
            MaterialPropertyBlock markerBlock = new MaterialPropertyBlock();

            for (int index = 0; index < target.SandingPoints.Count; index++)
            {
                SandingPointState point = target.SandingPoints[index];
                GameObject view = GameObject.CreatePrimitive(
                    PrimitiveType.Sphere);
                view.name = "sanding_point";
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

                if (renderer != null)
                {
                    if (material != null)
                    {
                        renderer.sharedMaterial = material;
                    }

                    markerBlock.SetColor(
                        BaseColorId,
                        point.MarkerColor);
                    markerBlock.SetColor(
                        ColorId,
                        point.MarkerColor);
                    renderer.SetPropertyBlock(markerBlock);
                }

                view.SetActive(!point.IsSanded);
                pointViews.Add(view);
            }
        }

        private static void CollectMeshPoints(
            PrintedObjectDataHolder printedObject,
            float cellSize,
            HashSet<Vector3Int> occupiedCells,
            List<SandingPointState> points)
        {
            MeshFilter[] filters =
                printedObject.GetComponentsInChildren<MeshFilter>(true);

            for (int filterIndex = 0;
                filterIndex < filters.Length &&
                points.Count < MaximumPoints;
                filterIndex++)
            {
                MeshFilter filter = filters[filterIndex];

                if (filter == null ||
                    filter.sharedMesh == null ||
                    !filter.sharedMesh.isReadable)
                {
                    continue;
                }

                Mesh mesh = filter.sharedMesh;
                Vector3[] vertices = mesh.vertices;
                Vector3[] normals = mesh.normals;
                int stride = Mathf.Max(1, vertices.Length / 20000);
                Color markerColor = ResolveMarkerColor(
                    filter.GetComponent<Renderer>());

                for (int vertexIndex = 0;
                    vertexIndex < vertices.Length &&
                    points.Count < MaximumPoints;
                    vertexIndex += stride)
                {
                    Vector3 world = filter.transform.TransformPoint(
                        vertices[vertexIndex]);
                    Vector3 local = printedObject.transform.InverseTransformPoint(
                        world);
                    Vector3Int cell = GetCell(local, cellSize);

                    if (!occupiedCells.Add(cell))
                    {
                        continue;
                    }

                    Vector3 normalWorld = normals.Length > vertexIndex
                        ? filter.transform.TransformDirection(
                            normals[vertexIndex])
                        : Vector3.up;
                    Vector3 normalLocal =
                        printedObject.transform.InverseTransformDirection(
                            normalWorld);

                    points.Add(new SandingPointState(
                        local,
                        normalLocal,
                        markerColor));
                }
            }
        }

        private static void CollectBoundsPoints(
            PrintedObjectDataHolder printedObject,
            Bounds worldBounds,
            float cellSize,
            Color markerColor,
            List<SandingPointState> points)
        {
            if (worldBounds.size.sqrMagnitude <= 0.0000001f)
            {
                return;
            }

            Transform targetTransform = printedObject.transform;
            Vector3 center = worldBounds.center;
            Vector3 extents = worldBounds.extents;
            float scale = Mathf.Max(
                0.0001f,
                Mathf.Max(
                    Mathf.Abs(targetTransform.lossyScale.x),
                    Mathf.Max(
                        Mathf.Abs(targetTransform.lossyScale.y),
                        Mathf.Abs(targetTransform.lossyScale.z))));
            float worldStep = Mathf.Max(0.001f, cellSize * scale);
            HashSet<Vector3Int> occupiedCells = new HashSet<Vector3Int>();

            for (int face = 0; face < 6 && points.Count < MaximumPoints; face++)
            {
                Vector3 normal = face switch
                {
                    0 => Vector3.right,
                    1 => Vector3.left,
                    2 => Vector3.up,
                    3 => Vector3.down,
                    4 => Vector3.forward,
                    _ => Vector3.back,
                };

                Vector3 tangent = Mathf.Abs(normal.y) > 0.5f
                    ? Vector3.right
                    : Vector3.up;
                tangent = Vector3.ProjectOnPlane(tangent, normal).normalized;
                Vector3 bitangent = Vector3.Cross(normal, tangent).normalized;
                float tangentExtent = Mathf.Abs(Vector3.Dot(tangent, extents));
                float bitangentExtent = Mathf.Abs(Vector3.Dot(bitangent, extents));
                float normalExtent = Mathf.Abs(Vector3.Dot(normal, extents));
                int tangentSteps = Mathf.Max(
                    1,
                    Mathf.CeilToInt(2.0f * tangentExtent / worldStep));
                int bitangentSteps = Mathf.Max(
                    1,
                    Mathf.CeilToInt(2.0f * bitangentExtent / worldStep));
                Vector3 faceCenter = center + normal * normalExtent;

                for (int uIndex = 0;
                    uIndex <= tangentSteps && points.Count < MaximumPoints;
                    uIndex++)
                {
                    float u = tangentSteps <= 1
                        ? 0.0f
                        : Mathf.Lerp(
                            -tangentExtent,
                            tangentExtent,
                            (float)uIndex / tangentSteps);

                    for (int vIndex = 0;
                        vIndex <= bitangentSteps &&
                        points.Count < MaximumPoints;
                        vIndex++)
                    {
                        float v = bitangentSteps <= 1
                            ? 0.0f
                            : Mathf.Lerp(
                                -bitangentExtent,
                                bitangentExtent,
                                (float)vIndex / bitangentSteps);
                        Vector3 origin = faceCenter +
                            tangent * u +
                            bitangent * v +
                            normal * 0.002f;
                        Ray ray = new Ray(origin, -normal);

                        if (!TryGetSurfaceHit(
                                printedObject,
                                ray,
                                normalExtent * 4.0f + 0.01f,
                                out RaycastHit hit))
                        {
                            continue;
                        }

                        Vector3 local = targetTransform.InverseTransformPoint(
                            hit.point);
                        Vector3Int cell = GetCell(local, cellSize);

                        if (!occupiedCells.Add(cell))
                        {
                            continue;
                        }

                        Vector3 localNormal =
                            targetTransform.InverseTransformDirection(
                                hit.normal);

                        points.Add(new SandingPointState(
                            local,
                            localNormal,
                            markerColor));
                    }
                }
            }
        }

        private static bool TryGetSurfaceHit(
            PrintedObjectDataHolder printedObject,
            Ray ray,
            float maxDistance,
            out RaycastHit result)
        {
            result = default;
            float nearest = float.MaxValue;
            bool found = false;
            Collider[] colliders =
                printedObject.GetComponentsInChildren<Collider>(true);

            for (int index = 0; index < colliders.Length; index++)
            {
                Collider collider = colliders[index];

                if (collider == null ||
                    !collider.enabled ||
                    collider.isTrigger)
                {
                    continue;
                }

                if (!collider.Raycast(ray, out RaycastHit hit, maxDistance) ||
                    hit.distance >= nearest)
                {
                    continue;
                }

                nearest = hit.distance;
                result = hit;
                found = true;
            }

            return found;
        }

        private static Vector3Int GetCell(Vector3 local, float cellSize)
        {
            float size = Mathf.Max(0.0001f, cellSize);
            return new Vector3Int(
                Mathf.RoundToInt(local.x / size),
                Mathf.RoundToInt(local.y / size),
                Mathf.RoundToInt(local.z / size));
        }

        private static Color ResolveObjectMarkerColor(
            PrintedObjectDataHolder printedObject)
        {
            if (printedObject == null)
            {
                return DefaultMarkerColor;
            }

            Renderer[] renderers =
                printedObject.GetComponentsInChildren<Renderer>(true);
            Color sum = Color.black;
            int count = 0;

            for (int index = 0; index < renderers.Length; index++)
            {
                Renderer renderer = renderers[index];

                if (renderer == null)
                {
                    continue;
                }

                Material[] materials = renderer.sharedMaterials;

                for (int materialIndex = 0;
                    materialIndex < materials.Length;
                    materialIndex++)
                {
                    if (TryGetMaterialColor(
                            materials[materialIndex],
                            out Color color))
                    {
                        sum += color;
                        count++;
                    }
                }
            }

            return count > 0
                ? CreateContrastMarkerColor(sum / count)
                : DefaultMarkerColor;
        }

        private static Color ResolveMarkerColor(Renderer renderer)
        {
            if (renderer == null)
            {
                return DefaultMarkerColor;
            }

            Material[] materials = renderer.sharedMaterials;
            Color sum = Color.black;
            int count = 0;

            for (int index = 0; index < materials.Length; index++)
            {
                if (TryGetMaterialColor(materials[index], out Color color))
                {
                    sum += color;
                    count++;
                }
            }

            return count > 0
                ? CreateContrastMarkerColor(sum / count)
                : DefaultMarkerColor;
        }

        private static bool TryGetMaterialColor(
            Material material,
            out Color color)
        {
            color = Color.white;

            if (material == null)
            {
                return false;
            }

            if (material.HasProperty(BaseColorId))
            {
                color = material.GetColor(BaseColorId);
            }
            else if (material.HasProperty(ColorId))
            {
                color = material.GetColor(ColorId);
            }
            else
            {
                color = material.color;
            }

            return true;
        }

        private static Color CreateContrastMarkerColor(Color surfaceColor)
        {
            float luminance =
                surfaceColor.r * 0.2126f +
                surfaceColor.g * 0.7152f +
                surfaceColor.b * 0.0722f;
            Color.RGBToHSV(
                surfaceColor,
                out float hue,
                out float saturation,
                out _);

            Color marker;

            if (saturation < 0.15f)
            {
                marker = luminance >= 0.45f
                    ? new Color(0.07f, 0.12f, 0.24f)
                    : new Color(1.0f, 0.84f, 0.38f);
            }
            else if (luminance >= 0.45f)
            {
                float contrastHue = Mathf.Repeat(hue + 0.5f, 1.0f);
                marker = Color.HSVToRGB(
                    contrastHue,
                    Mathf.Clamp(saturation * 0.9f, 0.55f, 0.95f),
                    0.28f);
            }
            else
            {
                float contrastHue = Mathf.Repeat(hue + 0.5f, 1.0f);
                marker = Color.HSVToRGB(
                    contrastHue,
                    Mathf.Clamp(saturation * 0.8f, 0.45f, 0.9f),
                    1.0f);
            }

            marker.a = MarkerAlpha;
            return marker;
        }

        private static Material ResolveMaterial()
        {
            if (fallbackMaterial != null)
            {
                return fallbackMaterial;
            }

            fallbackMaterial = RuntimeTransparentMaterial.Create(
                "post_process_sanding_point",
                new Color(1.0f, 1.0f, 1.0f, MarkerAlpha));

            return fallbackMaterial;
        }
    }
}
