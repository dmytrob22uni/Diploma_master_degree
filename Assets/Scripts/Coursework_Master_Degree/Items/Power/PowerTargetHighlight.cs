using UnityEngine;
using UnityEngine.Rendering;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Translucent pick volume used by switch and plug connection states.
    /// It mirrors the printer bind highlight, but can also target a single
    /// outlet point with a fixed radius.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PowerTargetHighlight : MonoBehaviour
    {
        public Transform BoundsRoot;

        [Tooltip("Zero uses the renderer bounds. Sockets use a small fixed radius.")]
        [Min(0.0f)]
        public float RadiusOverride;

        [Range(0.0f, 0.5f)]
        public float Padding = 0.08f;

        [Range(0.0f, 1.0f)]
        public float Opacity = 0.12f;

        [Range(0.0f, 1.0f)]
        public float HoverOpacity = 0.24f;

        [Header("State colours")]
        public Color ConnectableColor = new Color(0.10f, 0.90f, 1.00f);
        public Color ConnectedToThisColor = new Color(0.20f, 1.00f, 0.30f);
        public Color ConnectedToOtherColor = new Color(1.00f, 0.20f, 0.20f);
        public Color OccupiedColor = new Color(1.00f, 0.55f, 0.10f);
        public Color IncompatibleColor = new Color(0.55f, 0.55f, 0.55f);
        public Color SelectedForDisconnectColor =
            new Color(1.00f, 0.65f, 0.10f);

        public PowerTargetHighlightState State { get; private set; } =
            PowerTargetHighlightState.Hidden;

        public bool IsHovered { get; private set; }

        private GameObject sphere;
        private MeshRenderer sphereRenderer;
        private Material instanceMaterial;
        private Bounds targetBounds;
        private bool hasBounds;

        private void Awake()
        {
            if (BoundsRoot == null)
            {
                BoundsRoot = transform;
            }

            CreateSphere();
            Hide();
        }

        private void LateUpdate()
        {
            if (State == PowerTargetHighlightState.Hidden || sphere == null)
            {
                return;
            }

            FollowTarget();
        }

        public void Show(PowerTargetHighlightState state)
        {
            if (!Application.isPlaying)
            {
                return;
            }

            State = state;
            EnsureSphere();
            FollowTarget();

            if (sphere != null)
            {
                sphere.SetActive(true);
                ApplyColor();
            }
        }

        public void Hide()
        {
            State = PowerTargetHighlightState.Hidden;
            IsHovered = false;

            if (sphere != null)
            {
                sphere.SetActive(false);
            }
        }

        public void SetHovered(bool hovered)
        {
            IsHovered = hovered;
            ApplyColor();
        }

        public bool TryGetTargetSphere(out Vector3 center, out float radius)
        {
            center = Vector3.zero;
            radius = 0.0f;

            if (State == PowerTargetHighlightState.Hidden)
            {
                return false;
            }

            if (sphere != null && sphere.activeSelf)
            {
                center = sphere.transform.position;
                radius = sphere.transform.lossyScale.x * 0.5f;
            }
            else
            {
                if (!hasBounds)
                {
                    RefreshBounds();
                }

                Vector3 size = targetBounds.size;
                center = targetBounds.center;
                radius = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) *
                    (1.0f + Padding) * 0.5f;
            }

            return radius > 0.0001f;
        }

        public void RefreshBounds()
        {
            if (BoundsRoot == null)
            {
                BoundsRoot = transform;
            }

            if (RadiusOverride > 0.0f)
            {
                targetBounds = new Bounds(BoundsRoot.position, Vector3.zero);
                hasBounds = true;
                return;
            }

            Renderer[] renderers =
                BoundsRoot.GetComponentsInChildren<Renderer>(true);
            bool found = false;
            Bounds bounds = new Bounds(BoundsRoot.position, Vector3.zero);

            for (int index = 0; index < renderers.Length; index++)
            {
                Renderer renderer = renderers[index];

                if (renderer == null ||
                    renderer == sphereRenderer ||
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
                bounds = new Bounds(BoundsRoot.position, Vector3.one * 0.1f);
            }

            targetBounds = bounds;
            hasBounds = true;
        }

        private void EnsureSphere()
        {
            if (sphere == null)
            {
                CreateSphere();
            }
        }

        private void CreateSphere()
        {
            if (sphere != null)
            {
                return;
            }

            sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "power_target_highlight_sphere";
            sphere.hideFlags = HideFlags.DontSave;

            int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
            if (ignoreRaycast >= 0)
            {
                sphere.layer = ignoreRaycast;
            }

            Collider sphereCollider = sphere.GetComponent<Collider>();
            if (sphereCollider != null)
            {
                Destroy(sphereCollider);
            }

            sphereRenderer = sphere.GetComponent<MeshRenderer>();
            if (sphereRenderer != null)
            {
                sphereRenderer.shadowCastingMode = ShadowCastingMode.Off;
                sphereRenderer.receiveShadows = false;

                instanceMaterial = RuntimeTransparentMaterial.Create(
                    "power_target_highlight_runtime",
                    Color.white);
                sphereRenderer.sharedMaterial = instanceMaterial;
            }

            sphere.SetActive(false);
        }

        private void FollowTarget()
        {
            if (sphere == null)
            {
                return;
            }

            if (!hasBounds || RadiusOverride <= 0.0f)
            {
                RefreshBounds();
            }

            float diameter;

            if (RadiusOverride > 0.0f)
            {
                diameter = RadiusOverride * 2.0f;
                sphere.transform.position = BoundsRoot.position;
            }
            else
            {
                Vector3 size = targetBounds.size;
                diameter = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) *
                    (1.0f + Padding);
                sphere.transform.position = targetBounds.center;
            }

            sphere.transform.rotation = Quaternion.identity;
            sphere.transform.localScale =
                Vector3.one * Mathf.Max(0.01f, diameter);
        }

        private void ApplyColor()
        {
            if (instanceMaterial == null)
            {
                return;
            }

            Color color;

            switch (State)
            {
                case PowerTargetHighlightState.Connectable:
                    color = ConnectableColor;
                    break;
                case PowerTargetHighlightState.ConnectedToThis:
                    color = ConnectedToThisColor;
                    break;
                case PowerTargetHighlightState.ConnectedToOther:
                    color = ConnectedToOtherColor;
                    break;
                case PowerTargetHighlightState.Occupied:
                    color = OccupiedColor;
                    break;
                case PowerTargetHighlightState.Incompatible:
                    color = IncompatibleColor;
                    break;
                case PowerTargetHighlightState.SelectedForDisconnect:
                    color = SelectedForDisconnectColor;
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
            Hide();
        }

        private void OnDestroy()
        {
            if (sphere != null)
            {
                Destroy(sphere);
                sphere = null;
            }

            if (instanceMaterial != null)
            {
                Destroy(instanceMaterial);
                instanceMaterial = null;
            }
        }
    }
}
