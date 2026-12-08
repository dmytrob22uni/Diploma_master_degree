using UnityEngine;
using UnityEngine.Rendering;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.Part;

namespace Coursework_Master_Degree.Items.Binding
{
    public enum BindHighlightState
    {
        Hidden,
        Bindable,
        BoundToThisSource,
        BoundToOtherSource,
        SelectedForUnbind
    }

    public enum BindHighlightShape
    {
        Sphere,
        Cube
    }

    /// <summary>
    /// Translucent bind volume drawn around a connection target. Printers use
    /// a sphere and lamps use a cube, while both share the same state colours,
    /// hover feedback, and bounds-based targeting support.
    /// </summary>
    public class BindHighlight : MonoBehaviour
    {
        [Tooltip("Root used to measure the target bounds. Defaults to this transform.")]
        public Transform BoundsRoot;

        [Tooltip("Extra volume size as a fraction of the target bounds.")]
        [Range(0.0f, 0.5f)]
        public float Padding = 0.08f;

        [Tooltip("Minimum world size of the targeting volume.")]
        [Min(0.0f)]
        public float MinimumSize = 0.0f;

        [Tooltip("Overall size multiplier applied after padding.")]
        [Min(0.1f)]
        public float SizeMultiplier = 1.0f;

        [Tooltip("Shape used for the visible bind volume.")]
        public BindHighlightShape Shape = BindHighlightShape.Sphere;

        [Header("Enclosure")]
        [Tooltip("Radius multiplier when an installed printer is enclosed.")]
        [Min(1.0f)]
        public float EnclosureRadiusMultiplier = 1.5f;

        [Tooltip("Optional material. A transparent runtime material is created when empty.")]
        public Material HighlightMaterial;

        [Range(0.0f, 1.0f)]
        [Tooltip("Base alpha. Keep it low so the target stays readable.")]
        public float Opacity = 0.10f;

        [Tooltip("Alpha while the target is hovered.")]
        [Range(0.0f, 1.0f)]
        public float HoverOpacity = 0.20f;

        [Header("State colours")]
        public Color BindableColor = new Color(0.10f, 0.90f, 1.00f);
        public Color BoundToThisSourceColor = new Color(0.20f, 1.00f, 0.30f);
        public Color BoundToOtherSourceColor = new Color(1.00f, 0.20f, 0.20f);
        public Color SelectedForUnbindColor = new Color(1.00f, 0.65f, 0.10f);

        [Header("Debug")]
        [Tooltip("Change this in the inspector during play to preview a state")]
        public BindHighlightState DebugState = BindHighlightState.Hidden;

        public BindHighlightState State { get; private set; } =
            BindHighlightState.Hidden;

        public bool IsHovered { get; private set; }

        private GameObject volumeObject;
        private MeshRenderer volumeRenderer;
        private Material instanceMaterial;
        private Bounds targetBounds;
        private bool hasBounds;
        private bool hasEnclosureContext;
        private bool isEnclosed;

        public void SetShape(BindHighlightShape shape)
        {
            if (Shape == shape)
            {
                return;
            }

            Shape = shape;

            if (volumeObject == null)
            {
                return;
            }

            Destroy(volumeObject);
            volumeObject = null;
            volumeRenderer = null;

            if (instanceMaterial != null)
            {
                Destroy(instanceMaterial);
                instanceMaterial = null;
            }

            CreateVolume();
        }

        private void Awake()
        {
            if (BoundsRoot == null)
            {
                BoundsRoot = transform;
            }

            RefreshEnclosureContext(true);
            CreateVolume();
            Hide();
        }

        private void LateUpdate()
        {
            if (State == BindHighlightState.Hidden || volumeObject == null)
            {
                return;
            }

            RefreshEnclosureContext(false);
            FollowTarget();
        }

        private void OnValidate()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (DebugState == BindHighlightState.Hidden)
            {
                Hide();
            }
            else
            {
                Show(DebugState);
            }
        }

        public void Show(BindHighlightState state)
        {
            if (!Application.isPlaying)
            {
                return;
            }

            State = state;
            DebugState = state;
            EnsureVolume();
            RefreshEnclosureContext(true);
            FollowTarget();

            if (volumeObject != null)
            {
                volumeObject.SetActive(true);
                ApplyColor();
            }
        }

        public void Hide()
        {
            State = BindHighlightState.Hidden;
            DebugState = BindHighlightState.Hidden;
            IsHovered = false;

            if (volumeObject != null)
            {
                volumeObject.SetActive(false);
            }
        }

        public void SetHovered(bool hovered)
        {
            IsHovered = hovered;
            ApplyColor();
        }

        /// <summary>
        /// Returns the center and world size of the targeting volume. Both
        /// flow types ultimately use this data, regardless of whether they
        /// intersect against a sphere or a box.
        /// </summary>
        public bool TryGetTargetSphere(out Vector3 center, out float radius)
        {
            center = Vector3.zero;
            radius = 0.0f;

            if (State == BindHighlightState.Hidden)
            {
                return false;
            }

            GetTargetCenterAndSize(out center, out Vector3 size);
            radius = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) * 0.5f;

            return radius > 0.0001f;
        }

        /// <summary>
        /// Returns the cubical targeting volume used by lamp connection.
        /// </summary>
        public bool TryGetTargetBounds(out Bounds bounds)
        {
            bounds = default;

            if (State == BindHighlightState.Hidden)
            {
                return false;
            }

            RefreshBounds();
            GetTargetCenterAndSize(out Vector3 center, out Vector3 size);

            if (size.x <= 0.0001f ||
                size.y <= 0.0001f ||
                size.z <= 0.0001f)
            {
                return false;
            }

            bounds = new Bounds(center, size);
            return true;
        }

        public bool TryGetTargetEntry(Ray ray, out float entry)
        {
            if (State == BindHighlightState.Hidden)
            {
                entry = 0.0f;
                return false;
            }

            if (Shape == BindHighlightShape.Cube)
            {
                if (!TryGetTargetBounds(out Bounds bounds))
                {
                    entry = 0.0f;
                    return false;
                }

                return BindTargetingUtility.TryGetBoundsEntry(
                    ray,
                    bounds,
                    out entry);
            }

            if (!TryGetTargetSphere(out Vector3 center, out float radius))
            {
                entry = 0.0f;
                return false;
            }

            return BindTargetingUtility.TryGetSphereEntry(
                ray.origin,
                ray.direction.normalized,
                center,
                radius,
                out entry);
        }

        [ContextMenu("Debug/Show Bindable")]
        private void DebugShowBindable()
        {
            Show(BindHighlightState.Bindable);
        }

        [ContextMenu("Debug/Show Bound To This Source")]
        private void DebugShowBoundToThisSource()
        {
            Show(BindHighlightState.BoundToThisSource);
        }

        [ContextMenu("Debug/Show Bound To Other Source")]
        private void DebugShowBoundToOtherSource()
        {
            Show(BindHighlightState.BoundToOtherSource);
        }

        [ContextMenu("Debug/Show Selected For Unbind")]
        private void DebugShowSelectedForUnbind()
        {
            Show(BindHighlightState.SelectedForUnbind);
        }

        [ContextMenu("Debug/Toggle Hovered")]
        private void DebugToggleHovered()
        {
            SetHovered(!IsHovered);
        }

        [ContextMenu("Debug/Hide")]
        private void DebugHide()
        {
            Hide();
        }

        [ContextMenu("Refresh Bounds")]
        public void RefreshBounds()
        {
            if (BoundsRoot == null)
            {
                BoundsRoot = transform;
            }

            Renderer[] renderers =
                BoundsRoot.GetComponentsInChildren<Renderer>(true);
            bool found = false;
            Bounds bounds = new Bounds(BoundsRoot.position, Vector3.zero);

            for (int index = 0; index < renderers.Length; index++)
            {
                Renderer renderer = renderers[index];

                if (renderer == null ||
                    renderer == volumeRenderer ||
                    !renderer.enabled ||
                    !renderer.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (!found)
                {
                    bounds = renderer.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            if (!found)
            {
                bounds = new Bounds(
                    BoundsRoot.position,
                    Vector3.one * 0.5f);
            }

            targetBounds = bounds;
            hasBounds = true;
        }

        private void EnsureVolume()
        {
            if (volumeObject == null)
            {
                CreateVolume();
            }
        }

        private void CreateVolume()
        {
            if (volumeObject != null)
            {
                return;
            }

            volumeObject = GameObject.CreatePrimitive(
                Shape == BindHighlightShape.Cube
                    ? PrimitiveType.Cube
                    : PrimitiveType.Sphere);
            volumeObject.name = "bind_highlight_volume";
            volumeObject.hideFlags = HideFlags.DontSave;

            int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
            if (ignoreRaycast >= 0)
            {
                volumeObject.layer = ignoreRaycast;
            }

            Collider volumeCollider = volumeObject.GetComponent<Collider>();
            if (volumeCollider != null)
            {
                Destroy(volumeCollider);
            }

            volumeRenderer = volumeObject.GetComponent<MeshRenderer>();
            if (volumeRenderer != null)
            {
                volumeRenderer.shadowCastingMode = ShadowCastingMode.Off;
                volumeRenderer.receiveShadows = false;

                instanceMaterial = HighlightMaterial != null
                    ? new Material(HighlightMaterial)
                    : RuntimeTransparentMaterial.Create(
                        "bind_highlight_runtime",
                        Color.white);

                volumeRenderer.sharedMaterial = instanceMaterial;

                if (instanceMaterial != null)
                {
                    instanceMaterial.renderQueue =
                        (int)RenderQueue.Transparent;
                }
            }

            volumeObject.SetActive(false);
        }

        private void GetTargetCenterAndSize(
            out Vector3 center,
            out Vector3 size)
        {
            if (!hasBounds)
            {
                RefreshBounds();
            }

            Vector3 boundsSize = targetBounds.size;
            float scale = Mathf.Max(0.1f, SizeMultiplier) *
                CurrentSizeMultiplier;

            if (Shape == BindHighlightShape.Cube)
            {
                size = new Vector3(
                    Mathf.Max(
                        MinimumSize,
                        boundsSize.x * (1.0f + Padding) * scale),
                    Mathf.Max(
                        MinimumSize,
                        boundsSize.y * (1.0f + Padding) * scale),
                    Mathf.Max(
                        MinimumSize,
                        boundsSize.z * (1.0f + Padding) * scale));
            }
            else
            {
                float diameter = Mathf.Max(
                    MinimumSize,
                    Mathf.Max(
                        boundsSize.x,
                        Mathf.Max(boundsSize.y, boundsSize.z)) *
                    (1.0f + Padding) *
                    scale);

                size = Vector3.one * diameter;
            }

            center = targetBounds.center;
        }

        private void FollowTarget()
        {
            if (volumeObject == null)
            {
                return;
            }

            GetTargetCenterAndSize(out Vector3 center, out Vector3 size);

            volumeObject.transform.position = center;
            volumeObject.transform.rotation = Quaternion.identity;
            volumeObject.transform.localScale = new Vector3(
                Mathf.Max(0.01f, size.x),
                Mathf.Max(0.01f, size.y),
                Mathf.Max(0.01f, size.z));
        }

        private bool IsEnclosed()
        {
            ItemDataHolder item = GetComponent<ItemDataHolder>();

            return item != null &&
                PartsAssembly.FindEnclosingPrinterEnclosure(item) != null;
        }

        private void RefreshEnclosureContext(bool forceBounds)
        {
            bool enclosed = IsEnclosed();
            bool changed = !hasEnclosureContext || enclosed != isEnclosed;

            isEnclosed = enclosed;
            hasEnclosureContext = true;

            if (forceBounds || changed)
            {
                RefreshBounds();
            }
        }

        private float CurrentSizeMultiplier =>
            isEnclosed ? EnclosureRadiusMultiplier : 1.0f;

        private void ApplyColor()
        {
            if (instanceMaterial == null)
            {
                return;
            }

            Color color;
            switch (State)
            {
                case BindHighlightState.Bindable:
                    color = BindableColor;
                    break;
                case BindHighlightState.BoundToThisSource:
                    color = BoundToThisSourceColor;
                    break;
                case BindHighlightState.BoundToOtherSource:
                    color = BoundToOtherSourceColor;
                    break;
                case BindHighlightState.SelectedForUnbind:
                    color = SelectedForUnbindColor;
                    break;
                default:
                    return;
            }

            color.a *= IsHovered ? HoverOpacity : Opacity;

            if (instanceMaterial.HasProperty("_BaseColor"))
            {
                instanceMaterial.SetColor("_BaseColor", color);
            }

            if (instanceMaterial.HasProperty("_Color"))
            {
                instanceMaterial.SetColor("_Color", color);
            }
        }

        private void OnDisable()
        {
            State = BindHighlightState.Hidden;

            if (volumeObject != null)
            {
                volumeObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            if (volumeObject != null)
            {
                Destroy(volumeObject);
                volumeObject = null;
            }

            if (instanceMaterial != null)
            {
                Destroy(instanceMaterial);
                instanceMaterial = null;
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (BoundsRoot == null)
            {
                return;
            }

            Renderer[] renderers =
                BoundsRoot.GetComponentsInChildren<Renderer>(true);

            foreach (Renderer renderer in renderers)
            {
                if (renderer == null || !renderer.enabled)
                {
                    continue;
                }

                Gizmos.color = new Color(0.1f, 0.9f, 1.0f, 0.25f);
                Gizmos.DrawWireCube(
                    renderer.bounds.center,
                    renderer.bounds.size);
            }
        }
    }
}
