using System;
using UnityEngine;
using NaughtyAttributes;
using System.Collections.Generic;
using Coursework_Master_Degree.Items.Computing;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.Part;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Power endpoint for an item. Power items already carry this component;
    /// printer/PC roots receive it from <see cref="PowerSystem"/> at runtime.
    /// The component owns the item's outlets, identifies its free plugs, and
    /// drives lamp/battery/switch visuals. Connectivity itself is resolved by
    /// <see cref="PowerSystem"/> so the item does not need to know the whole
    /// electrical graph.
    /// </summary>
    public class ItemPowerDataHolder : MonoBehaviour
    {
        // naughty attributes enableif / disableif states
        private bool NotEnabled => false;
        private bool Enabled => true;

        public ItemType ItemType;

        [ShowIf("IsPowerReceivingItem")]
        [EnableIf("NotEnabled")]
        [Tooltip("Determines power delivery state")]
        public bool IsPowered = false;

        [ShowIf("IsPowerDeliveringItem")]
        public List<Transform> PlugLocationsList = new List<Transform>();

        [ShowIf("IsEmittingItem")]
        public MeshRenderer EmitterMeshRenderer;

        [ShowIf("IsPowerControllingItem")]
        [EnableIf("NotEnabled")]
        [Tooltip("Determines power control state")]
        public bool IsOn = false;

        [ShowIf("IsTogglingItem")]
        public ItemPartToRotations TumblerToRotations;

        [Header("Runtime visuals")]
        [ShowIf("IsEmittingItem")]
        public Color EmitterColor = new Color(1.0f, 0.88f, 0.68f);

        [ShowIf("IsEmittingItem")]
        [Min(0.0f)]
        public float EmitterIntensity = 2.4f;

        [ShowIf("IsBatteryItem")]
        public Vector3 BatteryIndicatorLocalPosition =
            new Vector3(0.0f, 0.015f, 0.02f);

        private ItemDataHolder itemData;
        private readonly List<PowerSocket> sockets = new List<PowerSocket>();
        private readonly List<ItemPowerDataHolder> connectedLamps =
            new List<ItemPowerDataHolder>();

        private ItemPowerDataHolder controllingSwitch;
        private PowerSwitchInteractions switchInteractions;
        private PowerBatteryInteractions batteryInteractions;

        private Material emitterMaterial;
        private Light emitterLight;
        private GameObject batteryIndicator;
        private MeshRenderer batteryIndicatorRenderer;
        private Material batteryIndicatorMaterial;

        private Transform tumbler;
        private Quaternion tumblerTarget;
        private bool tumblerResolved;
        private bool visualDirty = true;
        private int lastIndicatorState = -1;

        public ItemPowerDataHolder ControllingSwitch => controllingSwitch;
        public IReadOnlyList<ItemPowerDataHolder> ConnectedLamps =>
            connectedLamps;
        public ItemDataHolder ItemData => itemData;

        public bool HasPower => IsPowered;

        public bool IsPowerReceivingItem()
        {
            return
                ItemType == ItemType.ExtensionCord ||
                ItemType == ItemType.FluorescentLamp ||
                ItemType == ItemType.LEDLamp ||
                ItemType == ItemType.WallSocket ||
                IsDeviceItem();
        }

        public bool IsPowerDeliveringItem()
        {
            return
                ItemType == ItemType.ExtensionCord ||
                ItemType == ItemType.WallSocket;
        }

        public bool IsEmittingItem()
        {
            return
                ItemType == ItemType.FluorescentLamp ||
                ItemType == ItemType.LEDLamp;
        }

        public bool IsPowerControllingItem()
        {
            return ItemType == ItemType.WallSwitch;
        }

        public bool IsTogglingItem()
        {
            return IsPowerControllingItem() || IsBatteryItem();
        }

        public bool IsBatteryItem()
        {
            return ItemType == ItemType.BatteryCloset;
        }

        public bool IsDeviceItem()
        {
            return
                ItemType == ItemType.Printer ||
                ItemType == ItemType.PC ||
                ItemType == ItemType.Laptop ||
                ItemType == ItemType.Smartphone ||
                ItemType == ItemType.Tablet;
        }

        public bool IsMountablePowerItem()
        {
            return
                ItemType == ItemType.ExtensionCord ||
                ItemType == ItemType.FluorescentLamp ||
                ItemType == ItemType.LEDLamp ||
                ItemType == ItemType.WallSocket ||
                ItemType == ItemType.WallSwitch;
        }

        public PowerSurfaceMount SurfaceMount
        {
            get
            {
                switch (ItemType)
                {
                    case ItemType.WallSocket:
                    case ItemType.WallSwitch:
                        return PowerSurfaceMount.WallOnly;
                    default:
                        return PowerSurfaceMount.Any;
                }
            }
        }

        private void Awake()
        {
            AutoAssign();
            ConfigureRuntime();
        }

        private void Start()
        {
            ConfigureRuntime();
            RefreshPowerVisuals(true);
        }

        private void OnEnable()
        {
            PowerSystem.Register(this);
            RefreshPowerVisuals(true);
        }

        private void OnDisable()
        {
            PowerSystem.Unregister(this);
            PowerSystem.HandleNodeDisabled(this);
        }

        private void OnValidate()
        {
            if (IsAutoPowerDeliveringItem())
            {
                IsPowered = true;
            }
            else if (!Application.isPlaying)
            {
                IsPowered = false;
            }
        }

        private void Update()
        {
            AnimateTumbler();
            RefreshPowerVisuals();
        }

        private void AutoAssign()
        {
            if (itemData == null)
            {
                itemData = GetComponent<ItemDataHolder>();
            }

            if (itemData == null)
            {
                itemData = GetComponentInParent<ItemDataHolder>(true);
            }
        }

        /// <summary>
        /// Re-reads the item identity and makes sure runtime outlets,
        /// interactions and visuals exist. Safe to call more than once.
        /// </summary>
        public void ConfigureRuntime()
        {
            AutoAssign();
            ResolveItemType();

            if (IsPowerDeliveringItem())
            {
                EnsureOutletSockets();
            }

            EnsureInteractions();
            EnsureTumbler();
            EnsureEmitterVisual();
            EnsureBatteryIndicator();
        }

        public void ResolveItemType()
        {
            if (itemData == null || itemData.ItemMetaData == null)
            {
                return;
            }

            string id = itemData.ItemMetaData.Id ?? string.Empty;

            if (id.IndexOf("battery_closet_adapter",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ItemType = ItemType.BatteryClosetAdapter;
                return;
            }

            if (id.IndexOf("battery_closet",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ItemType = ItemType.BatteryCloset;
                return;
            }

            if (id.IndexOf("extension_cord",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ItemType = ItemType.ExtensionCord;
                return;
            }

            if (id.IndexOf("fluorescent_lamp",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ItemType = ItemType.FluorescentLamp;
                return;
            }

            if (id.IndexOf("led_lamp",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ItemType = ItemType.LEDLamp;
                return;
            }

            if (id.IndexOf("wall_socket",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ItemType = ItemType.WallSocket;
                return;
            }

            if (id.IndexOf("wall_switch",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ItemType = ItemType.WallSwitch;
                return;
            }

            if (GetComponent<Printer>() != null)
            {
                ItemType = ItemType.Printer;
                return;
            }

            if (GetComponent<Device>() != null)
            {
                ItemComputingDataHolder computing =
                    GetComponent<ItemComputingDataHolder>();

                if (computing != null)
                {
                    switch (computing.ItemType)
                    {
                        case ItemType.Laptop:
                        case ItemType.PC:
                        case ItemType.Smartphone:
                        case ItemType.Tablet:
                            ItemType = computing.ItemType;
                            return;
                    }
                }

                ItemType = ItemType.PC;
            }
        }

        private void EnsureInteractions()
        {
            if (IsPowerControllingItem() && switchInteractions == null)
            {
                switchInteractions =
                    GetComponent<PowerSwitchInteractions>();

                if (switchInteractions == null)
                {
                    switchInteractions =
                        gameObject.AddComponent<PowerSwitchInteractions>();
                }

                switchInteractions.Bind(this);
            }

            if (IsBatteryItem() && batteryInteractions == null)
            {
                batteryInteractions =
                    GetComponent<PowerBatteryInteractions>();

                if (batteryInteractions == null)
                {
                    batteryInteractions =
                        gameObject.AddComponent<PowerBatteryInteractions>();
                }

                batteryInteractions.Bind(this);
            }
        }

        private void EnsureOutletSockets()
        {
            if (PlugLocationsList == null)
            {
                return;
            }

            for (int index = 0; index < PlugLocationsList.Count; index++)
            {
                Transform location = PlugLocationsList[index];

                if (location == null)
                {
                    continue;
                }

                PowerSocket socket = location.GetComponent<PowerSocket>();

                if (socket == null)
                {
                    socket = location.gameObject.AddComponent<PowerSocket>();
                }

                socket.Configure(this, location, PowerSocketKind.Outlet);
                RegisterSocket(socket);
            }
        }

        public void RegisterSocket(PowerSocket socket)
        {
            if (socket != null && !sockets.Contains(socket))
            {
                sockets.Add(socket);
            }
        }

        public void UnregisterSocket(PowerSocket socket)
        {
            if (socket != null)
            {
                sockets.Remove(socket);
            }
        }

        public bool SetPowered(bool powered)
        {
            if (IsPowered == powered)
            {
                return false;
            }

            IsPowered = powered;
            visualDirty = true;
            return true;
        }

        public void SetOn(bool isOn)
        {
            if (IsOn == isOn)
            {
                return;
            }

            IsOn = isOn;
            visualDirty = true;
            UpdateTumblerTarget();

            PowerSystem.NotifyChanged();
        }

        public void ToggleOnState()
        {
            SetOn(!IsOn);
        }

        public void MarkVisualDirty()
        {
            visualDirty = true;
        }

        public string TryConnectLamp(ItemPowerDataHolder lamp)
        {
            if (lamp == null || !lamp.IsEmittingItem())
            {
                return "Only lamps can be controlled by a wall switch.";
            }

            if (lamp == this)
            {
                return "A switch cannot control itself.";
            }

            if (lamp.controllingSwitch == this)
            {
                return "This lamp is already connected to this switch.";
            }

            if (lamp.controllingSwitch != null)
            {
                return "This lamp is already connected to another switch.";
            }

            lamp.controllingSwitch = this;

            if (!connectedLamps.Contains(lamp))
            {
                connectedLamps.Add(lamp);
            }

            PowerSystem.NotifyChanged();
            return null;
        }

        public string TryDisconnectLamp(ItemPowerDataHolder lamp)
        {
            if (lamp == null || !lamp.IsEmittingItem())
            {
                return "Only lamps can be controlled by a wall switch.";
            }

            if (lamp.controllingSwitch != this)
            {
                return "This lamp is not connected to this switch.";
            }

            lamp.controllingSwitch = null;
            connectedLamps.Remove(lamp);

            PowerSystem.NotifyChanged();
            return null;
        }

        public void DisconnectAllLamps()
        {
            for (int index = connectedLamps.Count - 1; index >= 0; index--)
            {
                ItemPowerDataHolder lamp = connectedLamps[index];

                if (lamp != null)
                {
                    lamp.controllingSwitch = null;
                }
            }

            connectedLamps.Clear();
            PowerSystem.NotifyChanged();
        }

        public bool IsAutoPowerDeliveringItem()
        {
            return ItemType == ItemType.WallSocket;
        }

        private void EnsureTumbler()
        {
            if (tumblerResolved || !IsTogglingItem())
            {
                return;
            }

            tumblerResolved = true;

            if (TumblerToRotations == null)
            {
                TumblerToRotations = new ItemPartToRotations();
            }

            if (TumblerToRotations.ItemPart == null)
            {
                Transform found = FindChildByName(transform, "tumbler");

                if (found != null)
                {
                    TumblerToRotations.ItemPart = found.gameObject;
                }
            }

            if (TumblerToRotations.ItemPart == null)
            {
                return;
            }

            tumbler = TumblerToRotations.ItemPart.transform;

            if (TumblerToRotations.RotationState1 ==
                TumblerToRotations.RotationState2)
            {
                TumblerToRotations.RotationState2 = IsBatteryItem()
                    ? new Vector3(0.0f, 0.0f, -30.0f)
                    : new Vector3(20.0f, 0.0f, 0.0f);
            }

            tumbler.localRotation = Quaternion.Euler(
                IsOn
                    ? TumblerToRotations.RotationState2
                    : TumblerToRotations.RotationState1);
            UpdateTumblerTarget();
        }

        private void UpdateTumblerTarget()
        {
            if (tumbler == null || TumblerToRotations == null)
            {
                return;
            }

            tumblerTarget = Quaternion.Euler(
                IsOn
                    ? TumblerToRotations.RotationState2
                    : TumblerToRotations.RotationState1);
        }

        private void AnimateTumbler()
        {
            if (tumbler == null)
            {
                return;
            }

            tumbler.localRotation = Quaternion.Slerp(
                tumbler.localRotation,
                tumblerTarget,
                1.0f - Mathf.Exp(-14.0f * Time.deltaTime));
        }

        private void EnsureEmitterVisual()
        {
            if (!IsEmittingItem() || EmitterMeshRenderer == null)
            {
                return;
            }

            if (emitterMaterial == null)
            {
                emitterMaterial = new Material(EmitterMeshRenderer.sharedMaterial);
                emitterMaterial.EnableKeyword("_EMISSION");
                EmitterMeshRenderer.sharedMaterial = emitterMaterial;
            }

            if (emitterLight == null)
            {
                emitterLight = GetComponentInChildren<Light>(true);

                if (emitterLight == null)
                {
                    GameObject lightObject =
                        new GameObject("power_emitter_light");
                    lightObject.transform.SetParent(
                        EmitterMeshRenderer.transform,
                        false);

                    emitterLight = lightObject.AddComponent<Light>();
                    emitterLight.type = LightType.Point;
                    emitterLight.shadows = LightShadows.None;
                    emitterLight.range = Mathf.Max(
                        1.0f,
                        EmitterMeshRenderer.bounds.size.magnitude);
                    emitterLight.intensity = 0.0f;
                    emitterLight.color = EmitterColor;
                }
            }
        }

        private void EnsureBatteryIndicator()
        {
            if (!IsBatteryItem() || batteryIndicator != null)
            {
                return;
            }

            Transform diode = FindChildByName(transform, "diode");

            if (diode != null)
            {
                batteryIndicatorRenderer =
                    diode.GetComponentInChildren<MeshRenderer>(true);

                if (batteryIndicatorRenderer != null)
                {
                    batteryIndicator = batteryIndicatorRenderer.gameObject;
                    CreateBatteryIndicatorMaterial();
                    return;
                }
            }

            MeshRenderer authoredIndicator = FindAuthoredBatteryIndicator();

            if (authoredIndicator != null)
            {
                batteryIndicatorRenderer = authoredIndicator;
                batteryIndicator = authoredIndicator.gameObject;
                CreateBatteryIndicatorMaterial();
                return;
            }

            batteryIndicator = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            batteryIndicator.name = "battery_power_indicator";
            batteryIndicator.hideFlags = HideFlags.DontSave;
            batteryIndicator.transform.SetParent(transform, false);
            batteryIndicator.transform.localPosition =
                BatteryIndicatorLocalPosition;
            batteryIndicator.transform.localRotation = Quaternion.identity;
            batteryIndicator.transform.localScale = Vector3.one * 0.012f;

            Collider indicatorCollider =
                batteryIndicator.GetComponent<Collider>();

            if (indicatorCollider != null)
            {
                Destroy(indicatorCollider);
            }

            batteryIndicatorRenderer =
                batteryIndicator.GetComponent<MeshRenderer>();

            CreateBatteryIndicatorMaterial();
        }

        private void CreateBatteryIndicatorMaterial()
        {
            if (batteryIndicatorRenderer == null)
            {
                return;
            }

            batteryIndicatorMaterial = new Material(
                batteryIndicatorRenderer.sharedMaterial);
            batteryIndicatorMaterial.EnableKeyword("_EMISSION");
            batteryIndicatorRenderer.sharedMaterial = batteryIndicatorMaterial;
        }

        private MeshRenderer FindAuthoredBatteryIndicator()
        {
            MeshRenderer[] renderers =
                GetComponentsInChildren<MeshRenderer>(true);

            for (int index = 0; index < renderers.Length; index++)
            {
                MeshRenderer renderer = renderers[index];

                if (renderer == null ||
                    renderer.sharedMaterials == null ||
                    renderer.name.IndexOf(
                        "tumbler",
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                Material[] materials = renderer.sharedMaterials;

                if (materials.Length != 1)
                {
                    continue;
                }

                Material material = materials[0];

                if (material == null)
                {
                    continue;
                }

                string materialName = material.name;

                if (materialName.IndexOf(
                        "diode",
                        StringComparison.OrdinalIgnoreCase) >= 0 ||
                    materialName.IndexOf(
                        "indicator",
                        StringComparison.OrdinalIgnoreCase) >= 0 ||
                    materialName.IndexOf(
                        "led",
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return renderer;
                }
            }

            return null;
        }

        private void RefreshPowerVisuals(bool force = false)
        {
            if (!force && !visualDirty)
            {
                return;
            }

            visualDirty = false;

            if (IsEmittingItem())
            {
                RefreshEmitterVisual();
            }

            if (IsBatteryItem())
            {
                RefreshBatteryIndicator();
            }
        }

        private void RefreshEmitterVisual()
        {
            if (emitterMaterial == null)
            {
                return;
            }

            Color emission = IsPowered
                ? EmitterColor * EmitterIntensity
                : Color.black;

            if (emitterMaterial.HasProperty("_EmissionColor"))
            {
                emitterMaterial.SetColor("_EmissionColor", emission);
            }

            if (emitterMaterial.HasProperty("_BaseColor"))
            {
                emitterMaterial.SetColor(
                    "_BaseColor",
                    Color.Lerp(Color.black, EmitterColor, IsPowered ? 0.7f : 0.0f));
            }

            if (emitterLight != null)
            {
                emitterLight.enabled = IsPowered;
                emitterLight.intensity = IsPowered
                    ? Mathf.Max(0.1f, EmitterIntensity * 0.6f)
                    : 0.0f;
                emitterLight.color = EmitterColor;
            }
        }

        private void RefreshBatteryIndicator()
        {
            if (batteryIndicatorMaterial == null)
            {
                return;
            }

            int state = IsOn
                ? (PowerSystem.IsBatteryPoweringPrinter(this) ? 2 : 1)
                : 0;

            if (state == lastIndicatorState)
            {
                return;
            }

            lastIndicatorState = state;

            Color color = state switch
            {
                2 => new Color(0.20f, 1.00f, 0.30f),
                1 => new Color(1.00f, 0.65f, 0.10f),
                _ => new Color(1.00f, 0.12f, 0.10f)
            };

            Color emission = color * 3.0f;

            if (batteryIndicatorMaterial.HasProperty("_EmissionColor"))
            {
                batteryIndicatorMaterial.SetColor(
                    "_EmissionColor",
                    emission);
            }

            if (batteryIndicatorMaterial.HasProperty("_BaseColor"))
            {
                batteryIndicatorMaterial.SetColor("_BaseColor", color);
            }

            if (batteryIndicatorMaterial.HasProperty("_Color"))
            {
                batteryIndicatorMaterial.SetColor("_Color", color);
            }
        }

        private static Transform FindChildByName(
            Transform root,
            string token)
        {
            if (root == null || string.IsNullOrEmpty(token))
            {
                return null;
            }

            Transform[] children = root.GetComponentsInChildren<Transform>(true);

            for (int index = 0; index < children.Length; index++)
            {
                Transform child = children[index];

                if (child != root &&
                    child.name.IndexOf(
                        token,
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return child;
                }
            }

            return null;
        }

        private void OnDestroy()
        {
            if (emitterMaterial != null)
            {
                Destroy(emitterMaterial);
                emitterMaterial = null;
            }

            if (batteryIndicatorMaterial != null)
            {
                Destroy(batteryIndicatorMaterial);
                batteryIndicatorMaterial = null;
            }

            if (batteryIndicator != null)
            {
                Destroy(batteryIndicator);
                batteryIndicator = null;
            }
        }
    }
}
