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
        [Min(0.0f)]
        public float ZoomSensitivity = 0.0004f;
        [Range(20.0f, 80.0f)]
        public float FieldOfView = 45.0f;
        [Range(-80.0f, 45.0f)]
        public float MinPitch = 8.0f;
        [Range(45.0f, 89.0f)]
        public float MaxPitch = 82.0f;
        [Range(5.0f, 60.0f)]
        public float InitialPitch = 38.0f;

        [Header("Tool motion")]
        [Min(0.0f)]
        public float ToolSurfaceOffset = 0.0015f;
        [Tooltip("Height of the spray nozzle above the plate while coating.")]
        [Min(0.0f)]
        public float SpraySurfaceOffset = 0.02f;
        [Min(0.0f)]
        public float RagSurfaceOffset = 0.001f;
        [Min(0.0f)]
        public float SeparatorSurfaceOffset = 0.0015f;
        [Min(0.0f)]
        public float ToolPositionSharpness = 24.0f;
        [Min(0.0f)]
        public float ToolRotationSharpness = 12.0f;
        [Tooltip("Tilt of the spray can away from the plate normal.")]
        [Range(0.0f, 70.0f)]
        public float SprayTiltDegrees = 38.0f;
        [Tooltip("Tilt of the separator blade away from the plate normal.")]
        [Range(0.0f, 70.0f)]
        public float SeparatorTiltDegrees = 42.0f;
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

        private GameObject toolObject;
        private ItemGhostDataHolder toolPlacementGhost;
        private bool toolPlacementGhostWasActive;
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
        private Vector3 smoothedToolPosition;
        private Quaternion smoothedToolRotation;
        private bool hasToolPose;
        private Vector3 hoverPoint;
        private Vector3 hoverNormal = Vector3.up;
        private bool hasHover;
        private bool hasStroke;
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
            toolReach = 0.1f;
            toolReachUp = 0.1f;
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
            cameraController.EnableDepthOfField = true;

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
                toolPlacementGhost.gameObject.SetActive(
                    toolPlacementGhostWasActive);
            }

            toolObject.SetActive(toolOriginalActive);
            toolObject = null;
            toolPlacementGhost = null;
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
            bool hasBounds = false;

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
                }
            }

            if (hasBounds)
            {
                toolReach = Mathf.Max(0.01f, localBounds.max.z);
                toolReachUp = Mathf.Max(0.01f, localBounds.max.y);
            }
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

            if (!IsPointOverPlate(worldPoint) ||
                (kind == ItemApplyKind.SeparatorBlade &&
                 !IsSeparatorHoverAllowed(worldPoint)))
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

        private bool IsPointOverPlate(Vector3 worldPoint)
        {
            Vector3 local = anchor.transform.InverseTransformPoint(worldPoint);
            Vector2 size = anchor.PlateSize;
            float halfWidth = Mathf.Max(0.001f, size.x * 0.5f);
            float halfDepth = Mathf.Max(0.001f, size.y * 0.5f);

            return Mathf.Abs(local.x) <= halfWidth &&
                Mathf.Abs(local.z) <= halfDepth;
        }

        private bool IsSeparatorHoverAllowed(Vector3 worldPoint)
        {
            if (printedObject == null)
            {
                return true;
            }

            if (IsNearUnstickPoint(
                    worldPoint,
                    SeparatorBrushRadius * 1.5f))
            {
                return true;
            }

            return !IsInsidePrintedObject(worldPoint);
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

                if (point.IsUnstuck)
                {
                    continue;
                }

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
            if (printedObject == null)
            {
                return false;
            }

            if (ObjectToPrintLayer.value != 0)
            {
                Collider[] overlaps = Physics.OverlapSphere(
                    worldPoint + hoverNormal * 0.004f,
                    0.004f,
                    ObjectToPrintLayer,
                    QueryTriggerInteraction.Ignore);

                for (int index = 0; index < overlaps.Length; index++)
                {
                    if (overlaps[index] != null &&
                        overlaps[index].GetComponentInParent<
                            PrintedObjectDataHolder>() == printedObject)
                    {
                        return true;
                    }
                }
            }

            if (printedObject.MeshData == null ||
                !printedObject.MeshData.IsValid)
            {
                return false;
            }

            Vector3 local = printedObject.transform.InverseTransformPoint(
                worldPoint);
            Bounds bounds = printedObject.MeshData.LocalBounds;

            return local.x > bounds.min.x + 0.002f &&
                local.x < bounds.max.x - 0.002f &&
                local.z > bounds.min.z + 0.002f &&
                local.z < bounds.max.z - 0.002f;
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
            if (toolWear.IsWornOut)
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
            else
            {
                float tilt = kind == ItemApplyKind.SeparatorBlade
                    ? SeparatorTiltDegrees
                    : SprayTiltDegrees;
                Vector3 tiltAxis = kind == ItemApplyKind.SeparatorBlade
                    ? Vector3.Cross(-hoverNormal, toolForward)
                    : Vector3.Cross(toolForward, -hoverNormal);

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
                    tilt,
                    tiltAxis) * -hoverNormal;

                if (kind == ItemApplyKind.SeparatorBlade)
                {
                    // The blade approaches from the plate side and points at
                    // the print, so its handle ends up on the cursor side of
                    // the object. The flat face stays on the plate normal
                    // while the handle keeps the usual raised tilt.
                    baseRotation = Quaternion.LookRotation(
                        toolDirection,
                        hoverNormal);
                    basePosition = hoverPoint -
                        toolDirection * toolReach;
                }
                else
                {
                    // The spray can's nozzle is on local +Y, so local +Y must
                    // point at the plate. Local +Z is the spray head/trigger
                    // side; keep it across the view so the can is seen in
                    // profile instead of end-on toward the player.
                    Vector3 viewRight = eventCamera != null
                        ? eventCamera.transform.right
                        : anchor.transform.right;
                    Vector3 canForward = Vector3.ProjectOnPlane(
                        viewRight,
                        toolDirection);

                    if (canForward.sqrMagnitude <= 0.0001f)
                    {
                        canForward = Vector3.ProjectOnPlane(
                            anchor.transform.right,
                            toolDirection);
                    }

                    if (canForward.sqrMagnitude <= 0.0001f)
                    {
                        canForward = Vector3.Cross(
                            toolDirection,
                            tiltAxis);
                    }

                    canForward.Normalize();
                    baseRotation = Quaternion.LookRotation(
                        canForward,
                        toolDirection);
                    basePosition = hoverPoint -
                        toolDirection * toolReachUp;
                }
            }

            if (!hasToolPose || !toolObject.activeSelf)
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
            ApplyToolMotion(ref position, ref rotation, toolForward);

            toolObject.transform.SetPositionAndRotation(position, rotation);
            toolObject.SetActive(true);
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
                smoothedToolRotation * new Vector3(0.0f, toolReachUp, 0.0f);
            Vector3 direction = smoothedToolRotation * Vector3.up;
            sprayMist.SetPose(nozzleTip, direction);
            sprayMist.SetEmitting(true);
        }

        private void ClearHover()
        {
            hasHover = false;
            hasStroke = false;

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
