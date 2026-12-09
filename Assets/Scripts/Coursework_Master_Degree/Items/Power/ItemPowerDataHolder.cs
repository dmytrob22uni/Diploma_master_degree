using System;
using UnityEngine;
using NaughtyAttributes;
using System.Collections.Generic;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// On/off power endpoint for an item. Wall sockets, extension cords, PCs
    /// and printers use the same node; the power chain itself is resolved by
    /// <see cref="PowerSystem"/> from the plugs currently inserted in this
    /// item's outlets.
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

        [ShowIf("IsPowerControllingItem")]
        public ItemPartToRotations TumblerToRotations;

        private ItemDataHolder itemData;
        private readonly List<PowerSocket> sockets = new List<PowerSocket>();

        public event Action<ItemPowerDataHolder> PowerStateChanged;

        public ItemDataHolder ItemData
        {
            get
            {
                AutoAssign();
                return itemData;
            }
        }

        public bool HasPower => IsPowered;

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

        public bool IsPowerReceivingItem()
        {
            return
                ItemType == ItemType.ExtensionCord ||
                ItemType == ItemType.FluorescentLamp ||
                ItemType == ItemType.LEDLamp ||
                ItemType == ItemType.WallSocket ||
                IsBatteryItem() ||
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
            return
                ItemType == ItemType.WallSwitch;
        }

        public bool IsBatteryItem()
        {
            return ItemType == ItemType.BatteryCloset;
        }

        public bool IsDeviceItem()
        {
            return
                ItemType == ItemType.PC ||
                ItemType == ItemType.Printer ||
                ItemType == ItemType.Laptop ||
                ItemType == ItemType.Smartphone ||
                ItemType == ItemType.Tablet;
        }

        public bool IsAutoPowerDeliveringItem()
        {
            return ItemType == ItemType.WallSocket;
        }

        public void ConfigureRuntime()
        {
            AutoAssign();

            if (IsPowerDeliveringItem())
            {
                EnsureOutletSockets();
            }
        }

        public void SetPowered(bool powered)
        {
            if (IsPowered == powered)
            {
                return;
            }

            IsPowered = powered;
            PowerStateChanged?.Invoke(this);
        }

        public void ToggleOnState()
        {
            IsOn = !IsOn;
        }

        private void AutoAssign()
        {
            if (itemData == null)
            {
                itemData = GetComponent<ItemDataHolder>();

                if (itemData == null)
                {
                    itemData = GetComponentInParent<ItemDataHolder>(true);
                }
            }
        }

        private void EnsureOutletSockets()
        {
            if (PlugLocationsList == null)
            {
                PlugLocationsList = new List<Transform>();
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

                socket.Configure(this, index);
                RegisterSocket(socket);
            }
        }

        public bool TryGetNearestSocket(
            Vector3 point,
            float maxDistance,
            out PowerSocket socket)
        {
            socket = null;
            float bestDistance = Mathf.Max(0.0f, maxDistance);
            float bestSqrDistance = bestDistance * bestDistance;

            for (int index = 0; index < sockets.Count; index++)
            {
                PowerSocket candidate = sockets[index];

                if (candidate == null || !candidate.IsAvailable)
                {
                    continue;
                }

                float sqrDistance =
                    (candidate.transform.position - point).sqrMagnitude;

                if (sqrDistance > bestSqrDistance)
                {
                    continue;
                }

                bestSqrDistance = sqrDistance;
                socket = candidate;
            }

            return socket != null;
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

        private void Awake()
        {
            AutoAssign();
            PowerSystem.Register(this);
            ConfigureRuntime();
            LightingItemFactory.Ensure(gameObject);
        }

        private void OnEnable()
        {
            PowerSystem.Register(this);
            ConfigureRuntime();
            PowerSystem.NotifyChanged();
        }

        private void OnDisable()
        {
            PowerSystem.Unregister(this);
        }

        private void OnDestroy()
        {
            PowerSystem.Unregister(this);
            PowerSystem.ReleaseItemConnections(gameObject);
        }

        private void OnValidate()
        {
            if (!Application.isPlaying && IsAutoPowerDeliveringItem())
            {
                IsPowered = true;
            }
        }
    }
}
