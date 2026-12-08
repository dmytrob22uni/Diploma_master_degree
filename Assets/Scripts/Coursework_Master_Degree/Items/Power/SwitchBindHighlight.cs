using UnityEngine;
using UnityEngine.Rendering;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Items.Power
{
    public enum LightFixtureBindHighlightState
    {
        Hidden,
        Bindable,
        BoundToThisSwitch,
        BoundToOtherSwitch,
        SelectedForUnbind
    }

    /// <summary>
    /// Translucent cube drawn around a lamp during switch connection. The
    /// cube has no collider; targeting uses its bounds instead, matching the
    /// cubical connection volume requested for lamps.
    /// </summary>
    public class SwitchBindHighlight : MonoBehaviour
    {
        [Tooltip("Root used to measure the lamp bounds. Defaults to this transform.")]
        public Transform BoundsRoot;

        [Tooltip("Extra cube size as a fraction of the lamp bounds.")]
        [Range(0.0f, 0.5f)]
        public float Padding = 0.12f;

        [Tooltip("Minimum world size of the targeting cube.")]
        [Min(0.01f)]
        public float MinimumSize = 0.24f;

        [Tooltip("Optional material. A transparent runtime material is created when empty.")]
        public Material CubeMaterial;

        [Range(0.0f, 1.0f)]
        public float Opacity = 0.10f;

        [Range(0.0f, 1.0f)]
        public float HoverOpacity = 0.22f;

        [Header("State colours")]
        public Color BindableColor = new Color(0.10f, 0.90f, 1.00f);
        public Color BoundToThisSwitchColor = new Color(0.20f, 1.00f, 0.30f);
        public Color BoundToOtherSwitchColor = new Color(1.00f, 0.20f, 0.20f);
        public Color SelectedForUnbindColor = new Color(1.00f, 0.65f, 0.10f);

        public LightFixtureBindHighlightState State { get; private set; } =
            LightFixtureBindHighlightState.Hidden;

        public bool IsHovered { get; private set; }

        private GameObject cube;
        private MeshRenderer cubeRenderer;
        private Material instanceMaterial;
        private Bounds targetBounds;
        private bool hasBounds;

        private void Awake()
        {
            if (BoundsRoot == null)
            {
                BoundsRoot = transform;
            }

            CreateCube();
            Hide();
        }

        private void LateUpdate()
        {
            if (State == LightFixtureBindHighlightState.Hidden || cube == null)
            {
                return;
            }

            FollowTarget();
        }

        public void Show(LightFixtureBindHighlightState state)
        {
            if (!Application.isPlaying)
            {
                return;
            }

            State = state;
            EnsureCube();
            FollowTarget();

            if (cube != null)
            {
                cube.SetActive(true);
                ApplyColor();
            }
        }

        public void Hide()
        {
            State = LightFixtureBindHighlightState.Hidden;
            IsHovered = false;

            if (cube != null)
            {
                cube.SetActive(false);
            }
        }

        public void SetHovered(bool hovered)
        {
            IsHovered = hovered;
            ApplyColor();
        }

        /// <summary>
        /// The cubical connection volume used by switch targeting.
        /// </summary>
        public bool TryGetTargetBounds(out Bounds bounds)
        {
            if (State == LightFixtureBindHighlightState.Hidden)
            {
                bounds = default;
                return false;
            }

            RefreshBounds();

            Vector3 size = targetBounds.size;
            float side = Mathf.Max(
                MinimumSize,
                Mathf.Max(size.x, Mathf.Max(size.y, size.z)) *
                (1.0f + Padding));

            bounds = new Bounds(
                targetBounds.center,
                Vector3.one * side);
            return true;
        }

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
                    renderer == cubeRenderer ||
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
                    Vector3.one * 0.25f);
            }

            targetBounds = bounds;
            hasBounds = true;
        }

        private void EnsureCube()
        {
            if (cube == null)
            {
                CreateCube();
            }
        }

        private void CreateCube()
        {
            if (cube != null)
            {
                return;
            }

            cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "lamp_bind_highlight_cube";
            cube.hideFlags = HideFlags.DontSave;

            int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
            if (ignoreRaycast >= 0)
            {
                cube.layer = ignoreRaycast;
            }

            Collider cubeCollider = cube.GetComponent<Collider>();
            if (cubeCollider != null)
            {
                Destroy(cubeCollider);
            }

            cubeRenderer = cube.GetComponent<MeshRenderer>();
            if (cubeRenderer != null)
            {
                cubeRenderer.shadowCastingMode = ShadowCastingMode.Off;
                cubeRenderer.receiveShadows = false;

                instanceMaterial = CubeMaterial != null
                    ? new Material(CubeMaterial)
                    : RuntimeTransparentMaterial.Create(
                        "lamp_bind_highlight_runtime",
                        Color.white);

                cubeRenderer.sharedMaterial = instanceMaterial;

                if (instanceMaterial != null)
                {
                    instanceMaterial.renderQueue =
                        (int)RenderQueue.Transparent;
                }
            }

            cube.SetActive(false);
        }

        private void FollowTarget()
        {
            if (cube == null)
            {
                return;
            }

            if (!hasBounds)
            {
                RefreshBounds();
            }

            Vector3 size = targetBounds.size * (1.0f + Padding);
            size = new Vector3(
                Mathf.Max(MinimumSize, size.x),
                Mathf.Max(MinimumSize, size.y),
                Mathf.Max(MinimumSize, size.z));

            cube.transform.position = targetBounds.center;
            cube.transform.rotation = Quaternion.identity;
            cube.transform.localScale = Vector3.one * Mathf.Max(
                0.01f,
                Mathf.Max(size.x, Mathf.Max(size.y, size.z)));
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
                case LightFixtureBindHighlightState.Bindable:
                    color = BindableColor;
                    break;
                case LightFixtureBindHighlightState.BoundToThisSwitch:
                    color = BoundToThisSwitchColor;
                    break;
                case LightFixtureBindHighlightState.BoundToOtherSwitch:
                    color = BoundToOtherSwitchColor;
                    break;
                case LightFixtureBindHighlightState.SelectedForUnbind:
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
            State = LightFixtureBindHighlightState.Hidden;

            if (cube != null)
            {
                cube.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            if (cube != null)
            {
                Destroy(cube);
                cube = null;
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
