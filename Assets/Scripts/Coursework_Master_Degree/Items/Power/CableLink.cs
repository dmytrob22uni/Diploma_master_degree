using System;
using System.Collections.Generic;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.Part;
using UnityEngine;
using UnityEngine.Rendering;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// One side of a cable. It normally points at an authored cable point
    /// transform. When the point belongs to an installed part, the part's
    /// current socket is used instead, so the cable follows parts which are
    /// moved into an enclosure.
    /// </summary>
    [Serializable]
    public sealed class CablePointReference
    {
        [Tooltip("Cable point used directly, or as a fallback.")]
        public Transform Point;

        [Tooltip("Socket whose installed part owns the cable point.")]
        public PartLocation PartLocation;

        [Tooltip("Path to the cable point below the installed part root.")]
        public string PointPath = "cable_points/end_1";

        [Tooltip(
            "Enclosure docking role used when the part is moved into an " +
            "enclosure. Leave empty when the part is not dockable.")]
        public string EnclosureDockingRole;

        public Transform Resolve(Printer printer)
        {
            GameObject installedPart = PartLocation != null
                ? PartLocation.InstalledPart
                : null;

            if (installedPart == null &&
                printer != null &&
                !string.IsNullOrEmpty(EnclosureDockingRole))
            {
                PrinterEnclosure enclosure = printer.DockedEnclosure;
                PartLocation dockedLocation = enclosure?
                    .FindDockingTarget(EnclosureDockingRole)?.Location;

                installedPart = dockedLocation != null
                    ? dockedLocation.InstalledPart
                    : null;
            }

            if (installedPart != null)
            {
                Transform point = installedPart.transform;

                if (!string.IsNullOrEmpty(PointPath))
                {
                    point = point.Find(PointPath);
                }

                if (point != null)
                {
                    return point;
                }
            }

            return Point;
        }
    }

    /// <summary>
    /// Cheap procedural cable between two points. The curve follows its ends
    /// and automatically gains or loses length, while the authored slack
    /// becomes a smooth sag. It is rebuilt from transforms, so it stays still
    /// with stationary parts and does not carry any physics simulation.
    /// </summary>
    public sealed class CableLink : MonoBehaviour
    {
        [Header("Endpoints")]
        public CablePointReference Start = new CablePointReference();
        public CablePointReference End = new CablePointReference();

        [Tooltip("All references must resolve before the cable is shown.")]
        public List<CablePointReference> Required = new List<CablePointReference>();

        [Tooltip("Optional routing points between the two ends.")]
        public List<Transform> Guides = new List<Transform>();

        [Header("Visual")]
        public Material CableMaterial;
        [Min(0.001f)]
        public float Width = 0.008f;
        [Min(2)]
        public int MinSegments = 8;
        [Min(2)]
        public int MaxSegments = 32;
        [Min(0.01f)]
        public float SegmentLength = 0.08f;

        [Header("Slack")]
        [Tooltip("Extra length relative to the direct path.")]
        [Range(0.0f, 0.5f)]
        public float SlackFraction = 0.04f;
        [Min(0.0f)]
        public float MinSlack = 0.01f;
        [Min(0.0f)]
        public float MaxSlack = 0.08f;
        [Min(0.0f)]
        public float SagScaling = 1.0f;

        [Header("Collision")]
        [Tooltip("Layers the cable should rest on or bend around.")]
        public LayerMask CollisionMask = ~(1 << 2);
        [Min(0.001f)]
        public float CollisionRadius = 0.012f;
        [Min(0)]
        public int CollisionIterations = 2;

        private const int OverlapCapacity = 24;
        private const float MaxThinColliderAxis = 0.5f;

        private static Material fallbackMaterial;

        private LineRenderer line;
        private Printer printer;
        private Vector3[] linePoints = Array.Empty<Vector3>();
        private readonly Collider[] overlapBuffer = new Collider[OverlapCapacity];
        private readonly List<Vector3> controlPoints = new List<Vector3>();
        private readonly List<Vector3> sampledPoints = new List<Vector3>();
        private readonly List<float> segmentLengths = new List<float>();
        private Vector3 lastStartPosition;
        private Vector3 lastEndPosition;
        private bool hasBuiltLine;

        private void Awake()
        {
            printer = GetComponentInParent<Printer>();
            CreateLine();
        }

        private void LateUpdate()
        {
            if (line == null)
            {
                return;
            }

            Transform startPoint = Start?.Resolve(printer);
            Transform endPoint = End?.Resolve(printer);

            if (!IsAvailable(startPoint) || !IsAvailable(endPoint) ||
                !AreRequiredPointsAvailable())
            {
                line.enabled = false;
                hasBuiltLine = false;
                return;
            }

            Vector3 start = startPoint.position;
            Vector3 end = endPoint.position;

            if (line.enabled &&
                hasBuiltLine &&
                start == lastStartPosition &&
                end == lastEndPosition)
            {
                return;
            }

            BuildLine(start, end);
            line.enabled = true;
            lastStartPosition = start;
            lastEndPosition = end;
            hasBuiltLine = true;
        }

        private bool AreRequiredPointsAvailable()
        {
            if (Required == null)
            {
                return true;
            }

            foreach (CablePointReference required in Required)
            {
                if (required != null && required.Resolve(printer) == null)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAvailable(Transform point)
        {
            return point != null && point.gameObject.activeInHierarchy;
        }

        private void CreateLine()
        {
            GameObject lineObject = new GameObject("Cable");
            lineObject.transform.SetParent(transform, false);

            line = lineObject.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.widthMultiplier = Width;
            line.numCapVertices = 4;
            line.numCornerVertices = 2;
            line.textureMode = LineTextureMode.Stretch;
            line.alignment = LineAlignment.View;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.generateLightingData = false;
            line.sharedMaterial = CableMaterial != null
                ? CableMaterial
                : GetFallbackMaterial();
            line.enabled = false;
        }

        private static Material GetFallbackMaterial()
        {
            if (fallbackMaterial != null)
            {
                return fallbackMaterial;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");

            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            fallbackMaterial = new Material(shader)
            {
                name = "Runtime Cable"
            };

            Color color = new Color(0.018f, 0.018f, 0.02f, 1.0f);
            fallbackMaterial.SetColor("_BaseColor", color);
            fallbackMaterial.SetColor("_Color", color);

            return fallbackMaterial;
        }

        private void BuildLine(Vector3 start, Vector3 end)
        {
            controlPoints.Clear();
            controlPoints.Add(start);

            if (Guides != null)
            {
                foreach (Transform guide in Guides)
                {
                    if (guide != null && guide.gameObject.activeInHierarchy)
                    {
                        controlPoints.Add(guide.position);
                    }
                }
            }

            controlPoints.Add(end);

            float directLength = 0.0f;
            segmentLengths.Clear();

            for (int index = 0; index < controlPoints.Count - 1; index++)
            {
                float length = Vector3.Distance(
                    controlPoints[index],
                    controlPoints[index + 1]);

                segmentLengths.Add(length);
                directLength += length;
            }

            if (directLength <= 0.0001f)
            {
                SetLinePoints(start, end);
                return;
            }

            float slack = Mathf.Clamp(
                directLength * SlackFraction,
                MinSlack,
                MaxSlack);

            int segmentCount = Mathf.Clamp(
                Mathf.CeilToInt(directLength / SegmentLength),
                MinSegments,
                MaxSegments);

            sampledPoints.Clear();
            sampledPoints.Add(controlPoints[0]);

            for (int index = 0; index < controlPoints.Count - 1; index++)
            {
                Vector3 from = controlPoints[index];
                Vector3 to = controlPoints[index + 1];
                float length = segmentLengths[index];

                if (length <= 0.0001f)
                {
                    continue;
                }

                float extraLength = slack * (length / directLength);
                float sag = Mathf.Sqrt(
                    Mathf.Max(0.0f, 0.375f * length * extraLength)) *
                    SagScaling;

                Vector3 control = (from + to) * 0.5f + Vector3.down * sag;
                int samples = Mathf.Max(
                    1,
                    Mathf.RoundToInt(segmentCount * (length / directLength)));

                for (int sample = 1; sample <= samples; sample++)
                {
                    float t = (float)sample / samples;
                    sampledPoints.Add(QuadraticBezier(from, control, to, t));
                }
            }

            if (sampledPoints.Count < 2)
            {
                SetLinePoints(start, end);
                return;
            }

            ResolveCollisions();

            if (linePoints.Length != sampledPoints.Count)
            {
                linePoints = new Vector3[sampledPoints.Count];
            }

            for (int index = 0; index < sampledPoints.Count; index++)
            {
                linePoints[index] = sampledPoints[index];
            }

            line.positionCount = linePoints.Length;
            line.SetPositions(linePoints);
        }

        private void ResolveCollisions()
        {
            if (CollisionIterations <= 0 ||
                CollisionRadius <= 0.0f ||
                sampledPoints.Count <= 2)
            {
                return;
            }

            Transform ownerRoot = transform.root;
            float radius = CollisionRadius;

            for (int iteration = 0; iteration < CollisionIterations; iteration++)
            {
                bool isMoved = false;

                // Keep the endpoints fixed; only the hanging middle can rest
                // on or bend around environment colliders.
                for (int index = 1; index < sampledPoints.Count - 1; index++)
                {
                    Vector3 point = sampledPoints[index];
                    Vector3 resolved = ResolvePoint(point, radius, ownerRoot);

                    if ((resolved - point).sqrMagnitude > 0.0000001f)
                    {
                        sampledPoints[index] = resolved;
                        isMoved = true;
                    }
                }

                if (!isMoved)
                {
                    break;
                }
            }
        }

        private Vector3 ResolvePoint(
            Vector3 point,
            float radius,
            Transform ownerRoot)
        {
            int count = Physics.OverlapSphereNonAlloc(
                point,
                radius,
                overlapBuffer,
                CollisionMask,
                QueryTriggerInteraction.Ignore);

            for (int index = 0; index < count; index++)
            {
                Collider collider = overlapBuffer[index];

                if (collider == null ||
                    collider.transform.IsChildOf(ownerRoot))
                {
                    continue;
                }

                Vector3 closest = collider.ClosestPoint(point);
                Vector3 delta = point - closest;
                float distance = delta.magnitude;

                if (distance > 0.0001f)
                {
                    if (distance < radius)
                    {
                        point = closest + (delta / distance) * radius;
                    }

                    continue;
                }

                // ClosestPoint returns the input while inside a collider, so
                // use the bounds to find the nearest way out. Upward escape is
                // preferred over downward, which keeps the cable above tables.
                // Very large volumes (whole-room meshes) are skipped: their
                // nearest bounds face can be far outside the cable's area.
                Bounds bounds = collider.bounds;
                Vector3 size = bounds.size;

                if (size.x > MaxThinColliderAxis &&
                    size.y > MaxThinColliderAxis &&
                    size.z > MaxThinColliderAxis)
                {
                    continue;
                }

                point = PushOutOfBounds(point, bounds, radius);
            }

            return point;
        }

        private static Vector3 PushOutOfBounds(
            Vector3 point,
            Bounds bounds,
            float radius)
        {
            float up = bounds.max.y + radius - point.y;
            float right = bounds.max.x + radius - point.x;
            float left = point.x - bounds.min.x + radius;
            float forward = bounds.max.z + radius - point.z;
            float back = point.z - bounds.min.z + radius;

            Vector3 push = Vector3.up * up;
            float nearest = up;

            if (right < nearest)
            {
                nearest = right;
                push = Vector3.right * right;
            }

            if (left < nearest)
            {
                nearest = left;
                push = Vector3.left * left;
            }

            if (forward < nearest)
            {
                nearest = forward;
                push = Vector3.forward * forward;
            }

            if (back < nearest)
            {
                push = Vector3.back * back;
            }

            return point + push;
        }

        private void SetLinePoints(Vector3 start, Vector3 end)
        {
            line.positionCount = 2;
            line.SetPosition(0, start);
            line.SetPosition(1, end);
        }

        private static Vector3 QuadraticBezier(
            Vector3 from,
            Vector3 control,
            Vector3 to,
            float t)
        {
            float inverse = 1.0f - t;

            return inverse * inverse * from +
                2.0f * inverse * t * control +
                t * t * to;
        }
    }
}
