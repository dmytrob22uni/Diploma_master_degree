using UnityEngine;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// A lamp that can be connected to a <see cref="WallSwitch"/>. While it
    /// has no switch it stays off. A switch controls all lamps connected to
    /// it, including their runtime light and emissive material.
    /// </summary>
    [DisallowMultipleComponent]
    public class LightFixture : MonoBehaviour
    {
        private static readonly int EmissionColorId =
            Shader.PropertyToID("_EmissionColor");

        [Header("References")]
        public ItemDataHolder ItemData;
        public ItemPowerDataHolder Power;
        public Light LightSource;
        public MeshRenderer EmitRenderer;

        [Header("Light")]
        public Color LightColor = new Color(1.0f, 0.94f, 0.82f);
        [Min(0.0f)]
        public float LightIntensity = 1.5f;
        [Min(0.01f)]
        public float LightRange = 6.0f;
        [Min(0.0f)]
        public float EmissionIntensity = 2.0f;

        public WallSwitch BoundSwitch { get; private set; }
        public bool IsOn { get; private set; }

        public string DisplayName
        {
            get
            {
                if (ItemData != null &&
                    ItemData.ItemMetaData != null &&
                    !string.IsNullOrWhiteSpace(ItemData.ItemMetaData.Name))
                {
                    return ItemData.ItemMetaData.Name;
                }

                return gameObject.name;
            }
        }

        private Material emissionMaterial;
        private bool ownsEmissionMaterial;
        private bool ownsLightSource;

        private void Awake()
        {
            AutoAssign();
            EnsureLightSource();
            EnsureEmissionMaterial();
            RefreshPowerState();
        }

        private void OnEnable()
        {
            RefreshPowerState();
        }

        private void OnDestroy()
        {
            WallSwitch previousSwitch = BoundSwitch;
            BoundSwitch = null;

            if (previousSwitch != null)
            {
                previousSwitch.ForgetLamp(this);
            }

            if (ownsEmissionMaterial && emissionMaterial != null)
            {
                Destroy(emissionMaterial);
                emissionMaterial = null;
            }

            if (ownsLightSource && LightSource != null)
            {
                Destroy(LightSource.gameObject);
                LightSource = null;
            }
        }

        public bool TryBindToSwitch(WallSwitch wallSwitch)
        {
            if (wallSwitch == null || BoundSwitch != null)
            {
                return false;
            }

            BoundSwitch = wallSwitch;
            RefreshPowerState();
            return true;
        }

        public void UnbindFromSwitch(WallSwitch wallSwitch)
        {
            if (wallSwitch == null || BoundSwitch != wallSwitch)
            {
                return;
            }

            BoundSwitch = null;
            RefreshPowerState();
        }

        /// <summary>
        /// Detaches the lamp before it is sold or destroyed.
        /// </summary>
        public void DetachForRemoval()
        {
            WallSwitch previousSwitch = BoundSwitch;
            BoundSwitch = null;

            if (previousSwitch != null)
            {
                previousSwitch.ForgetLamp(this);
            }

            SetOn(false);
        }

        public void RefreshPowerState()
        {
            bool shouldBeOn = BoundSwitch != null && BoundSwitch.IsOn;
            SetOn(shouldBeOn);
        }

        private void SetOn(bool isOn)
        {
            IsOn = isOn;

            if (LightSource != null)
            {
                LightSource.enabled = isOn;
            }

            ApplyEmission(isOn);
        }

        private void ApplyEmission(bool isOn)
        {
            if (emissionMaterial == null ||
                !emissionMaterial.HasProperty(EmissionColorId))
            {
                return;
            }

            Color emission = isOn
                ? LightColor * Mathf.Max(0.0f, EmissionIntensity)
                : Color.black;

            emissionMaterial.SetColor(EmissionColorId, emission);
        }

        private void EnsureLightSource()
        {
            if (LightSource == null)
            {
                LightSource = GetComponentInChildren<Light>(true);
            }

            if (LightSource != null)
            {
                return;
            }

            GameObject lightObject = new GameObject("runtime_light");
            lightObject.transform.SetParent(transform, false);

            if (EmitRenderer != null)
            {
                lightObject.transform.position = EmitRenderer.bounds.center;
            }

            Light runtimeLight = lightObject.AddComponent<Light>();
            runtimeLight.type = LightType.Point;
            runtimeLight.color = LightColor;
            runtimeLight.intensity = LightIntensity;
            runtimeLight.range = LightRange;
            runtimeLight.shadows = LightShadows.None;

            LightSource = runtimeLight;
            ownsLightSource = true;
        }

        private void EnsureEmissionMaterial()
        {
            if (EmitRenderer == null)
            {
                return;
            }

            Material source = EmitRenderer.sharedMaterial;

            if (source == null || !source.HasProperty(EmissionColorId))
            {
                return;
            }

            emissionMaterial = new Material(source)
            {
                name = source.name + " (runtime emission)"
            };

            emissionMaterial.EnableKeyword("_EMISSION");
            EmitRenderer.sharedMaterial = emissionMaterial;
            ownsEmissionMaterial = true;
        }

        private void AutoAssign()
        {
            if (ItemData == null)
            {
                ItemData = GetComponent<ItemDataHolder>();
            }

            if (Power == null)
            {
                Power = GetComponent<ItemPowerDataHolder>();
            }

            if (EmitRenderer == null && Power != null)
            {
                EmitRenderer = Power.EmitterMeshRenderer;
            }
        }
    }
}
