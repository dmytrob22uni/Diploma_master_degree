using TMPro;
using UnityEngine;
using System.Collections.Generic;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Game.StateMachine.State.ItemPlace;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.Items.Part;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.Apply;
using Coursework_Master_Degree.Items.FFF.PostProcess;
using Coursework_Master_Degree.Items.Power;
using Coursework_Master_Degree.Items.Surface;

namespace Coursework_Master_Degree.Game.Logic.Hover
{
    public class ItemHoverPlace : MonoBehaviour
    {
        // naughty attributes enableif / disableif states
        private bool NotEnabled => false;
        private bool Enabled => true;

        [Header("Hover Settings")]
        [Tooltip(
            "Use player eyes instead of camera, because current setup " +
            "uses Cinemachine, which catch up the player camera in LateUpdate, " +
            "(not in Update, which is default / expectable place to raycast)")]
        public Transform Eyes;
        public float HoverDistance;
        [Tooltip(
            "Layers against which to check for surface, e.g.:\n" +
            "Surface\n" +
            "etc.")]
        public LayerMask SurfaceLayer;

        [Header("Input Translation")]
        [Tooltip("Degrees of rotation to apply on item per input unit")]
        public float RotationPerInput = 15.0f;

        [Header("Corners Check")]
        [Tooltip("Distance vertically up from each corner position to start raycasting against surface from")]
        public float UpOffset = 0.1f;
        [Tooltip("Distance to raycast vertically down against surface")]
        public float DownCheck = 0.2f;

        [Header("Interface Units")]
        public TextMeshProUGUI ItemHoverPlaceText;
        public GameObject PlaceRoot;
        public GameObject CancelRoot;
        public GameObject InstallModeRoot;
        public GameObject PostProcessRoot;
        public GameObject ApplyRoot;
        public TextMeshProUGUI ApplyText;

        [Header("Install Block Info")]
        [Min(0.1f)]
        public float InstallBlockInfoDuration = 2.0f;

        private const float PowerSocketSearchRadius = 0.15f;

        private MaterialPropertyBlock propertyBlock;
        private int propertyID;

        // passed
        private ItemPlaceData itemPlaceData;
        public ItemPlaceData ItemPlaceData
        {
            get => itemPlaceData;
            set
            {
                itemPlaceData = value;

                itemGameObject = value.ItemGameObject;

                Transform movableTransform = value.MovableTransform != null
                    ? value.MovableTransform
                    : value.ItemGameObject.transform;

                // A wearable free part is carried through its PartLocation
                // carrier. Deactivate the carrier so its location collider
                // cannot block the placement rays; it is restored on
                // confirm/cancel.
                if (movableTransform.gameObject != value.ItemGameObject)
                {
                    movableTransform.gameObject.SetActive(false);
                }

                ghostPosition = movableTransform.position;
                ghostRotation = movableTransform.rotation;
                ghostNormal = Vector3.up;
                hasGhostNormal = false;
                surfaceYaw = 0.0f;
                itemName = value.ItemName;

                rightPlacementInfo = "Place " + itemName;
                wrongPlacementInfo = "Wrong placement";

                ghostGameObject = value.GhostGameObject;
                ghostGameObject.transform.position = ghostPosition;
                ghostGameObject.transform.rotation = ghostRotation;

                ghostCorners = value.GhostCorners;
                ghostMeshRenderers = value.GhostMeshRenderers;

                itemGameObject.TryGetComponent(out itemDataHolder);

                carriedPowerPlug = value.PowerPlug;
                hoveredPowerSocket = null;
                powerSocketInfo = default;

                if (carriedPowerPlug != null)
                {
                    // Manually placed scene items may have been added after
                    // the runtime power bootstrap; make sure their outlets
                    // exist before the player starts targeting them.
                    PowerSystem.EnsureSceneRuntimeComponents();
                }

                isPlacementStateApplied = false;

                CancelRoot.SetActive(value.IsCancelAvailable);
                SetInstallTarget(default);
                SetApplyTarget(default, default);
            }
        }

        private GameObject itemGameObject;
        private string itemName;
        private ItemDataHolder itemDataHolder;

        private PowerPlug carriedPowerPlug;
        private PowerSocket hoveredPowerSocket;
        private string powerSocketInfo;

        public PrintedObjectDataHolder PostProcessTarget { get; private set; }

        private string postProcessInfo;

        private ItemApplyTarget itemApplyTarget;
        private bool hasItemApplyTarget;
        private string applyInfo;

        public bool TryGetItemApplyTarget(out ItemApplyTarget target)
        {
            target = itemApplyTarget;
            return hasItemApplyTarget;
        }

        private GameObject ghostGameObject;
        private List<Transform> ghostCorners;
        private List<MeshRenderer> ghostMeshRenderers;

        private Influence influence;
        public Influence Influence
        {
            get => influence;
            set => influence = value;
        }

        // local on pass
        private string rightPlacementInfo;
        private string wrongPlacementInfo;

        // collider
        private Collider cachedCollider;

        // local
        private bool isRightPlacement;
        private bool isPlacementStateApplied;

        private Vector3 ghostPosition;
        private Quaternion ghostRotation;
        private Vector3 ghostNormal = Vector3.up;
        private bool hasGhostNormal;
        private float surfaceYaw;

        private string installBlockReason;
        private string blockedInfo;
        private float blockedInfoUntil;

        private void Awake()
        {
            propertyBlock = new MaterialPropertyBlock();
            propertyID = Shader.PropertyToID("_placement_state");

            if (ApplyText != null)
            {
                // Apply labels may include a parenthesised block reason.
                // Keep the same fixed size as the rest of the hover hints
                // instead of shrinking when the reason changes.
                ApplyText.enableAutoSizing = false;
                ApplyText.fontSize = 20.0f;
            }

            ClearHover();
            CancelRoot.SetActive(false);
            SetInstallTarget(default);
            SetPostProcessTarget(default);
            SetApplyTarget(default, default);
        }

        private void Update()
        {
            if (!string.IsNullOrEmpty(blockedInfo) &&
                Time.time >= blockedInfoUntil)
            {
                blockedInfo = null;
                isPlacementStateApplied = false;
            }

            PerformHoverCheck();
        }

        private bool IsCameraRaycastHit(out Ray ray, out RaycastHit hit)
        {
            ray = new Ray(
                Eyes.position,
                Eyes.forward);

            return Physics.Raycast(
                ray,
                out hit,
                HoverDistance,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
        }

        private void PerformHoverCheck()
        {
            if (IsCameraRaycastHit(out var ray, out var hit))
            {
                cachedCollider = hit.collider;

                SetInstallTarget(hit.collider.GetComponentInParent<PartsAssembly>());
                SetPostProcessTarget(hit.collider);
                SetApplyTarget(hit.collider, hit.point);

                PowerSocket socket = carriedPowerPlug != null
                    ? hit.collider.GetComponentInParent<PowerSocket>()
                    : null;

                if (carriedPowerPlug != null && socket == null)
                {
                    ItemPowerDataHolder powerItem =
                        hit.collider.GetComponentInParent<ItemPowerDataHolder>();

                    if (powerItem != null &&
                        powerItem.IsPowerDeliveringItem())
                    {
                        powerItem.ConfigureRuntime();
                        powerItem.TryGetNearestSocket(
                            hit.point,
                            PowerSocketSearchRadius,
                            out socket);
                    }
                }

                if (carriedPowerPlug != null && socket == null)
                {
                    PowerSystem.TryFindNearestSocket(
                        hit.point,
                        PowerSocketSearchRadius,
                        out socket);
                }

                if (socket != null)
                {
                    SetPowerSocketTarget(socket);
                    return;
                }

                ClearPowerSocketTarget();

                if (UsesSurfaceNormalPlacement)
                {
                    SetGhostSurfacePosition(hit.point, hit.normal);
                }
                else
                {
                    SetGhostPosition(hit.point);
                }

                bool isRight = IsSurfaceAllowed();

                if (isRight && UsesSurfaceNormalPlacement)
                {
                    isRight = LightingPlacementUtility.IsNormalAllowed(
                            itemPlaceData.MountMode,
                            hit.collider,
                            hit.normal) &&
                        IsAllCornersOverSurfaceNormal(hit.normal);
                }
                else if (isRight)
                {
                    isRight = IsAllCornersOverSurface();
                }

                TrySetPlacementState(isRight);
            }
            else
            {
                ClearCachedCollider();

                SetInstallTarget(default);
                SetPostProcessTarget(default);
                SetApplyTarget(default, default);
                ClearPowerSocketTarget();

                SetGhostPosition(ray.GetPoint(HoverDistance));

                TrySetPlacementState(false);
            }
        }

        private void SetPowerSocketTarget(PowerSocket socket)
        {
            bool changed = hoveredPowerSocket != socket;
            hoveredPowerSocket = socket;

            string reason = socket.CanAccept(carriedPowerPlug, out _);
            bool isRight = string.IsNullOrEmpty(reason);
            powerSocketInfo = isRight
                ? $"Connect {socket.ResolveDisplayName()}"
                : reason;

            if (changed)
            {
                isPlacementStateApplied = false;

                ghostGameObject.transform.SetParent(socket.transform, false);
                ghostGameObject.transform.localPosition = Vector3.zero;
                ghostGameObject.transform.localRotation = Quaternion.identity;
                ghostGameObject.transform.localScale = Vector3.one;

                ghostPosition = socket.transform.position;
                ghostRotation = socket.transform.rotation;
            }

            TrySetPlacementState(isRight);
        }

        private void ClearPowerSocketTarget()
        {
            if (hoveredPowerSocket == null)
            {
                return;
            }

            hoveredPowerSocket = null;
            powerSocketInfo = default;
            isPlacementStateApplied = false;
        }

        private void SetInstallTarget(PartsAssembly partsAssembly)
        {
            // The MMB hint is shown for every eligible target. The printer may
            // still refuse the transition; the reason is shown on MMB press.
            bool isEligibleInstallTarget = itemPlaceData != null &&
                itemPlaceData.IsInstallModeAvailable &&
                partsAssembly != null &&
                itemDataHolder != null &&
                partsAssembly.IsExpectedPart(itemDataHolder.ItemMetaData);

            installBlockReason = null;

            if (isEligibleInstallTarget)
            {
                Printer printer = Printer.FindFor(partsAssembly.gameObject);
                installBlockReason = printer != null
                    ? printer.GetPartInstallBlockReason()
                    : null;

                if (string.IsNullOrEmpty(installBlockReason))
                {
                    installBlockReason =
                        Printer.GetPrinterEnclosureInstallBlockReason(
                            itemDataHolder,
                            partsAssembly);
                }
            }

            if (itemPlaceData != null)
            {
                itemPlaceData.InstallTargetAssembly =
                    isEligibleInstallTarget ? partsAssembly : default;
                itemPlaceData.InstallBlockReason = installBlockReason;
            }

            if (InstallModeRoot != null)
            {
                InstallModeRoot.SetActive(isEligibleInstallTarget);
            }
        }

        private void SetPostProcessTarget(Collider collider)
        {
            PostProcessToolKind kind = PostProcessToolUtility.GetKind(
                itemDataHolder);
            PrintedObjectDataHolder printedObject = kind == PostProcessToolKind.None ||
                collider == null
                ? null
                : collider.GetComponentInParent<PrintedObjectDataHolder>();

            bool isEligible = PostProcessToolUtility.CanProcess(
                kind,
                printedObject);
            PrintedObjectDataHolder nextTarget =
                isEligible ? printedObject : null;

            if (PostProcessRoot != null)
            {
                PostProcessRoot.SetActive(nextTarget != null);
            }

            if (PostProcessTarget == nextTarget)
            {
                return;
            }

            PostProcessTarget = nextTarget;
            postProcessInfo = default;

            if (PostProcessTarget != null)
            {
                string objectName =
                    PostProcessToolUtility.GetDisplayName(PostProcessTarget);
                int quality = Mathf.RoundToInt(
                    Mathf.Clamp(PostProcessTarget.Quality, 0.0f, 100.0f));
                postProcessInfo = $"{objectName}  {quality} %";
            }

            // The placement text established by the last state check must be
            // refreshed even when the right/wrong placement result is the
            // same, because the post-process target changed.
            isPlacementStateApplied = false;
        }

        private void SetApplyTarget(Collider collider, Vector3 point)
        {
            ItemApplyTarget nextTarget = default;
            bool found = collider != null &&
                ItemApplyToolUtility.TryCreateTarget(
                    itemDataHolder,
                    collider,
                    point,
                    out nextTarget);

            hasItemApplyTarget = found;
            itemApplyTarget = found ? nextTarget : default;

            if (ApplyRoot != null)
            {
                ApplyRoot.SetActive(found);
            }

            if (ApplyText != null)
            {
                ApplyText.text = found
                    ? nextTarget.BuildApplyLabel()
                    : "Apply";
            }

            // The shared hover line only reports coverage progress. Block
            // reasons stay on the fixed-size Apply label instead.
            string nextInfo = found
                ? nextTarget.BuildProgressText()
                : default;

            if (applyInfo != nextInfo)
            {
                applyInfo = nextInfo;

                // The apply hint updates continuously (progress and blocked
                // reasons), so refresh the shared placement text immediately.
                isPlacementStateApplied = false;
            }
        }

        public void ShowInstallBlockedReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
            {
                return;
            }

            blockedInfo = reason;
            blockedInfoUntil = Time.time +
                Mathf.Max(0.1f, InstallBlockInfoDuration);
            SetupInfo(blockedInfo);
        }

        private bool UsesSurfaceNormalPlacement =>
            itemPlaceData != null &&
            itemPlaceData.MountMode != LightingMountMode.None;

        private void SetGhostPosition(Vector3 position)
        {
            ghostPosition = position;

            if (ghostGameObject.transform.parent != null)
            {
                ghostGameObject.transform.SetParent(null, true);
            }

            ghostGameObject.transform.position = ghostPosition;
        }

        private void SetGhostSurfacePosition(
            Vector3 position,
            Vector3 surfaceNormal)
        {
            ghostPosition = position;
            ghostNormal = surfaceNormal.sqrMagnitude > 0.0001f
                ? surfaceNormal.normalized
                : Vector3.up;
            hasGhostNormal = true;

            ghostRotation = LightingPlacementUtility.BuildSurfaceRotation(
                ghostNormal,
                surfaceYaw);

            if (ghostGameObject.transform.parent != null)
            {
                ghostGameObject.transform.SetParent(null, true);
            }

            ghostGameObject.transform.SetPositionAndRotation(
                ghostPosition,
                ghostRotation);
        }

        private bool IsCornerDownRaycastHit(Transform corner, out RaycastHit hit)
        {
            Vector3 rayOrigin = corner.position + (Vector3.up * UpOffset);

            return
                Physics.Raycast(
                    rayOrigin,
                    Vector3.down,
                    out hit,
                    DownCheck,
                    SurfaceLayer,
                    QueryTriggerInteraction.Ignore);
        }

        private bool IsSurfaceAllowed()
        {
            if (itemPlaceData == null || !itemPlaceData.IsSurfaceRestricted)
            {
                return true;
            }

            if (itemPlaceData.RequiredSurface == null || cachedCollider == null)
            {
                return false;
            }

            ItemSurfaceDataHolder surface =
                cachedCollider.GetComponentInParent<ItemSurfaceDataHolder>();

            return surface == itemPlaceData.RequiredSurface;
        }

        private bool IsAllCornersOverSurface()
        {
            foreach (Transform corner in ghostCorners)
            {
                if (IsCornerDownRaycastHit(corner, out var hit))
                {
                    // ensure all corners are over same surface
                    if (hit.collider != cachedCollider)
                    {
                        return false;
                    }
                }
                else
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsAllCornersOverSurfaceNormal(Vector3 surfaceNormal)
        {
            Vector3 normal = surfaceNormal.sqrMagnitude > 0.0001f
                ? surfaceNormal.normalized
                : Vector3.up;
            float distance = Mathf.Max(0.01f, DownCheck + UpOffset);

            foreach (Transform corner in ghostCorners)
            {
                Vector3 origin = corner.position + normal * UpOffset;

                if (!Physics.Raycast(
                        origin,
                        -normal,
                        out RaycastHit hit,
                        distance,
                        Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore))
                {
                    return false;
                }

                if (hit.collider != cachedCollider)
                {
                    return false;
                }
            }

            return true;
        }

        private void TrySetPlacementState(bool isRight)
        {
            if (isPlacementStateApplied && isRightPlacement == isRight)
            {
                return;
            }

            isPlacementStateApplied = true;
            isRightPlacement = isRight;

            SetupInfoAndPlace();
            SetupGhost();
        }

        private void SetupInfoAndPlace()
        {
            if (hoveredPowerSocket != null)
            {
                SetupInfo(powerSocketInfo);
                SetupPlace(isRightPlacement);
                return;
            }

            if (isRightPlacement)
            {
                SetupInfo(rightPlacementInfo);
                SetupPlace(true);
            }
            else
            {
                SetupInfo(wrongPlacementInfo);
                SetupPlace(false);
            }
        }

        private void SetupGhost()
        {
            float placementState = isRightPlacement ? 0.0f : 1.0f;

            propertyBlock.SetFloat(propertyID, placementState);

            foreach (var renderer in ghostMeshRenderers)
            {
                renderer.SetPropertyBlock(propertyBlock);
            }
        }

        private void SetupInfo(string info)
        {
            if (!string.IsNullOrEmpty(applyInfo))
            {
                info = applyInfo;
            }
            else if (!string.IsNullOrEmpty(postProcessInfo))
            {
                info = postProcessInfo;
            }
            else if (!string.IsNullOrEmpty(blockedInfo) &&
                Time.time < blockedInfoUntil)
            {
                info = blockedInfo;
            }

            ItemHoverPlaceText.text = info;
            ItemHoverPlaceText.gameObject.SetActive(true);
        }

        private void SetupPlace(bool isActive)
        {
            PlaceRoot.SetActive(isActive);
        }

        private void ClearPassedData()
        {
            itemGameObject = default;
            itemName = default;
            itemDataHolder = default;
            carriedPowerPlug = default;
            ghostGameObject = default;
            ghostCorners = default;
            influence = default;
            PostProcessTarget = default;
            postProcessInfo = default;
            hasItemApplyTarget = default;
            itemApplyTarget = default;
            applyInfo = default;
        }

        private void ClearCachedCollider()
        {
            cachedCollider = default;
        }

        private void ClearState()
        {
            rightPlacementInfo = default;
            wrongPlacementInfo = default;
            isRightPlacement = default;
            isPlacementStateApplied = default;
            ghostPosition = default;
            ghostRotation = default;
            ghostNormal = Vector3.up;
            hasGhostNormal = default;
            surfaceYaw = default;
            hoveredPowerSocket = default;
            powerSocketInfo = default;
            installBlockReason = default;
            blockedInfo = default;
            blockedInfoUntil = default;
            applyInfo = default;
        }

        private void ClearHover()
        {
            SetupInfo("");
            SetupPlace(false);
            ApplyRoot?.SetActive(false);
        }

        private void OnDisable()
        {
            SetInstallTarget(default);
            SetPostProcessTarget(default);
            SetApplyTarget(default, default);

            // Leaving placement for installation or another state must not
            // leave a carried ghost in the world. ShowPlacementGhost restores
            // it when placement is resumed.
            if (ghostGameObject != null)
            {
                ghostGameObject.SetActive(false);
            }

            ClearPassedData();
            ClearCachedCollider();
            ClearState();
            ClearHover();
            CancelRoot.SetActive(false);
        }

        // === Player Controller invoked ===

        public void ApplyPlaceItem()
        {
            if (!isRightPlacement)
            {
                return;
            }

            if (hoveredPowerSocket != null && carriedPowerPlug != null)
            {
                if (!carriedPowerPlug.TryConnectTo(
                        hoveredPowerSocket,
                        out string connectionReason))
                {
                    ShowInstallBlockedReason(connectionReason);
                    return;
                }

                carriedPowerPlug.CompleteMove();
                ghostGameObject.SetActive(false);
                CableLink.RefreshAll();

                GameStateManager.Instance.ChangeState(
                    itemPlaceData.ReturnGameState);

                return;
            }

            var surface = cachedCollider.GetComponentInParent<ItemSurfaceDataHolder>();
            if (surface == null &&
                (itemPlaceData == null ||
                 !itemPlaceData.AllowsPlacementWithoutSurface))
            {
                return;
            }

            // Items which are both a regular item and a free part (e.g. a
            // wearable printer adapter) must update every root-placeable
            // component, not only the first one found.
            if (surface != null)
            {
                ItemPlacementUtility.PlaceOnSurface(itemGameObject, surface);
            }

            carriedPowerPlug?.CompleteMove();
            ghostGameObject.SetActive(false);

            // A wearable free part is moved through its PartLocation carrier,
            // so the carrier and its collider follow the installed part.
            Transform movableTransform = itemPlaceData.MovableTransform != null
                ? itemPlaceData.MovableTransform
                : itemGameObject.transform;

            itemGameObject.SetActive(true);

            if (movableTransform.gameObject != itemGameObject)
            {
                movableTransform.gameObject.SetActive(true);
            }

            movableTransform.SetPositionAndRotation(ghostPosition, ghostRotation);
            CableLink.RefreshAll();
            PowerSystem.NotifyChanged();

            GameStateManager.Instance.ChangeState(itemPlaceData.ReturnGameState);
        }

        public void ApplyRotateItem(float direction)
        {
            if (hoveredPowerSocket != null)
            {
                return;
            }

            if (UsesSurfaceNormalPlacement)
            {
                surfaceYaw = Mathf.Repeat(
                    surfaceYaw + direction * RotationPerInput,
                    360.0f);

                if (hasGhostNormal)
                {
                    ghostRotation =
                        LightingPlacementUtility.BuildSurfaceRotation(
                            ghostNormal,
                            surfaceYaw);
                    ghostGameObject.transform.rotation = ghostRotation;
                }

                return;
            }

            Quaternion delta = Quaternion.Euler(0f, direction * RotationPerInput, 0f);
            ghostRotation = delta * ghostRotation;

            ghostGameObject.transform.rotation = ghostRotation;
        }

        public void ApplyCancelItemPlace()
        {
            ghostGameObject.SetActive(false);

            if (itemGameObject.TryGetComponent(out PowerPlug powerPlug))
            {
                powerPlug.CancelMove();
            }

            itemGameObject.SetActive(true);

            Transform movableTransform = itemPlaceData.MovableTransform != null
                ? itemPlaceData.MovableTransform
                : itemGameObject.transform;

            if (movableTransform.gameObject != itemGameObject)
            {
                movableTransform.gameObject.SetActive(true);
            }

            PowerSystem.NotifyChanged();

            GameStateManager.Instance.ChangeState(itemPlaceData.ReturnGameState);
        }
    }
}
