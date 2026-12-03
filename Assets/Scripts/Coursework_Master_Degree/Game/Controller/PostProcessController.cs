using UnityEngine;
using UnityEngine.InputSystem;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Input;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.PostProcess;
using Coursework_Master_Degree.Items.Ghosts;
using Coursework_Master_Degree.ScriptableObjects.Items.Ghosts.Types;

namespace Coursework_Master_Degree.Game.Controller
{
    /// <summary>
    /// Drives the shared post-process state for sanding tools and the support
    /// cutting tool. One state/controller handles both families; the held tool
    /// type selects batch support cutting or surface sanding.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PostProcessController : MonoBehaviour
    {
        public static PostProcessController Instance { get; private set; }

        private static Material fallbackCutIndicatorMaterial;

        [Header("Staging")]
        [Tooltip(
            "Optional authored staging point near the window. When empty, the " +
            "object is staged in front of the player's current view.")]
        public Transform StagingAnchor;
        [Min(0.1f)]
        public float StagingDistance = 0.75f;
        public float StagingHeightOffset = -0.08f;

        [Header("Tool")]
        [Min(0.0f)]
        public float ToolSurfaceOffset = 0.002f;
        public Vector3 ToolRotationEuler;
        [Range(0.0f, 60.0f)]
        public float CuttingToolTiltDegrees = 22.0f;
        [Min(0.0f)]
        public float CuttingAnimationSpeed = 14.0f;
        [Min(0.0f)]
        public float CuttingAnimationAngleDegrees = 10.0f;
        [Min(0.0f)]
        public float CuttingAnimationDistance = 0.006f;
        [Tooltip("How quickly the nipper jaws open and close while cutting.")]
        [Min(0.0f)]
        public float CuttingNipperAnimationSpeed = 18.0f;
        [Range(0.0f, 45.0f)]
        public float CuttingNipperOpenAngleDegrees = 7.0f;

        [Header("Sanding")]
        [Tooltip("0 uses adaptive spacing based on the object size.")]
        [Min(0.0f)]
        public float SandingSpacingMeters;
        [Min(0.0005f)]
        public float SandingPointWorldDiameter = 0.0032f;
        [Min(0.0005f)]
        public float SandingBrushRadiusMeters = 0.012f;
        [Tooltip("Small circular scrub radius while the player holds the tool.")]
        [Min(0.0f)]
        public float SandingAnimationRadiusMeters = 0.004f;
        [Min(0.0f)]
        public float SandingAnimationSpeed = 8.0f;
        [Range(0.0f, 45.0f)]
        public float SandingAnimationAngleDegrees = 7.0f;
        public Material SandingPointMaterial;

        [Header("Support cutting")]
        [Min(0.005f)]
        public float SupportCutRadiusMeters = 0.02f;
        [Min(0.1f)]
        public float SupportFallLifetimeSeconds = 2.5f;
        [Min(0.02f)]
        public float CutRepeatIntervalSeconds = 0.08f;
        public Material CutIndicatorMaterial;

        [Header("Raycast")]
        public LayerMask ObjectToPrintLayer;
        public LayerMask SupportLayer;
        [Min(0.1f)]
        public float RaycastDistance = 5.0f;

        private readonly PostProcessSandingSurface sandingSurface =
            new PostProcessSandingSurface();
        private readonly PostProcessSupportCutter supportCutter =
            new PostProcessSupportCutter();

        private GameStatePostProcess state;
        private PrintedObjectDataHolder target;
        private ItemDataHolder tool;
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
        private PostProcessToolKind toolKind;
        private InputReader input;
        private PostProcessCameraController cameraController;
        private Camera sourceCamera;

        private Transform cuttingJawLeft;
        private Transform cuttingJawRight;
        private Quaternion cuttingJawLeftRotation;
        private Quaternion cuttingJawRightRotation;

        private Vector3 originalPosition;
        private Quaternion originalRotation;

        private GameObject cutIndicator;
        private Vector3 hoverPoint;
        private Vector3 hoverNormal = Vector3.up;
        private bool hasHover;
        private bool isActive;
        private bool isOrbiting;
        private bool isRotating;
        private bool isProcessing;
        private float nextCutTime;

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

            UpdateHover();
        }

        public void Begin(GameStatePostProcess postProcessState)
        {
            End();

            if (postProcessState == null ||
                postProcessState.Target == null ||
                postProcessState.Tool == null)
            {
                return;
            }

            ResolveLayers();

            state = postProcessState;
            target = state.Target;
            tool = state.Tool;
            toolKind = PostProcessToolUtility.GetKind(tool);

            if (toolKind == PostProcessToolKind.None)
            {
                ClearState();
                return;
            }

            if (!PostProcessToolUtility.CanProcess(toolKind, target))
            {
                ClearState();
                return;
            }

            EnsureMeshData();

            GameStateManager manager = GameStateManager.Instance;

            if (manager == null)
            {
                ClearState();
                return;
            }

            input = manager.InputReader;
            sourceCamera = ResolveSourceCamera(manager);

            originalPosition = target.transform.position;
            originalRotation = target.transform.rotation;

            StageTarget(sourceCamera);
            CaptureAndPrepareTool();

            if (toolKind == PostProcessToolKind.Sanding)
            {
                sandingSurface.Begin(
                    target,
                    SandingSpacingMeters,
                    SandingPointWorldDiameter,
                    SandingPointMaterial);
            }

            cameraController = GetComponent<PostProcessCameraController>();

            if (cameraController == null)
            {
                cameraController =
                    gameObject.AddComponent<PostProcessCameraController>();
            }

            Vector3 viewPosition = sourceCamera != null
                ? sourceCamera.transform.position
                : target.transform.position + Vector3.forward;
            Bounds worldBounds = CalculateWorldBounds(target);

            cameraController.Begin(
                target.transform,
                worldBounds,
                viewPosition);

            EnsureCutIndicator();
            SubscribeInput();
            isActive = true;
        }

        public void End()
        {
            if (!isActive && state == null && target == null)
            {
                return;
            }

            UnsubscribeInput();

            sandingSurface.End();

            if (cutIndicator != null)
            {
                Destroy(cutIndicator);
                cutIndicator = null;
            }

            RestoreToolPresentation();

            cameraController?.End();

            if (target != null)
            {
                target.transform.SetPositionAndRotation(
                    originalPosition,
                    originalRotation);
            }

            ClearState();
        }

        private void ClearState()
        {
            isActive = false;
            isOrbiting = false;
            isRotating = false;
            isProcessing = false;
            hasHover = false;
            state = null;
            target = null;
            tool = null;
            toolObject = null;
            toolKind = PostProcessToolKind.None;
            input = null;
            sourceCamera = null;
            cuttingJawLeft = null;
            cuttingJawRight = null;
        }

        private void StageTarget(Camera viewCamera)
        {
            if (StagingAnchor != null)
            {
                target.transform.SetPositionAndRotation(
                    StagingAnchor.position,
                    StagingAnchor.rotation);
                return;
            }

            Vector3 forward = viewCamera != null
                ? Vector3.ProjectOnPlane(
                    viewCamera.transform.forward,
                    Vector3.up)
                : Vector3.forward;

            if (forward.sqrMagnitude <= 0.0001f)
            {
                forward = Vector3.forward;
            }

            forward.Normalize();
            Vector3 origin = viewCamera != null
                ? viewCamera.transform.position
                : originalPosition + Vector3.up * 1.5f;

            target.transform.position = origin +
                forward * StagingDistance +
                Vector3.up * StagingHeightOffset;
            target.transform.rotation = originalRotation;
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

        private void EnsureMeshData()
        {
            if (target == null ||
                (target.MeshData != null && target.MeshData.IsValid))
            {
                return;
            }

            PrintedMeshData captured = PrintedMeshCapture.Capture(
                target.gameObject);

            if (captured != null && captured.IsValid)
            {
                target.SetMeshData(captured);
            }
        }

        /// <summary>
        /// Uses the real carried tool for the post-process close-up instead of
        /// its translucent placement ghost. The item is normally inactive
        /// while carried, so its full presentation is captured and restored
        /// when the state exits.
        /// </summary>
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

            CacheCuttingJaws();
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

            if (cuttingJawLeft != null)
            {
                cuttingJawLeft.localRotation = cuttingJawLeftRotation;
            }

            if (cuttingJawRight != null)
            {
                cuttingJawRight.localRotation = cuttingJawRightRotation;
            }

            toolObject.SetActive(toolOriginalActive);

            toolObject = null;
            toolPlacementGhost = null;
            toolColliders = null;
            toolColliderStates = null;
            toolRigidbody = null;
            cuttingJawLeft = null;
            cuttingJawRight = null;
        }

        private void CacheCuttingJaws()
        {
            cuttingJawLeft = FindDescendant(toolObject.transform, "left_part");
            cuttingJawRight = FindDescendant(toolObject.transform, "right_part");

            if (cuttingJawLeft != null)
            {
                cuttingJawLeftRotation = cuttingJawLeft.localRotation;
            }

            if (cuttingJawRight != null)
            {
                cuttingJawRightRotation = cuttingJawRight.localRotation;
            }
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            if (root == null)
            {
                return null;
            }

            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);

            for (int index = 0; index < transforms.Length; index++)
            {
                if (transforms[index] != null &&
                    transforms[index].name == name)
                {
                    return transforms[index];
                }
            }

            return null;
        }

        private void ApplyCuttingJawPose()
        {
            if (cuttingJawLeft == null || cuttingJawRight == null)
            {
                return;
            }

            float open = 0.0f;

            if (toolKind == PostProcessToolKind.SupportCutting && isProcessing)
            {
                open = Mathf.Sin(
                    Time.unscaledTime * CuttingNipperAnimationSpeed) *
                    0.5f + 0.5f;
            }

            float angle = open * CuttingNipperOpenAngleDegrees;

            cuttingJawLeft.localRotation =
                cuttingJawLeftRotation * Quaternion.Euler(0.0f, 0.0f, angle);
            cuttingJawRight.localRotation =
                cuttingJawRightRotation * Quaternion.Euler(0.0f, 0.0f, -angle);
        }

        private void SubscribeInput()
        {
            if (input == null)
            {
                return;
            }

            input.OnInitiateCameraRotationAroundObjectEvent += SetOrbiting;
            input.OnRotateCameraAroundObjectEvent += HandleOrbit;
            input.OnZoomCameraOnObjectEvent += HandleZoom;
            input.OnInitiateObjectRotationEvent += SetRotating;
            input.OnRotateObjectEvent += HandleRotateObject;
            input.OnInitiateProcessingEvent += HandleProcessing;
            input.OnMoveToolEvent += HandleMoveTool;
        }

        private void UnsubscribeInput()
        {
            if (input == null)
            {
                return;
            }

            input.OnInitiateCameraRotationAroundObjectEvent -= SetOrbiting;
            input.OnRotateCameraAroundObjectEvent -= HandleOrbit;
            input.OnZoomCameraOnObjectEvent -= HandleZoom;
            input.OnInitiateObjectRotationEvent -= SetRotating;
            input.OnRotateObjectEvent -= HandleRotateObject;
            input.OnInitiateProcessingEvent -= HandleProcessing;
            input.OnMoveToolEvent -= HandleMoveTool;
        }

        private void SetOrbiting(bool value)
        {
            isOrbiting = value;
        }

        private void SetRotating(bool value)
        {
            isRotating = value;
        }

        private void HandleOrbit(Vector2 delta)
        {
            if (isOrbiting && cameraController != null)
            {
                cameraController.Orbit(delta);
            }
        }

        private void HandleZoom(float delta)
        {
            cameraController?.Zoom(delta);
        }

        private void HandleRotateObject(Vector2 delta)
        {
            if (!isRotating ||
                target == null ||
                Mathf.Approximately(delta.x, 0.0f))
            {
                return;
            }

            target.transform.Rotate(
                Vector3.up,
                -delta.x,
                Space.World);
        }

        private void HandleProcessing(bool isPressed)
        {
            if (!isActive)
            {
                return;
            }

            isProcessing = isPressed;

            if (!isPressed ||
                toolKind != PostProcessToolKind.SupportCutting)
            {
                return;
            }

            TryCut();
        }

        private void HandleMoveTool(Vector2 delta)
        {
            if (!isActive ||
                !isProcessing ||
                !hasHover ||
                target == null ||
                delta.sqrMagnitude <= 0.000001f)
            {
                return;
            }

            if (toolKind == PostProcessToolKind.Sanding)
            {
                sandingSurface.Sand(
                    hoverPoint,
                    SandingBrushRadiusMeters);
                return;
            }

            if (toolKind == PostProcessToolKind.SupportCutting &&
                Time.unscaledTime >= nextCutTime)
            {
                TryCut();
            }
        }

        private void TryCut()
        {
            if (target == null || !hasHover)
            {
                return;
            }

            supportCutter.Cut(
                target,
                hoverPoint,
                SupportCutRadiusMeters,
                SupportFallLifetimeSeconds);

            nextCutTime = Time.unscaledTime +
                Mathf.Max(0.02f, CutRepeatIntervalSeconds);
        }

        private void UpdateHover()
        {
            if (!TryGetPointerRay(out Ray ray))
            {
                ClearHover();
                return;
            }

            bool hasObject = TryGetObjectSurfaceHit(
                ray,
                out Vector3 objectPoint,
                out Vector3 objectNormal,
                out float objectDistance);

            // Supports are queried independently from the object collider:
            // a convex hull can fully contain a support column under an
            // overhang, but RaycastAll still reports the support collider.
            Vector3 supportPoint = default;
            Vector3 supportNormal = default;
            float supportDistance = default;
            bool hasSupport = toolKind == PostProcessToolKind.SupportCutting &&
                TryGetSupportHit(
                    ray,
                    out supportPoint,
                    out supportNormal,
                    out supportDistance);
            bool useSupport = hasSupport &&
                (!hasObject || supportDistance <= objectDistance + 0.0001f);

            if (!hasObject && !hasSupport)
            {
                ClearHover();
                return;
            }

            if (useSupport)
            {
                hoverPoint = supportPoint;
                hoverNormal = supportNormal;
            }
            else
            {
                hoverPoint = objectPoint;
                hoverNormal = objectNormal;
            }

            hasHover = true;

            PositionTool();
            UpdateCutIndicator();
        }

        private bool TryGetObjectSurfaceHit(
            Ray ray,
            out Vector3 point,
            out Vector3 normal,
            out float distance)
        {
            if (target.MeshData != null && target.MeshData.IsValid)
            {
                return PostProcessMeshRaycaster.TryRaycast(
                    target.MeshData,
                    target.transform,
                    ray,
                    RaycastDistance,
                    out point,
                    out normal,
                    out distance);
            }

            point = default;
            normal = default;
            distance = default;

            RaycastHit[] hits = Physics.RaycastAll(
                ray,
                RaycastDistance,
                ObjectToPrintLayer.value,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float nearest = float.MaxValue;

            for (int index = 0; index < hits.Length; index++)
            {
                RaycastHit hit = hits[index];

                if (hit.collider == null ||
                    hit.distance >= nearest ||
                    hit.collider.GetComponentInParent<PrintedObjectDataHolder>()
                        != target ||
                    hit.collider.GetComponentInParent<PrintedSupportDataHolder>()
                        != null)
                {
                    continue;
                }

                nearest = hit.distance;
                point = hit.point;
                normal = hit.normal;
                found = true;
            }

            if (found && normal.sqrMagnitude > 0.000001f)
            {
                normal.Normalize();
            }

            return found;
        }

        private bool TryGetSupportHit(
            Ray ray,
            out Vector3 point,
            out Vector3 normal,
            out float distance)
        {
            point = default;
            normal = default;
            distance = default;

            if (SupportLayer.value == 0)
            {
                return false;
            }

            RaycastHit[] hits = Physics.RaycastAll(
                ray,
                RaycastDistance,
                SupportLayer.value,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float nearest = float.MaxValue;

            for (int index = 0; index < hits.Length; index++)
            {
                RaycastHit hit = hits[index];

                if (hit.collider == null || hit.distance >= nearest)
                {
                    continue;
                }

                PrintedSupportDataHolder support =
                    hit.collider.GetComponentInParent<PrintedSupportDataHolder>();

                if (support == null ||
                    support.IsRemoved ||
                    support.Owner != target)
                {
                    continue;
                }

                nearest = hit.distance;
                point = hit.point;
                normal = hit.normal;
                found = true;
            }

            if (found && normal.sqrMagnitude > 0.000001f)
            {
                normal.Normalize();
            }

            return found;
        }

        private bool TryGetPointerRay(out Ray ray)
        {
            ray = default;

            Camera eventCamera = cameraController != null
                ? cameraController.EventCamera
                : sourceCamera;

            if (eventCamera == null || Mouse.current == null)
            {
                return false;
            }

            ray = eventCamera.ScreenPointToRay(
                Mouse.current.position.ReadValue());
            return true;
        }

        private void PositionTool()
        {
            if (toolObject == null)
            {
                return;
            }

            Camera eventCamera = cameraController != null
                ? cameraController.EventCamera
                : sourceCamera;
            Vector3 forward = eventCamera != null
                ? eventCamera.transform.forward
                : target.transform.forward;
            forward = Vector3.ProjectOnPlane(forward, hoverNormal);

            if (forward.sqrMagnitude <= 0.0001f)
            {
                forward = Vector3.ProjectOnPlane(
                    target.transform.forward,
                    hoverNormal);
            }

            if (forward.sqrMagnitude <= 0.0001f)
            {
                forward = Vector3.Cross(hoverNormal, Vector3.right);
            }

            forward.Normalize();

            Vector3 surfaceUp = hoverNormal;

            if (toolKind == PostProcessToolKind.SupportCutting &&
                CuttingToolTiltDegrees > 0.0f)
            {
                surfaceUp = Quaternion.AngleAxis(
                    CuttingToolTiltDegrees,
                    forward) * hoverNormal;
            }

            Quaternion rotation = Quaternion.LookRotation(
                forward,
                surfaceUp);
            rotation *= Quaternion.Euler(ToolRotationEuler);
            Vector3 position = hoverPoint +
                hoverNormal * ToolSurfaceOffset;

            ApplyToolMotion(ref position, ref rotation, forward);

            toolObject.transform.SetPositionAndRotation(
                position,
                rotation);
            toolObject.SetActive(true);
            ApplyCuttingJawPose();
        }

        private void ApplyToolMotion(
            ref Vector3 position,
            ref Quaternion rotation,
            Vector3 forward)
        {
            if (!isProcessing)
            {
                return;
            }

            if (toolKind == PostProcessToolKind.SupportCutting)
            {
                float phase = Mathf.Sin(
                    Time.unscaledTime * CuttingAnimationSpeed);
                rotation *= Quaternion.AngleAxis(
                    phase * CuttingAnimationAngleDegrees,
                    forward);
                position += forward *
                    (phase * CuttingAnimationDistance);
                return;
            }

            if (toolKind != PostProcessToolKind.Sanding)
            {
                return;
            }

            float sandingPhase = Time.unscaledTime * SandingAnimationSpeed;
            Vector3 sideways = Vector3.Cross(hoverNormal, forward);

            if (sideways.sqrMagnitude <= 0.0001f)
            {
                sideways = Vector3.Cross(hoverNormal, Vector3.right);
            }

            sideways.Normalize();

            position += sideways *
                    (Mathf.Cos(sandingPhase) * SandingAnimationRadiusMeters) +
                forward *
                    (Mathf.Sin(sandingPhase * 2.0f) *
                     SandingAnimationRadiusMeters * 0.45f);
            rotation *= Quaternion.AngleAxis(
                Mathf.Sin(sandingPhase) * SandingAnimationAngleDegrees,
                hoverNormal);
        }

        private void ClearHover()
        {
            hasHover = false;

            if (toolObject != null)
            {
                toolObject.SetActive(false);
            }

            if (cutIndicator != null)
            {
                cutIndicator.SetActive(false);
            }
        }

        private void UpdateCutIndicator()
        {
            if (cutIndicator == null)
            {
                return;
            }

            bool visible =
                toolKind == PostProcessToolKind.SupportCutting &&
                hasHover &&
                target != null &&
                target.RemainingSupportCount > 0;
            cutIndicator.SetActive(visible);

            if (visible)
            {
                cutIndicator.transform.position = hoverPoint;
            }
        }

        private void EnsureCutIndicator()
        {
            if (cutIndicator != null)
            {
                Destroy(cutIndicator);
            }

            cutIndicator = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            cutIndicator.name = "post_process_cut_area";
            cutIndicator.layer = LayerMask.NameToLayer("Ignore Raycast");

            Collider collider = cutIndicator.GetComponent<Collider>();

            if (collider != null)
            {
                collider.enabled = false;
                Destroy(collider);
            }

            float diameter = Mathf.Max(0.001f, SupportCutRadiusMeters * 2.0f);
            cutIndicator.transform.localScale = Vector3.one * diameter;

            MeshRenderer renderer = cutIndicator.GetComponent<MeshRenderer>();

            if (renderer != null)
            {
                renderer.sharedMaterial = ResolveCutIndicatorMaterial();
            }

            cutIndicator.SetActive(false);
        }

        private Material ResolveCutIndicatorMaterial()
        {
            if (CutIndicatorMaterial != null)
            {
                return CutIndicatorMaterial;
            }

            if (fallbackCutIndicatorMaterial != null)
            {
                return fallbackCutIndicatorMaterial;
            }

            fallbackCutIndicatorMaterial = RuntimeTransparentMaterial.Create(
                "post_process_cut_area",
                new Color(1.0f, 0.35f, 0.2f, 0.12f));

            return fallbackCutIndicatorMaterial;
        }

        private static Bounds CalculateWorldBounds(
            PrintedObjectDataHolder printedObject)
        {
            Renderer[] renderers =
                printedObject.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds bounds = default;

            for (int index = 0; index < renderers.Length; index++)
            {
                Renderer renderer = renderers[index];

                if (renderer == null ||
                    renderer.bounds.size.sqrMagnitude <= 0.0000001f)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            if (!hasBounds)
            {
                bounds = new Bounds(
                    printedObject.transform.position,
                    Vector3.one * 0.1f);
            }

            return bounds;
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

            if (SupportLayer.value == 0)
            {
                int layer = LayerMask.NameToLayer("support");

                if (layer >= 0)
                {
                    SupportLayer = 1 << layer;
                }
            }
        }
    }
}
