using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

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
        private const string EmissionTemplatePath = "Lighting/lamp_emission";

        private static readonly int EmissionColorId =
            Shader.PropertyToID("_EmissionColor");
        private static Material emissionTemplate;
        private static bool triedToLoadEmissionTemplate;

        [Header("References")]
        public ItemDataHolder ItemData;
        public ItemPowerDataHolder Power;
        public MeshRenderer EmitRenderer;

        [Header("Emission")]
        public Color LightColor = new Color(1.0f, 0.94f, 0.82f);
        [Min(0.0f)]
        public float EmissionIntensity = 3.0f;

        [Header("Illumination")]
        [Tooltip("Optional authored light. Leave empty to generate a light rig.")]
        public Light LightSource;
        [Tooltip("Create dynamic point-light rigs when no authored light exists.")]
        public bool CreateLightIfMissing = true;
        [Min(0.0f)]
        [Tooltip("Total generated light strength. Tube lights split this value evenly.")]
        public float LightIntensity = 9.0f;
        [Min(0.01f)]
        [Tooltip("World-space range of each generated light.")]
        public float LightRange = 16.0f;
        [Min(1)]
        [Tooltip("Number of spot lights distributed along a fluorescent tube.")]
        public int TubeLightCount = 4;
        [Range(1.0f, 179.0f)]
        [Tooltip("Full outer cone angle of generated spot lights.")]
        public float SpotOuterAngle = 140.0f;
        [Range(0.0f, 179.0f)]
        [Tooltip("Full inner cone angle of generated spot lights.")]
        public float SpotInnerAngle = 70.0f;

        [Header("Shadows")]
        [Tooltip("Cast shadows from generated lamp lights.")]
        public bool CastShadows = true;
        [Range(0.0f, 1.0f)]
        public float ShadowStrength = 0.85f;
        [Min(0.0f)]
        public float ShadowBias = 0.03f;
        [Min(0.0f)]
        public float ShadowNormalBias = 0.25f;
        [Min(0.0f)]
        public float ShadowNearPlane = 0.2f;
        [Range(0, 2)]
        [Tooltip("0 = low, 1 = medium, 2 = high URP additional-light shadow tier.")]
        public int ShadowResolutionTier = 1;
        [Min(0)]
        [Tooltip("How many generated tube lights may cast shadows. One central light is enough.")]
        public int ShadowCasterLightCount = 1;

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
        private readonly List<Light> illuminationLights = new List<Light>();
        private Material[] originalMaterials = System.Array.Empty<Material>();
        private Material[] emissiveMaterials = System.Array.Empty<Material>();
        private GameObject runtimeLightRig;

        private void Awake()
        {
            AutoAssign();
            EnsureIlluminationLights();
            CaptureOriginalMaterials();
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
            illuminationLights.Clear();
            emissiveMaterials = System.Array.Empty<Material>();
            originalMaterials = System.Array.Empty<Material>();

            if (runtimeLightRig != null)
            {
                Destroy(runtimeLightRig);
                runtimeLightRig = null;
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

            foreach (Light light in illuminationLights)
            {
                if (light != null)
                {
                    light.enabled = isOn;
                }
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

            if (EmitRenderer == null)
            {
                return;
            }

            Material[] targetMaterials = isOn &&
                emissiveMaterials.Length > 0
                    ? emissiveMaterials
                    : originalMaterials;

            if (targetMaterials.Length > 0)
            {
                EmitRenderer.sharedMaterials = targetMaterials;
            }
        }

        private void EnsureIlluminationLights()
        {
            illuminationLights.Clear();

            if (LightSource != null)
            {
                illuminationLights.Add(LightSource);
            }

            Light[] authoredLights = GetComponentsInChildren<Light>(true);

            foreach (Light light in authoredLights)
            {
                if (light != null && !illuminationLights.Contains(light))
                {
                    illuminationLights.Add(light);
                }
            }

            if (illuminationLights.Count > 0 || !CreateLightIfMissing)
            {
                return;
            }

            CreateRuntimeLightRig();
        }

        private void CreateRuntimeLightRig()
        {
            runtimeLightRig = new GameObject("runtime_lights");
            runtimeLightRig.transform.SetParent(transform, false);

            bool isTube = Power != null &&
                Power.ItemType == ItemType.FluorescentLamp;
            int lightCount = isTube
                ? Mathf.Max(1, TubeLightCount)
                : 1;

            Bounds emitterBounds = GetEmitterLocalBounds();
            float intensity = LightIntensity / Mathf.Max(1, lightCount);
            float frontOffset = Mathf.Max(
                0.03f,
                emitterBounds.size.y * 0.25f);
            float lightY = emitterBounds.max.y + frontOffset;
            float outerSpotAngle = Mathf.Clamp(
                SpotOuterAngle,
                1.0f,
                179.0f);
            float innerSpotAngle = Mathf.Clamp(
                SpotInnerAngle,
                0.0f,
                outerSpotAngle);
            int shadowCasterCount = CastShadows
                ? Mathf.Clamp(ShadowCasterLightCount, 0, lightCount)
                : 0;
            int firstShadowCaster = Mathf.RoundToInt(
                (lightCount - shadowCasterCount) * 0.5f);

            for (int index = 0; index < lightCount; index++)
            {
                float t = lightCount == 1
                    ? 0.5f
                    : (index + 0.5f) / lightCount;
                float x = Mathf.Lerp(
                    emitterBounds.min.x,
                    emitterBounds.max.x,
                    t);

                GameObject lightObject = new GameObject(
                    $"runtime_light_{index}");
                lightObject.transform.SetParent(
                    runtimeLightRig.transform,
                    false);
                lightObject.transform.localPosition = new Vector3(
                    x,
                    lightY,
                    emitterBounds.center.z);
                // The light's local +Z points along the lamp's outward +Y.
                lightObject.transform.localRotation =
                    Quaternion.LookRotation(Vector3.up, Vector3.forward);

                Light runtimeLight = lightObject.AddComponent<Light>();
                runtimeLight.type = LightType.Spot;
                runtimeLight.color = LightColor;
                runtimeLight.intensity = intensity;
                runtimeLight.range = LightRange;
                runtimeLight.spotAngle = outerSpotAngle;
                runtimeLight.innerSpotAngle = innerSpotAngle;

                bool castsShadow = shadowCasterCount > 0 &&
                    index >= firstShadowCaster &&
                    index < firstShadowCaster + shadowCasterCount;

                runtimeLight.shadows = castsShadow
                    ? LightShadows.Soft
                    : LightShadows.None;
                runtimeLight.shadowStrength = ShadowStrength;
                runtimeLight.shadowBias = ShadowBias;
                runtimeLight.shadowNormalBias = ShadowNormalBias;
                runtimeLight.shadowNearPlane = ShadowNearPlane;

                if (castsShadow)
                {
                    UniversalAdditionalLightData lightData =
                        lightObject.GetComponent<UniversalAdditionalLightData>();

                    if (lightData == null)
                    {
                        lightData = lightObject.AddComponent<
                            UniversalAdditionalLightData>();
                    }

                    lightData.additionalLightsShadowResolutionTier =
                        Mathf.Clamp(ShadowResolutionTier, 0, 2);
                }

                runtimeLight.enabled = IsOn;

                illuminationLights.Add(runtimeLight);
            }
        }

        private Bounds GetEmitterLocalBounds()
        {
            if (EmitRenderer == null)
            {
                return new Bounds(Vector3.zero, Vector3.one * 0.1f);
            }

            Bounds rendererBounds = EmitRenderer.localBounds;
            Vector3 min = rendererBounds.min;
            Vector3 max = rendererBounds.max;
            bool found = false;
            Bounds localBounds = new Bounds(Vector3.zero, Vector3.zero);

            for (int index = 0; index < 8; index++)
            {
                Vector3 corner = new Vector3(
                    (index & 1) == 0 ? min.x : max.x,
                    (index & 2) == 0 ? min.y : max.y,
                    (index & 4) == 0 ? min.z : max.z);
                Vector3 worldCorner =
                    EmitRenderer.transform.TransformPoint(corner);
                Vector3 localCorner =
                    transform.InverseTransformPoint(worldCorner);

                if (!found)
                {
                    localBounds = new Bounds(localCorner, Vector3.zero);
                    found = true;
                }
                else
                {
                    localBounds.Encapsulate(localCorner);
                }
            }

            return found
                ? localBounds
                : new Bounds(Vector3.zero, Vector3.one * 0.1f);
        }

        private void CaptureOriginalMaterials()
        {
            originalMaterials = EmitRenderer != null
                ? EmitRenderer.sharedMaterials
                : System.Array.Empty<Material>();

            if (originalMaterials == null)
            {
                originalMaterials = System.Array.Empty<Material>();
            }
        }

        private void EnsureEmissionMaterials()
        {
            if (EmitRenderer == null || originalMaterials.Length == 0)
            {
                return;
            }

            Material baseMaterial = LoadEmissionTemplate();

            if (baseMaterial == null)
            {
                baseMaterial = originalMaterials[0];
            }

            if (baseMaterial == null ||
                !baseMaterial.HasProperty(EmissionColorId))
            {
                return;
            }

            Material emissiveMaterial = new Material(baseMaterial)
            {
                name = baseMaterial.name + " (runtime lamp emission)"
            };

            emissiveMaterial.EnableKeyword("_EMISSION");
            emissiveMaterial.globalIlluminationFlags =
                MaterialGlobalIlluminationFlags.RealtimeEmissive;

            emissiveMaterials = new Material[originalMaterials.Length];

            for (int index = 0; index < emissiveMaterials.Length; index++)
            {
                emissiveMaterials[index] = emissiveMaterial;
            }

            emissionMaterials.Add(emissiveMaterial);
        }

        private static Material LoadEmissionTemplate()
        {
            if (triedToLoadEmissionTemplate)
            {
                return emissionTemplate;
            }

            triedToLoadEmissionTemplate = true;
            emissionTemplate = Resources.Load<Material>(
                EmissionTemplatePath);

            if (emissionTemplate == null)
            {
                Debug.LogError(
                    "[LightFixture] Missing Resources material at " +
                    $"Resources/{EmissionTemplatePath}.");
            }

            return emissionTemplate;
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
