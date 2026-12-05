using UnityEngine;
using UnityEngine.InputSystem;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Input;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.Apply;
using Coursework_Master_Degree.Items.FFF.PostProcess;
using Coursework_Master_Degree.Items.Ghosts;
using Coursework_Master_Degree.ScriptableObjects.Items.Ghosts.Types;

namespace Coursework_Master_Degree.Game.Controller
{
    /// <summary>
    /// Close-up state controller for direct plate treatment: adhesive spray,
    /// cleaning spray, rag wipe and separator-blade unsticking. The tool is
    /// moved over the physical plate with the pointer while RMB orbits and the
    /// wheel zooms. Partial progress is stored on the plate/print itself, so
    /// leaving the state never loses work.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ItemApplyController : MonoBehaviour
    {
        public static ItemApplyController Instance { get; private set; }

        [Header("Camera")]
        [Min(0.0f)]
        public float OrbitSensitivity = 0.28f;
        [Tooltip("Matches the ObjectPlace camera zoom speed.")]
        [Min(0.0f)]
        public float ZoomSensitivity = 0.005f;
        [Min(0.0f)]
        [Tooltip(
            "Minimum zoom distance as a fraction of the focused radius.")]
        public float MinZoomDistanceFactor = 0.55f;
        [Min(0.0f)]
        [Tooltip(
            "Maximum zoom distance as a fraction of the focused radius.")]
        public float MaxZoomDistanceFactor = 5.0f;
        [Range(20.0f, 80.0f)]
        public float FieldOfView = 45.0f;
        [Range(-80.0f, 45.0f)]
        public float MinPitch = 8.0f;
        [Range(45.0f, 89.0f)]
        public float MaxPitch = 82.0f;
        [Range(5.0f, 60.0f)]
        public float InitialPitch = 38.0f;
        [Tooltip(
            "Extra framing padding used for the sprays, which reach away " +
            "from the plate toward the right hand.")]
        [Min(0.0f)]
        public float SprayFocusPaddingMeters = 0.18f;

        [Header("Tool motion")]
        [Min(0.0f)]
        public float ToolSurfaceOffset = 0.0015f;
        [Tooltip(
            "Height of the spray nozzle above the plate while coating; " +
            "about half of the spray can height.")]
        [Min(0.0f)]
        public float SpraySurfaceOffset = 0.11f;
        [Min(0.0f)]
        public float RagSurfaceOffset = 0.001f;
        [Min(0.0f)]
        public float SeparatorSurfaceOffset = 0.0015f;
        [Min(0.0f)]
        public float ToolPositionSharpness = 24.0f;
        [Min(0.0f)]
        public float ToolRotationSharpness = 12.0f;
        [Tooltip(
            "How far the spray can is tipped head-down from vertical while " +
            "coating. The nozzle is kept pointed down at the plate.")]
        [Range(0.0f, 89.0f)]
        public float SprayHeadDownDegrees = 60.0f;
        [Tooltip(
            "How far the separator blade handle is raised above the plate.")]
        [Range(0.0f, 60.0f)]
        public float SeparatorInclineDegrees = 15.0f;
        [Min(0.0f)]
        public float SprayAnimationRadius = 0.006f;
        [Min(0.0f)]
        public float SprayAnimationSpeed = 16.0f;
        [Min(0.0f)]
        public float RagAnimationRadius = 0.007f;
        [Min(0.0f)]
        public float RagAnimationSpeed = 9.0f;
        [Min(0.0f)]
        public float SeparatorAnimationDistance = 0.004f;
        [Min(0.0f)]
        public float SeparatorAnimationSpeed = 12.0f;

        [Header("Coverage brushes")]
        [Min(0.001f)]
        public float AdhesiveBrushRadius = 0.027f;
        [Min(0.001f)]
        public float CleaningBrushRadius = 0.030f;
        [Min(0.001f)]
        public float RagBrushRadius = 0.043f;
        [Min(0.001f)]
        public float SeparatorBrushRadius = 0.012f;

        [Header("Raycast")]
        public LayerMask ObjectToPrintLayer;

        [Header("Completion")]
        [Min(0.0f)]
        public float CompletionDelaySeconds = 0.35f;

        private GameStateItemApply state;
        private ItemDataHolder tool;
        private ItemApplyKind kind;
        private Printer printer;
        private PrintedObjectDataHolder printedObject;
        private PrintPlateTreatmentState plateTreatment;
        private PrintBedAnchor anchor;

        private InputReader input;
        private PostProcessCameraController cameraController;
        private Camera sourceCamera;

        private const float MaxHoverRayDistance = 5.0f;
        private const float FootProbeHeight = 0.045f;
        private const float FootProbeRadius = 0.004f;
        private const float DefaultFocusPaddingMeters = 0.08f;
        private static readonly int PlacementStatePropertyId =
            Shader.PropertyToID("_placement_state");

        private GameObject toolObject;
        private ItemGhostDataHolder toolPlacementGhost;
        private bool toolPlacementGhostWasActive;
        private Transform toolPlacementGhostOriginalParent;
        private Vector3 toolPlacementGhostOriginalLocalPosition;
        private Quaternion toolPlacementGhostOriginalLocalRotation;
        private Vector3 toolPlacementGhostOriginalLocalScale;
        private MaterialPropertyBlock toolPlacementGhostProperties;
        private Transform toolOriginalParent;
        private Vector3 toolOriginalLocalPosition;
        private Quaternion toolOriginalLocalRotation;
        private Vector3 toolOriginalLocalScale;
        private bool toolOriginalActive;
        private Collider[] toolColliders;
        private bool[] toolColliderStates;
        private Rigidbody toolRigidbody;
        private bool toolRigidbodyWasKinematic;

        private readonly PrintUnstickSurface unstickSurface =
            new PrintUnstickSurface();
        private readonly ItemApplyToolWear toolWear =
            new ItemApplyToolWear();
        private SprayMistEffect sprayMist;

        private float toolReach = 0.1f;
        private float toolReachUp = 0.1f;
        private Vector3 toolNozzleOffset = new Vector3(0.0f, 0.2f, 0.02f);
        private Vector3 smoothedToolPosition;
        private Quaternion smoothedToolRotation;
        private bool hasToolPose;
        private Vector3 hoverPoint;
        private Vector3 hoverNormal = Vector3.up;
        private bool hasHover;
        private bool hasStroke;
        private bool isSeparatorPlacementWrong;
        private Vector3 strokeStart;
        private Vector2 pointerPosition;
        private bool isActive;
        private bool isApplying;
        private bool isOrbiting;
        private bool isTransitioning;
        private float completionStartedAt = -1.0f;

        private void Awake()
        {
            Instance = this;
            toolPlacementGhostProperties = new MaterialPropertyBlock();
            ResolveLayers();
        }

        private void OnDestroy()
        {
            End();

            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void OnDisable()
        {
            End();
        }

        private void Update()
        {
            if (!isActive)
            {
                return;
            }

            UpdatePointerFallback();
            UpdateHover();
            UpdateCompletion();
        }

        public void Begin(GameStateItemApply itemApplyState)
        {
            End();

            if (itemApplyState == null ||
                itemApplyState.Tool == null)
            {
                return;
            }

            state = itemApplyState;
            tool = itemApplyState.Tool;
            printer = itemApplyState.Printer;
            printedObject = itemApplyState.PrintedObject;
            kind = ItemApplyToolUtility.GetKind(tool);

            if (kind == ItemApplyKind.None)
            {
                ClearState();
                return;
            }

            if (kind == ItemApplyKind.SeparatorBlade)
            {
                if (printedObject == null || !printedObject.IsStuck)
                {
                    ClearState();
                    return;
                }

                printer = printedObject.Printer;
                anchor = printer != null
                    ? printer.ResolvedBedAnchor
                    : null;
            }
            else
            {
                plateTreatment = itemApplyState.PlateTreatment;

                if (plateTreatment == null && printer != null)
                {
                    plateTreatment =
                        printer.GetOrCreatePlateTreatmentState();
                }

                if (plateTreatment == null)
                {
                    ClearState();
                    return;
                }

                anchor = plateTreatment.GetSurfaceAnchor();

                if (anchor == null)
                {
                    ClearState();
                    return;
                }

                string blockReason =
                    ItemApplyToolUtility.GetPlateBlockReason(
                        kind,
                        printer,
                        plateTreatment,
                        printer != null
                            ? printer.GetBedPrintedObject()
                            : null);

                if (!string.IsNullOrEmpty(blockReason))
                {
                    ClearState();
                    return;
                }
            }

            if (anchor == null)
            {
                ClearState();
                return;
            }

            GameStateManager manager = GameStateManager.Instance;

            if (manager == null)
            {
                ClearState();
                return;
            }

            input = manager.InputReader;
            sourceCamera = ResolveSourceCamera(manager);
            pointerPosition = Mouse.current != null
                ? Mouse.current.position.ReadValue()
                : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

            toolWear.Begin(
                tool,
                kind == ItemApplyKind.SeparatorBlade
                    ? printedObject
                    : null);

            CaptureAndPrepareTool();

            if (kind == ItemApplyKind.SeparatorBlade)
            {
                unstickSurface.Begin(printedObject);
            }

            if (kind == ItemApplyKind.AdhesiveSpray ||
                kind == ItemApplyKind.CleaningSpray)
            {
                sprayMist = new SprayMistEffect(transform);
            }

            CreateCamera();
            SubscribeInput();
            isActive = true;
        }

        public void End()
        {
            if (!isActive &&
                state == null &&
                toolObject == null)
            {
                return;
            }

            UnsubscribeInput();

            isActive = false;
            isApplying = false;
            isOrbiting = false;
            isTransitioning = false;
            completionStartedAt = -1.0f;

            sprayMist?.Dispose();
            sprayMist = null;
            unstickSurface.End();
            toolWear.End();
            RestoreToolPresentation();
            cameraController?.End();
            cameraController = null;

            ClearState();
        }

        private void ClearState()
        {
            state = null;
            tool = null;
            kind = ItemApplyKind.None;
            printer = null;
            printedObject = null;
            plateTreatment = null;
            anchor = null;
            input = null;
            sourceCamera = null;
            hasHover = false;
            hasStroke = false;
            hasToolPose = false;
            isSeparatorPlacementWrong = false;
            toolReach = 0.1f;
            toolReachUp = 0.1f;
            toolNozzleOffset = new Vector3(0.0f, 0.2f, 0.02f);
        }

        private static Camera ResolveSourceCamera(GameStateManager manager)
        {
            if (manager == null)
            {
                return Camera.main;
            }

            DeviceFocusController focus = manager.DeviceController != null
                ? manager.DeviceController.FocusController
                : null;

            if (focus != null && focus.EventCamera != null)
            {
                return focus.EventCamera;
            }

            if (manager.PlayerController != null &&
                manager.PlayerController.Look != null &&
                manager.PlayerController.Look.PlayerCamera != null)
            {
                return manager.PlayerController.Look.PlayerCamera
                    .GetComponent<Camera>();
            }

            return Camera.main;
        }

        private void CreateCamera()
        {
            cameraController = GetComponent<PostProcessCameraController>();

            if (cameraController == null)
            {
                cameraController = gameObject.AddComponent<
                    PostProcessCameraController>();
            }

            cameraController.FieldOfView = FieldOfView;
            cameraController.InitialPitch = InitialPitch;
            cameraController.MinPitch = MinPitch;
            cameraController.MaxPitch = MaxPitch;
            cameraController.OrbitSensitivity = OrbitSensitivity;
            cameraController.ZoomSensitivity = ZoomSensitivity;
            cameraController.MinZoomDistanceFactor = MinZoomDistanceFactor;
            cameraController.MaxZoomDistanceFactor = MaxZoomDistanceFactor;
            cameraController.EnableDepthOfField = true;
            bool isSpray = kind == ItemApplyKind.AdhesiveSpray ||
                kind == ItemApplyKind.CleaningSpray;
            cameraController.FocusPaddingMeters = isSpray
                ? SprayFocusPaddingMeters
                : DefaultFocusPaddingMeters;

            Transform target;
            Bounds bounds;

            if (kind == ItemApplyKind.SeparatorBlade &&
                printedObject != null)
            {
                target = printedObject.transform;
                bounds = PostProcessBoundsUtility.CalculateWorldBounds(
                    printedObject.gameObject,
                    0.05f);
            }
            else
            {
                target = anchor.transform;
                Vector2 plateSize = anchor.PlateSize;
                bool hasPlateSize =
                    plateSize.x > 0.001f && plateSize.y > 0.001f;
                Vector3 size = hasPlateSize
                    ? new Vector3(plateSize.x, 0.035f, plateSize.y)
                    : new Vector3(0.25f, 0.035f, 0.21f);
                bounds = new Bounds(anchor.SurfacePosition, size);
            }

            Vector3 viewPosition = sourceCamera != null
                ? sourceCamera.transform.position
                : bounds.center + Vector3.up;

            cameraController.Begin(target, bounds, viewPosition);
            cameraController.SetFocusTool(toolObject);
        }

        private void CaptureAndPrepareTool()
        {
            toolObject = tool != null ? tool.gameObject : null;

            if (toolObject == null)
            {
                return;
            }

            toolOriginalParent = toolObject.transform.parent;
            toolOriginalLocalPosition = toolObject.transform.localPosition;
            toolOriginalLocalRotation = toolObject.transform.localRotation;
            toolOriginalLocalScale = toolObject.transform.localScale;
            toolOriginalActive = toolObject.activeSelf;

            toolColliders = toolObject.GetComponentsInChildren<Collider>(true);
            toolColliderStates = new bool[toolColliders.Length];

            for (int index = 0; index < toolColliders.Length; index++)
            {
                toolColliderStates[index] = toolColliders[index] != null &&
                    toolColliders[index].enabled;
            }

            toolRigidbody = toolObject.GetComponentInChildren<Rigidbody>(true);

            if (toolRigidbody != null)
            {
                toolRigidbodyWasKinematic = toolRigidbody.isKinematic;
            }

            if (tool.TryGetGhostInstance(
                    ItemGhostType.Placement,
                    out ItemGhostDataHolder ghost) &&
                ghost != null)
            {
                toolPlacementGhost = ghost;
                toolPlacementGhostWasActive = ghost.gameObject.activeSelf;
                toolPlacementGhostOriginalParent = ghost.transform.parent;
                toolPlacementGhostOriginalLocalPosition =
                    ghost.transform.localPosition;
                toolPlacementGhostOriginalLocalRotation =
                    ghost.transform.localRotation;
                toolPlacementGhostOriginalLocalScale =
                    ghost.transform.localScale;
                ghost.gameObject.SetActive(false);
            }

            toolObject.transform.SetParent(null, true);
            toolObject.SetActive(true);

            for (int index = 0; index < toolColliders.Length; index++)
            {
                if (toolColliders[index] != null)
                {
                    toolColliders[index].enabled = false;
                }
            }

            if (toolRigidbody != null)
            {
                toolRigidbody.isKinematic = true;
            }

            CacheToolReach();
            toolObject.SetActive(false);
        }

        private void RestoreToolPresentation()
        {
            if (toolObject == null)
            {
                return;
            }

            toolObject.SetActive(false);

            if (toolOriginalParent != null)
            {
                toolObject.transform.SetParent(toolOriginalParent, false);
            }
            else
            {
                toolObject.transform.SetParent(null, false);
            }

            toolObject.transform.localPosition = toolOriginalLocalPosition;
            toolObject.transform.localRotation = toolOriginalLocalRotation;
            toolObject.transform.localScale = toolOriginalLocalScale;

            if (toolColliders != null && toolColliderStates != null)
            {
                for (int index = 0; index < toolColliders.Length; index++)
                {
                    if (toolColliders[index] != null)
                    {
                        toolColliders[index].enabled =
                            toolColliderStates[index];
                    }
                }
            }

            if (toolRigidbody != null)
            {
                toolRigidbody.isKinematic = toolRigidbodyWasKinematic;
            }

            if (toolPlacementGhost != null)
            {
                toolPlacementGhost.gameObject.SetActive(false);
                toolPlacementGhost.transform.SetParent(
                    toolPlacementGhostOriginalParent,
                    false);
                toolPlacementGhost.transform.localPosition =
                    toolPlacementGhostOriginalLocalPosition;
                toolPlacementGhost.transform.localRotation =
                    toolPlacementGhostOriginalLocalRotation;
                toolPlacementGhost.transform.localScale =
                    toolPlacementGhostOriginalLocalScale;
                toolPlacementGhost.gameObject.SetActive(
                    toolPlacementGhostWasActive);
            }

            toolObject.SetActive(toolOriginalActive);
            toolObject = null;
            toolPlacementGhost = null;
            toolPlacementGhostOriginalParent = null;
            toolColliders = null;
            toolColliderStates = null;
            toolRigidbody = null;
        }

        private void CacheToolReach()
        {
            toolReach = 0.1f;
            toolReachUp = 0.1f;

            if (toolObject == null)
            {
                return;
            }

            MeshFilter[] filters =
                toolObject.GetComponentsInChildren<MeshFilter>(true);
            Matrix4x4 worldToRoot = toolObject.transform.worldToLocalMatrix;
            Bounds localBounds = default;
            Bounds capBounds = default;
            bool hasBounds = false;
            bool hasCapBounds = false;

            for (int filterIndex = 0;
                filterIndex < filters.Length;
                filterIndex++)
            {
                MeshFilter filter = filters[filterIndex];

                if (filter == null || filter.sharedMesh == null)
                {
                    continue;
                }

                Matrix4x4 toRoot = worldToRoot *
                    filter.transform.localToWorldMatrix;
                Bounds meshBounds = filter.sharedMesh.bounds;
                Vector3 center = meshBounds.center;
                Vector3 extents = meshBounds.extents;
                bool isCap = filter.name == "cap";

                for (int cornerIndex = 0; cornerIndex < 8; cornerIndex++)
                {
                    Vector3 corner = center + new Vector3(
                        (cornerIndex & 1) == 0 ? -extents.x : extents.x,
                        (cornerIndex & 2) == 0 ? -extents.y : extents.y,
                        (cornerIndex & 4) == 0 ? -extents.z : extents.z);
                    Vector3 localCorner = toRoot.MultiplyPoint3x4(corner);

                    if (!hasBounds)
                    {
                        localBounds = new Bounds(localCorner, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        localBounds.Encapsulate(localCorner);
                    }

                    if (isCap)
                    {
                        if (!hasCapBounds)
                        {
                            capBounds = new Bounds(
                                localCorner,
                                Vector3.zero);
                            hasCapBounds = true;
                        }
                        else
                        {
                            capBounds.Encapsulate(localCorner);
                        }
                    }
                }
            }

            if (hasBounds)
            {
                toolReach = Mathf.Max(0.01f, localBounds.max.z);
                toolReachUp = Mathf.Max(0.01f, localBounds.max.y);
            }

            toolNozzleOffset = hasCapBounds
                ? new Vector3(
                    0.0f,
                    capBounds.center.y,
                    capBounds.max.z)
                : new Vector3(0.0f, toolReachUp, toolReach);
        }

        private void SubscribeInput()
        {
            if (input == null)
            {
                return;
            }

            input.OnInitiateApplyItemEvent += SetApplying;
            input.OnInitiateApplyCameraRotationEvent += SetOrbiting;
            input.OnRotateApplyCameraEvent += HandleOrbit;
            input.OnZoomApplyCameraEvent += HandleZoom;
            input.OnMoveApplyToolEvent += HandlePointer;
        }

        private void UnsubscribeInput()
        {
            if (input == null)
            {
                return;
            }

            input.OnInitiateApplyItemEvent -= SetApplying;
            input.OnInitiateApplyCameraRotationEvent -= SetOrbiting;
            input.OnRotateApplyCameraEvent -= HandleOrbit;
            input.OnZoomApplyCameraEvent -= HandleZoom;
            input.OnMoveApplyToolEvent -= HandlePointer;
        }

        private void SetApplying(bool value)
        {
            if (!isActive)
            {
                return;
            }

            isApplying = value;

            if (!value)
            {
                hasStroke = false;
                sprayMist?.SetEmitting(false);
            }
        }

        private void SetOrbiting(bool value)
        {
            isOrbiting = value;
        }

        private void HandleOrbit(Vector2 delta)
        {
            if (isOrbiting)
            {
                cameraController?.Orbit(delta);
            }
        }

        private void HandleZoom(float delta)
        {
            cameraController?.Zoom(delta);
        }

        private void HandlePointer(Vector2 pointer)
        {
            pointerPosition = pointer;
        }

        private void UpdatePointerFallback()
        {
            if (Mouse.current == null)
            {
                return;
            }

            pointerPosition = Mouse.current.position.ReadValue();
        }

        private void UpdateHover()
        {
            if (!TryGetPointerRay(out Ray ray))
            {
                ClearHover();
                return;
            }

            Plane platePlane = new Plane(
                anchor.transform.up,
                anchor.SurfacePosition +
                    anchor.transform.up * 0.0002f);

            if (!platePlane.Raycast(ray, out float enter) || enter < 0.0f)
            {
                ClearHover();
                return;
            }

            Vector3 worldPoint = ray.GetPoint(enter);

            hoverNormal = anchor.transform.up;

            bool isOverPlate = IsPointOverPlate(worldPoint);
            bool isSeparator = kind == ItemApplyKind.SeparatorBlade;
            bool isNearFoot = isSeparator &&
                IsNearUnstickPoint(
                    worldPoint,
                    SeparatorBrushRadius * 1.5f);
            bool isSeparatorAllowed = !isSeparator ||
                isNearFoot ||
                !IsInsidePrintedObject(worldPoint);
            Vector3 objectPoint = default;
            bool hasObjectHit = isSeparator &&
                TryGetPrintedObjectHoverPoint(ray, out objectPoint);
            bool isOnObjectAboveFoot = hasObjectHit &&
                !isNearFoot &&
                Vector3.Dot(
                    objectPoint - anchor.SurfacePosition,
                    hoverNormal) > 0.012f;

            if (isSeparator &&
                (!isOverPlate ||
                 !isSeparatorAllowed ||
                 isOnObjectAboveFoot))
            {
                // Never make the separator vanish just because the pointer is
                // over the print or off the plate. Show the placement ghost in
                // its wrong state instead, preferably on the actual object
                // surface so it stays readable.
                isSeparatorPlacementWrong = true;
                hasHover = true;
                hasStroke = false;

                Vector3 ghostPoint = hasObjectHit
                    ? objectPoint
                    : worldPoint;
                hoverPoint = ghostPoint +
                    hoverNormal * SeparatorSurfaceOffset;
                sprayMist?.SetEmitting(false);
                PositionTool();
                return;
            }

            isSeparatorPlacementWrong = false;

            if (!isOverPlate)
            {
                ClearHover();
                return;
            }

            float surfaceOffset = kind switch
            {
                ItemApplyKind.AdhesiveSpray => SpraySurfaceOffset,
                ItemApplyKind.CleaningSpray => SpraySurfaceOffset,
                ItemApplyKind.Rag => RagSurfaceOffset,
                ItemApplyKind.SeparatorBlade => SeparatorSurfaceOffset,
                _ => ToolSurfaceOffset,
            };
            hoverPoint = worldPoint + hoverNormal * surfaceOffset;
            hasHover = true;

            PositionTool();

            if (isApplying)
            {
                ApplyAtHover(worldPoint);
            }
            else
            {
                hasStroke = false;
                sprayMist?.SetEmitting(false);
            }

            UpdateSprayMist();
        }

        private bool TryGetPrintedObjectHoverPoint(
            Ray ray,
            out Vector3 point)
        {
            point = default;

            if (printedObject == null ||
                ObjectToPrintLayer.value == 0)
            {
                return false;
            }

            RaycastHit[] hits = Physics.RaycastAll(
                ray,
                MaxHoverRayDistance,
                ObjectToPrintLayer,
                QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;

            for (int index = 0; index < hits.Length; index++)
            {
                RaycastHit hit = hits[index];

                if (hit.collider == null ||
                    hit.distance >= nearest ||
                    hit.collider.GetComponentInParent<
                        PrintedObjectDataHolder>() != printedObject)
                {
                    continue;
                }

                nearest = hit.distance;
                point = hit.point;
            }

            return nearest < float.MaxValue;
        }

        private bool IsPointOverPlate(Vector3 worldPoint)
        {
            Vector3 local = anchor.transform.InverseTransformPoint(worldPoint);
            Vector2 size = anchor.PlateSize;
            float halfWidth = Mathf.Max(0.001f, size.x * 0.5f);
            float halfDepth = Mathf.Max(0.001f, size.y * 0.5f);

            return Mathf.Abs(local.x) <= halfWidth &&
                Mathf.Abs(local.z) <= halfDepth;
        }

        private bool IsNearUnstickPoint(
            Vector3 worldPoint,
            float distance)
        {
            if (printedObject == null ||
                distance <= 0.0f)
            {
                return false;
            }

            float sqrDistance = distance * distance;
            Transform targetTransform = printedObject.transform;

            for (int index = 0;
                index < printedObject.UnstickPoints.Count;
                index++)
            {
                PrintUnstickPointState point =
                    printedObject.UnstickPoints[index];

                // Keep the foot region valid even after its point has been
                // unstuck, so the blade does not turn into a ghost just
                // because progress was made there.
                Vector3 pointWorld =
                    targetTransform.TransformPoint(point.LocalPosition);

                if ((pointWorld - worldPoint).sqrMagnitude <= sqrDistance)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsInsidePrintedObject(Vector3 worldPoint)
        {
            if (printedObject == null ||
                ObjectToPrintLayer.value == 0)
            {
                return false;
            }

            // Probe the actual geometry near the plate instead of treating the
            // whole rectangular mesh bounds as solid. This keeps the separator
            // consistent across legs, cut-outs and overhangs while still
            // catching points that sit inside a part touching the plate.
            Vector3 origin = worldPoint +
                hoverNormal * (FootProbeRadius + 0.0005f);
            RaycastHit[] hits = Physics.SphereCastAll(
                origin,
                FootProbeRadius,
                hoverNormal,
                FootProbeHeight,
                ObjectToPrintLayer,
                QueryTriggerInteraction.Ignore);

            for (int index = 0; index < hits.Length; index++)
            {
                if (hits[index].collider != null &&
                    hits[index].collider.GetComponentInParent<
                        PrintedObjectDataHolder>() == printedObject)
                {
                    return true;
                }
            }

            return false;
        }

        private void ResolveLayers()
        {
            if (ObjectToPrintLayer.value == 0)
            {
                int layer = LayerMask.NameToLayer("object_to_print");

                if (layer >= 0)
                {
                    ObjectToPrintLayer = 1 << layer;
                }
            }
        }

        private bool TryGetPointerRay(out Ray ray)
        {
            ray = default;

            Camera eventCamera = cameraController != null
                ? cameraController.EventCamera
                : sourceCamera;

            if (eventCamera == null)
            {
                return false;
            }

            ray = eventCamera.ScreenPointToRay(pointerPosition);
            return true;
        }

        private void ApplyAtHover(Vector3 worldPoint)
        {
            if (toolWear.IsWornOut ||
                isSeparatorPlacementWrong)
            {
                sprayMist?.SetEmitting(false);
                return;
            }

            float changed = 0.0f;
            float radius = kind switch
            {
                ItemApplyKind.AdhesiveSpray => AdhesiveBrushRadius,
                ItemApplyKind.CleaningSpray => CleaningBrushRadius,
                ItemApplyKind.Rag => RagBrushRadius,
                _ => 0.0f,
            };

            if (kind == ItemApplyKind.SeparatorBlade)
            {
                int removed = unstickSurface.TryUnstick(
                    worldPoint,
                    SeparatorBrushRadius,
                    out _);

                if (removed > 0 &&
                    printedObject != null &&
                    printedObject.UnstickPointCount > 0)
                {
                    toolWear.ApplyWork(
                        removed /
                        (float)printedObject.UnstickPointCount);
                }

                return;
            }

            if (kind == ItemApplyKind.AdhesiveSpray)
            {
                changed = hasStroke
                    ? plateTreatment.ApplyAdhesiveStroke(
                        strokeStart,
                        worldPoint,
                        radius)
                    : plateTreatment.ApplyAdhesive(worldPoint, radius);
            }
            else if (kind == ItemApplyKind.CleaningSpray)
            {
                changed = hasStroke
                    ? plateTreatment.ApplyCleaningStroke(
                        strokeStart,
                        worldPoint,
                        radius)
                    : plateTreatment.ApplyCleaning(worldPoint, radius);
            }
            else if (kind == ItemApplyKind.Rag)
            {
                changed = hasStroke
                    ? plateTreatment.ApplyRagStroke(
                        strokeStart,
                        worldPoint,
                        radius)
                    : plateTreatment.ApplyRag(worldPoint, radius);
            }

            strokeStart = worldPoint;
            hasStroke = true;

            if (changed > 0.0f)
            {
                toolWear.ApplyWork(changed);
            }
        }

        private void PositionTool()
        {
            if (toolObject == null || !hasHover)
            {
                return;
            }

            Camera eventCamera = cameraController != null
                ? cameraController.EventCamera
                : sourceCamera;
            Vector3 viewForward = eventCamera != null
                ? eventCamera.transform.forward
                : anchor.transform.forward;
            Vector3 forward = Vector3.ProjectOnPlane(
                viewForward,
                hoverNormal);

            if (forward.sqrMagnitude <= 0.0001f)
            {
                forward = Vector3.ProjectOnPlane(
                    anchor.transform.forward,
                    hoverNormal);
            }

            if (forward.sqrMagnitude <= 0.0001f)
            {
                forward = Vector3.Cross(
                    hoverNormal,
                    anchor.transform.right);
            }

            forward.Normalize();

            Vector3 toolForward = kind == ItemApplyKind.SeparatorBlade
                ? ResolveSeparatorForward(forward)
                : forward;

            Vector3 basePosition;
            Quaternion baseRotation;

            if (kind == ItemApplyKind.Rag)
            {
                baseRotation = Quaternion.LookRotation(forward, hoverNormal);
                basePosition = hoverPoint;
            }
            else if (kind == ItemApplyKind.SeparatorBlade)
            {
                float incline = Mathf.Clamp(
                    SeparatorInclineDegrees,
                    0.0f,
                    89.0f);
                float tiltFromVertical = 90.0f - incline;
                Vector3 tiltAxis = Vector3.Cross(
                    -hoverNormal,
                    toolForward);

                if (tiltAxis.sqrMagnitude <= 0.0001f)
                {
                    tiltAxis = Vector3.Cross(
                        anchor.transform.right,
                        -hoverNormal);
                }

                if (tiltAxis.sqrMagnitude <= 0.0001f)
                {
                    tiltAxis = Vector3.Cross(
                        Vector3.right,
                        -hoverNormal);
                }

                tiltAxis.Normalize();
                Vector3 toolDirection = Quaternion.AngleAxis(
                    tiltFromVertical,
                    tiltAxis) * -hoverNormal;

                // The blade approaches from the plate side and points at the
                // print, so its handle ends up on the cursor side of the
                // object. Only a small part of the handle is raised above the
                // plate, keeping the blade close to the surface.
                baseRotation = Quaternion.LookRotation(
                    toolDirection,
                    hoverNormal);
                basePosition = hoverPoint -
                    toolDirection * toolReach;
            }
            else
            {
                Vector3 viewRight = eventCamera != null
                    ? eventCamera.transform.right
                    : anchor.transform.right;
                Vector3 handSide = Vector3.ProjectOnPlane(
                    viewRight,
                    hoverNormal);

                if (handSide.sqrMagnitude <= 0.0001f)
                {
                    handSide = Vector3.ProjectOnPlane(
                        anchor.transform.right,
                        hoverNormal);
                }

                if (handSide.sqrMagnitude <= 0.0001f)
                {
                    handSide = Vector3.Cross(-hoverNormal, forward);
                }

                handSide.Normalize();

                // Hold the can like a right-handed user: the body rises to
                // the right while the head tips down toward the plate. Local
                // +Y is the bottle axis, and local +Z is the spray nose, so
                // the nose points down at the plate instead of at the player.
                float headDown = Mathf.Clamp(
                    SprayHeadDownDegrees,
                    0.0f,
                    89.0f) * Mathf.Deg2Rad;
                Vector3 bottleAxis = (
                    -handSide * Mathf.Sin(headDown) -
                    hoverNormal * Mathf.Cos(headDown)).normalized;
                Vector3 nozzleDirection = Vector3.ProjectOnPlane(
                    -hoverNormal,
                    bottleAxis);

                if (nozzleDirection.sqrMagnitude <= 0.0001f)
                {
                    nozzleDirection = Vector3.Cross(
                        bottleAxis,
                        handSide);
                }

                if (nozzleDirection.sqrMagnitude <= 0.0001f)
                {
                    nozzleDirection = Vector3.Cross(
                        bottleAxis,
                        forward);
                }

                nozzleDirection.Normalize();
                baseRotation = Quaternion.LookRotation(
                    nozzleDirection,
                    bottleAxis);
                basePosition = hoverPoint -
                    baseRotation * toolNozzleOffset;
            }

            bool isGhostVisible = toolPlacementGhost != null &&
                toolPlacementGhost.gameObject.activeSelf;

            if (!hasToolPose ||
                (!toolObject.activeSelf && !isGhostVisible))
            {
                smoothedToolPosition = basePosition;
                smoothedToolRotation = baseRotation;
                hasToolPose = true;
            }
            else
            {
                float positionBlend = GetSmoothingFactor(
                    ToolPositionSharpness);
                float rotationBlend = GetSmoothingFactor(
                    ToolRotationSharpness);
                smoothedToolPosition = Vector3.Lerp(
                    smoothedToolPosition,
                    basePosition,
                    positionBlend);
                smoothedToolRotation = Quaternion.Slerp(
                    smoothedToolRotation,
                    baseRotation,
                    rotationBlend);
            }

            Vector3 position = smoothedToolPosition;
            Quaternion rotation = smoothedToolRotation;

            if (kind == ItemApplyKind.SeparatorBlade &&
                isSeparatorPlacementWrong &&
                toolPlacementGhost != null)
            {
                toolObject.SetActive(false);
                ShowPlacementGhost(position, rotation);
                return;
            }

            HidePlacementGhost();
            ApplyToolMotion(ref position, ref rotation, toolForward);

            toolObject.transform.SetPositionAndRotation(position, rotation);
            toolObject.SetActive(true);
        }

        private void ShowPlacementGhost(
            Vector3 position,
            Quaternion rotation)
        {
            if (toolPlacementGhost == null)
            {
                return;
            }

            GameObject ghostObject = toolPlacementGhost.gameObject;
            ghostObject.transform.SetParent(null, true);
            ghostObject.transform.SetPositionAndRotation(position, rotation);
            ghostObject.transform.localScale =
                toolObject.transform.lossyScale;
            ghostObject.SetActive(true);

            toolPlacementGhostProperties.SetFloat(
                PlacementStatePropertyId,
                1.0f);
            Renderer[] renderers =
                ghostObject.GetComponentsInChildren<Renderer>(true);

            for (int index = 0; index < renderers.Length; index++)
            {
                if (renderers[index] != null)
                {
                    renderers[index].SetPropertyBlock(
                        toolPlacementGhostProperties);
                }
            }
        }

        private void HidePlacementGhost()
        {
            if (toolPlacementGhost != null &&
                toolPlacementGhost.gameObject.activeSelf)
            {
                toolPlacementGhost.gameObject.SetActive(false);
            }
        }

        private Vector3 ResolveSeparatorForward(Vector3 fallback)
        {
            if (printedObject == null)
            {
                return fallback;
            }

            Vector3 objectCenter;

            if (printedObject.MeshData != null &&
                printedObject.MeshData.IsValid)
            {
                objectCenter = printedObject.transform.TransformPoint(
                    printedObject.MeshData.LocalBounds.center);
            }
            else
            {
                objectCenter = printedObject.transform.position;
            }

            Vector3 direction = Vector3.ProjectOnPlane(
                objectCenter - hoverPoint,
                hoverNormal);

            return direction.sqrMagnitude > 0.000001f
                ? direction.normalized
                : fallback;
        }

        private void ApplyToolMotion(
            ref Vector3 position,
            ref Quaternion rotation,
            Vector3 forward)
        {
            if (!isApplying)
            {
                return;
            }

            float phase = Time.unscaledTime;

            if (kind == ItemApplyKind.Rag)
            {
                Vector3 sideways = Vector3.Cross(hoverNormal, forward);

                if (sideways.sqrMagnitude <= 0.0001f)
                {
                    sideways = Vector3.Cross(
                        hoverNormal,
                        anchor.transform.right);
                }

                sideways.Normalize();
                position += sideways *
                        (Mathf.Cos(phase * RagAnimationSpeed) *
                         RagAnimationRadius) +
                    forward *
                        (Mathf.Sin(phase * RagAnimationSpeed * 2.0f) *
                         RagAnimationRadius * 0.45f);
                rotation *= Quaternion.AngleAxis(
                    Mathf.Sin(phase * RagAnimationSpeed) * 6.0f,
                    hoverNormal);
                return;
            }

            if (kind == ItemApplyKind.SeparatorBlade)
            {
                Vector3 side = Vector3.Cross(hoverNormal, forward);

                if (side.sqrMagnitude <= 0.0001f)
                {
                    side = Vector3.Cross(
                        hoverNormal,
                        anchor.transform.right);
                }

                side.Normalize();
                position += forward *
                    (Mathf.Sin(phase * SeparatorAnimationSpeed) *
                     SeparatorAnimationDistance);
                rotation *= Quaternion.AngleAxis(
                    Mathf.Sin(phase * SeparatorAnimationSpeed) * 8.0f,
                    side);
                return;
            }

            if (kind == ItemApplyKind.AdhesiveSpray ||
                kind == ItemApplyKind.CleaningSpray)
            {
                Vector3 sideways = Vector3.Cross(hoverNormal, forward);

                if (sideways.sqrMagnitude <= 0.0001f)
                {
                    sideways = Vector3.Cross(
                        hoverNormal,
                        anchor.transform.right);
                }

                sideways.Normalize();
                position += sideways *
                    (Mathf.Cos(phase * SprayAnimationSpeed) *
                     SprayAnimationRadius);
                rotation *= Quaternion.AngleAxis(
                    Mathf.Sin(phase * SprayAnimationSpeed) * 5.0f,
                    forward);
            }
        }

        private void UpdateSprayMist()
        {
            if (sprayMist == null)
            {
                return;
            }

            if (!isApplying || !hasHover || toolWear.IsWornOut)
            {
                sprayMist.Hide();
                return;
            }

            Vector3 nozzleTip = smoothedToolPosition +
                smoothedToolRotation * toolNozzleOffset;
            Vector3 direction = smoothedToolRotation * Vector3.forward;
            sprayMist.SetPose(nozzleTip, direction);
            sprayMist.SetEmitting(true);
        }

        private void ClearHover()
        {
            hasHover = false;
            hasStroke = false;
            isSeparatorPlacementWrong = false;
            HidePlacementGhost();

            if (toolObject != null)
            {
                toolObject.SetActive(false);
            }

            sprayMist?.Hide();
        }

        private void UpdateCompletion()
        {
            if (isTransitioning)
            {
                return;
            }

            bool isComplete = kind switch
            {
                ItemApplyKind.AdhesiveSpray =>
                    plateTreatment != null &&
                    plateTreatment.IsAdhesiveComplete,
                ItemApplyKind.CleaningSpray =>
                    plateTreatment != null &&
                    plateTreatment.IsCleaningComplete,
                ItemApplyKind.Rag =>
                    plateTreatment != null &&
                    plateTreatment.IsClean,
                ItemApplyKind.SeparatorBlade =>
                    printedObject != null &&
                    printedObject.IsUnstuck,
                _ => false,
            };

            if (!isComplete)
            {
                completionStartedAt = -1.0f;
                return;
            }

            if (completionStartedAt < 0.0f)
            {
                completionStartedAt = Time.unscaledTime;
                isApplying = false;
                sprayMist?.Hide();
                return;
            }

            if (Time.unscaledTime - completionStartedAt <
                CompletionDelaySeconds)
            {
                return;
            }

            isTransitioning = true;
            state?.Cancel();
        }

        private static float GetSmoothingFactor(float sharpness)
        {
            if (sharpness <= 0.0f)
            {
                return 1.0f;
            }

            return 1.0f - Mathf.Exp(
                -sharpness * Time.unscaledDeltaTime);
        }
    }
}
