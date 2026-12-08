using System.Collections.Generic;
using UnityEngine;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// A lamp that can be connected to a <see cref="WallSwitch"/>. While it
    /// has no switch it stays off. A switch controls all lamps connected to
    /// it through the emissive bulb/tube materials; an authored illumination
    /// light is optional.
    /// </summary>
    [DisallowMultipleComponent]
    public class LightFixture : MonoBehaviour
    {
        private static readonly int EmissionColorId =
            Shader.PropertyToID("_EmissionColor");

        [Header("References")]
        public ItemDataHolder ItemData;
        public ItemPowerDataHolder Power;
        public MeshRenderer EmitRenderer;

        [Header("Emission")]
        public Color LightColor = new Color(1.0f, 0.94f, 0.82f);
        [Min(0.0f)]
        public float EmissionIntensity = 3.0f;

        [Header("Optional illumination light")]
        [Tooltip("Optional authored light. Leave empty to use only the emissive emitter mesh.")]
        public Light LightSource;
        [Tooltip("Create a point light when no authored light is assigned.")]
        public bool CreateLightIfMissing = false;
        [Min(0.0f)]
        public float LightIntensity = 1.5f;
        [Min(0.01f)]
        public float LightRange = 6.0f;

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

        private readonly List<Material> emissionMaterials = new List<Material>();
        private bool ownsLightSource;

        private void Awake()
        {
            AutoAssign();
            EnsureLightSource();
            EnsureEmissionMaterials();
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

            foreach (Material material in emissionMaterials)
            {
                if (material != null)
                {
                    Destroy(material);
                }
            }

            emissionMaterials.Clear();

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
            Color emission = isOn
                ? LightColor * Mathf.Max(0.0f, EmissionIntensity)
                : Color.black;

            foreach (Material material in emissionMaterials)
            {
                if (material != null &&
                    material.HasProperty(EmissionColorId))
                {
                    material.SetColor(EmissionColorId, emission);
                }
            }
        }

        private void EnsureLightSource()
        {
            if (LightSource == null)
            {
                LightSource = GetComponentInChildren<Light>(true);
            }

            if (LightSource != null || !CreateLightIfMissing)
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

        private void EnsureEmissionMaterials()
        {
            if (EmitRenderer == null)
            {
                return;
            }

            Material[] sourceMaterials = EmitRenderer.sharedMaterials;

            if (sourceMaterials == null || sourceMaterials.Length == 0)
            {
                return;
            }

            Material[] runtimeMaterials = new Material[sourceMaterials.Length];

            for (int index = 0; index < sourceMaterials.Length; index++)
            {
                Material source = sourceMaterials[index];

                if (source == null || !source.HasProperty(EmissionColorId))
                {
                    runtimeMaterials[index] = source;
                    continue;
                }

                Material emissionMaterial = new Material(source)
                {
                    name = source.name + " (runtime emission)"
                };

                emissionMaterial.EnableKeyword("_EMISSION");
                emissionMaterial.globalIlluminationFlags =
                    MaterialGlobalIlluminationFlags.RealtimeEmissive;

                runtimeMaterials[index] = emissionMaterial;
                emissionMaterials.Add(emissionMaterial);
            }

            EmitRenderer.sharedMaterials = runtimeMaterials;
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
