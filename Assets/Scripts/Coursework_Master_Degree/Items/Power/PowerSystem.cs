using System;
using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Items.Computing;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Small on/off power chain shared by wall sockets, extension cords, PCs
    /// and printers. Wall sockets are sources; a plug inserted into a powered
    /// outlet powers its owner, whose own outlets can then power the next
    /// plug. No voltage, current or failure states are simulated.
    /// </summary>
    public static class PowerSystem
    {
        private static readonly List<ItemPowerDataHolder> nodes =
            new List<ItemPowerDataHolder>();
        private static readonly List<PowerPlug> plugs =
            new List<PowerPlug>();
        private static readonly List<PowerSocket> sockets =
            new List<PowerSocket>();

        private static bool initialized;
        private static bool isRecomputing;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            nodes.Clear();
            plugs.Clear();
            sockets.Clear();

            initialized = true;
            EnsureSceneRuntimeComponents();
            Recompute();
        }

        public static void Register(ItemPowerDataHolder node)
        {
            PruneNulls();

            if (node != null && !nodes.Contains(node))
            {
                nodes.Add(node);
            }
        }

        public static void Unregister(ItemPowerDataHolder node)
        {
            if (node != null)
            {
                nodes.Remove(node);
            }
        }

        public static void Register(PowerPlug plug)
        {
            PruneNulls();

            if (plug != null && !plugs.Contains(plug))
            {
                plugs.Add(plug);
            }
        }

        public static void Unregister(PowerPlug plug)
        {
            if (plug != null)
            {
                plugs.Remove(plug);
            }
        }

        public static void Register(PowerSocket socket)
        {
            PruneNulls();

            if (socket != null && !sockets.Contains(socket))
            {
                sockets.Add(socket);
            }
        }

        public static void Unregister(PowerSocket socket)
        {
            if (socket != null)
            {
                sockets.Remove(socket);
            }
        }

        public static void NotifyChanged()
        {
            if (!initialized || isRecomputing)
            {
                return;
            }

            Recompute();
            CableLink.RefreshAll();
        }

        /// <summary>
        /// Adds the runtime power node/sockets/plugs to an item. Called by
        /// printer and PC roots during Awake so their power starts before the
        /// first device interaction, and by the item instancer for new items.
        /// </summary>
        public static ItemPowerDataHolder EnsurePowerForItem(
            ItemDataHolder item)
        {
            if (item == null)
            {
                return null;
            }

            ItemPowerDataHolder holder = EnsurePowerComponents(item);
            EnsurePlugs(item);
            return holder;
        }

        public static void PrepareItem(GameObject item)
        {
            if (item == null)
            {
                return;
            }

            ItemDataHolder[] items =
                item.GetComponentsInChildren<ItemDataHolder>(true);

            for (int index = 0; index < items.Length; index++)
            {
                EnsurePowerComponents(items[index]);
            }

            for (int index = 0; index < items.Length; index++)
            {
                EnsurePlugs(items[index]);
            }

            if (initialized)
            {
                Recompute();
            }
        }

        public static void EnsureSceneRuntimeComponents()
        {
            ItemDataHolder[] items = UnityEngine.Object.FindObjectsByType<
                ItemDataHolder>(FindObjectsInactive.Exclude);

            for (int index = 0; index < items.Length; index++)
            {
                EnsurePowerForItem(items[index]);
            }
        }

        /// <summary>
        /// Returns true when connecting the plug owner to the outlet owner
        /// would loop back into an already-powered downstream item.
        /// </summary>
        public static bool WouldCreatePowerLoop(
            ItemPowerDataHolder plugOwner,
            ItemPowerDataHolder socketOwner)
        {
            if (plugOwner == null || socketOwner == null)
            {
                return false;
            }

            if (plugOwner == socketOwner)
            {
                return true;
            }

            HashSet<ItemPowerDataHolder> visited =
                new HashSet<ItemPowerDataHolder>();
            Queue<ItemPowerDataHolder> queue =
                new Queue<ItemPowerDataHolder>();

            queue.Enqueue(plugOwner);
            visited.Add(plugOwner);

            while (queue.Count > 0)
            {
                ItemPowerDataHolder current = queue.Dequeue();

                for (int index = 0; index < sockets.Count; index++)
                {
                    PowerSocket socket = sockets[index];

                    if (socket == null ||
                        socket.Owner != current ||
                        socket.ConnectedPlug == null ||
                        socket.ConnectedPlug.Owner == null)
                    {
                        continue;
                    }

                    ItemPowerDataHolder next = socket.ConnectedPlug.Owner;

                    if (next == socketOwner)
                    {
                        return true;
                    }

                    if (visited.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Drops every power link owned by or connected to the item before it
        /// is carried, sold or destroyed.
        /// </summary>
        public static void ReleaseItemConnections(GameObject item)
        {
            if (item == null)
            {
                return;
            }

            bool changed = false;

            // A connected plug is parented to an outlet, not to its owner,
            // so resolve ownership through the power nodes as well.
            ItemPowerDataHolder[] owners =
                item.GetComponentsInChildren<ItemPowerDataHolder>(true);

            for (int ownerIndex = 0;
                ownerIndex < owners.Length;
                ownerIndex++)
            {
                ItemPowerDataHolder owner = owners[ownerIndex];

                if (owner == null)
                {
                    continue;
                }

                for (int plugIndex = 0;
                    plugIndex < plugs.Count;
                    plugIndex++)
                {
                    PowerPlug plug = plugs[plugIndex];

                    if (plug != null &&
                        plug.Owner == owner &&
                        plug.IsConnected)
                    {
                        plug.ForceDisconnect(true, false);
                        changed = true;
                    }
                }
            }

            PowerPlug[] itemPlugs =
                item.GetComponentsInChildren<PowerPlug>(true);

            for (int index = 0; index < itemPlugs.Length; index++)
            {
                PowerPlug plug = itemPlugs[index];

                if (plug != null && plug.IsConnected)
                {
                    plug.ForceDisconnect(true, false);
                    changed = true;
                }
            }

            PowerSocket[] itemSockets =
                item.GetComponentsInChildren<PowerSocket>(true);

            for (int index = 0; index < itemSockets.Length; index++)
            {
                PowerSocket socket = itemSockets[index];

                if (socket != null && socket.IsConnected)
                {
                    socket.Disconnect(true, false);
                    changed = true;
                }
            }

            if (changed)
            {
                NotifyChanged();
            }
        }

        public static string GetTakeBlockReason(GameObject item)
        {
            if (item == null ||
                !item.TryGetComponent(out ItemPowerDataHolder holder) ||
                holder.ItemType != ItemType.WallSocket)
            {
                return null;
            }

            PowerSocket[] itemSockets =
                item.GetComponentsInChildren<PowerSocket>(true);

            for (int index = 0; index < itemSockets.Length; index++)
            {
                PowerSocket socket = itemSockets[index];

                if (socket != null && socket.IsConnected)
                {
                    return "Disconnect the plugs from this wall socket " +
                        "before moving it.";
                }
            }

            return null;
        }

        private static ItemPowerDataHolder EnsurePowerComponents(
            ItemDataHolder item)
        {
            if (item == null)
            {
                return null;
            }

            if (!item.TryGetComponent(out ItemPowerDataHolder holder) &&
                ShouldOwnPower(item))
            {
                holder = item.gameObject.AddComponent<ItemPowerDataHolder>();
            }

            if (holder == null)
            {
                return null;
            }

            ResolveItemType(holder, item);
            holder.ConfigureRuntime();
            LightingItemFactory.Ensure(item.gameObject);
            Register(holder);
            return holder;
        }

        private static void EnsurePlugs(ItemDataHolder item)
        {
            if (item == null)
            {
                return;
            }

            ItemFreePartDataHolder[] freeParts =
                item.GetComponentsInChildren<ItemFreePartDataHolder>(true);

            for (int index = 0; index < freeParts.Length; index++)
            {
                ItemFreePartDataHolder freePart = freeParts[index];

                if (freePart == null ||
                    string.IsNullOrWhiteSpace(freePart.Name) ||
                    !IsWallPlugName(freePart.Name))
                {
                    continue;
                }

                PowerPlug plug = freePart.GetComponent<PowerPlug>();

                if (plug == null)
                {
                    plug = freePart.gameObject.AddComponent<PowerPlug>();
                }

                ItemPowerDataHolder owner =
                    freePart.GetComponentInParent<ItemPowerDataHolder>();

                plug.ConfigureRuntime(owner);
            }
        }

        private static bool ShouldOwnPower(ItemDataHolder item)
        {
            if (item.GetComponent<Printer>() != null)
            {
                return true;
            }

            if (item.GetComponent<Device>() != null &&
                HasFreePart(item, "wall socket plug"))
            {
                return true;
            }

            string id = item.ItemMetaData != null
                ? item.ItemMetaData.Id ?? string.Empty
                : string.Empty;

            return id.IndexOf(
                    "extension_cord",
                    StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf(
                    "wall_socket",
                    StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf(
                    "wall_switch",
                    StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf(
                    "fluorescent_lamp",
                    StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf(
                    "LED_lamp",
                    StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool HasFreePart(
            ItemDataHolder item,
            string token)
        {
            ItemFreePartDataHolder[] parts =
                item.GetComponentsInChildren<ItemFreePartDataHolder>(true);

            for (int index = 0; index < parts.Length; index++)
            {
                ItemFreePartDataHolder part = parts[index];

                if (part != null &&
                    !string.IsNullOrWhiteSpace(part.Name) &&
                    part.Name.IndexOf(
                        token,
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsWallPlugName(string name)
        {
            return name.IndexOf(
                    "wall socket plug",
                    StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void ResolveItemType(
            ItemPowerDataHolder holder,
            ItemDataHolder item)
        {
            if (holder == null || item == null)
            {
                return;
            }

            if (item.GetComponent<Printer>() != null)
            {
                holder.ItemType = ItemType.Printer;
                return;
            }

            if (item.TryGetComponent(out Device device))
            {
                holder.ItemType = device.Computing != null
                    ? device.Computing.ItemType
                    : ItemType.PC;
                return;
            }

            if (item.ItemMetaData == null ||
                string.IsNullOrWhiteSpace(item.ItemMetaData.Id))
            {
                return;
            }

            string id = item.ItemMetaData.Id;

            if (id.IndexOf(
                    "extension_cord",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                holder.ItemType = ItemType.ExtensionCord;
            }
            else if (id.IndexOf(
                    "wall_socket",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                holder.ItemType = ItemType.WallSocket;
            }
            else if (id.IndexOf(
                    "wall_switch",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                holder.ItemType = ItemType.WallSwitch;
            }
            else if (id.IndexOf(
                    "fluorescent_lamp",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                holder.ItemType = ItemType.FluorescentLamp;
            }
            else if (id.IndexOf(
                    "LED_lamp",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                holder.ItemType = ItemType.LEDLamp;
            }
            else if (id.IndexOf(
                    "battery_closet_adapter",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                holder.ItemType = ItemType.BatteryClosetAdapter;
            }
            else if (id.IndexOf(
                    "battery_closet",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                holder.ItemType = ItemType.BatteryCloset;
            }
        }

        private static void Recompute()
        {
            if (isRecomputing)
            {
                return;
            }

            isRecomputing = true;

            try
            {
                PruneNulls();

                HashSet<ItemPowerDataHolder> powered =
                    new HashSet<ItemPowerDataHolder>();

                for (int index = 0; index < nodes.Count; index++)
                {
                    ItemPowerDataHolder node = nodes[index];

                    if (node != null &&
                        node.isActiveAndEnabled &&
                        node.ItemType == ItemType.WallSocket)
                    {
                        powered.Add(node);
                    }
                }

                int passLimit = Mathf.Max(
                    4,
                    nodes.Count + sockets.Count + plugs.Count + 4);

                for (int pass = 0; pass < passLimit; pass++)
                {
                    bool changed = false;

                    for (int index = 0; index < sockets.Count; index++)
                    {
                        PowerSocket socket = sockets[index];

                        if (socket == null ||
                            !socket.IsAvailable ||
                            socket.ConnectedPlug == null ||
                            socket.Owner == null ||
                            !powered.Contains(socket.Owner))
                        {
                            continue;
                        }

                        PowerPlug plug = socket.ConnectedPlug;

                        if (plug == null ||
                            !plug.isActiveAndEnabled ||
                            plug.Owner == null ||
                            !CanPowerConsumer(plug.Owner))
                        {
                            continue;
                        }

                        if (powered.Add(plug.Owner))
                        {
                            changed = true;
                        }
                    }

                    if (!changed)
                    {
                        break;
                    }
                }

                // A battery closet is an installed printer part. It reports
                // receiving power while the printer it belongs to is powered,
                // so its diode follows the wall-plug state.
                for (int index = 0; index < nodes.Count; index++)
                {
                    ItemPowerDataHolder node = nodes[index];

                    if (node == null ||
                        node.ItemType != ItemType.BatteryCloset)
                    {
                        continue;
                    }

                    Printer printer = Printer.FindFor(node.gameObject);
                    ItemPowerDataHolder printerPower =
                        printer != null ? printer.Power : null;

                    if (printerPower != null &&
                        powered.Contains(printerPower))
                    {
                        powered.Add(node);
                    }
                }

                for (int index = 0; index < nodes.Count; index++)
                {
                    ItemPowerDataHolder node = nodes[index];

                    if (node != null)
                    {
                        node.SetPowered(powered.Contains(node));
                    }
                }
            }
            finally
            {
                isRecomputing = false;
            }
        }

        private static bool CanPowerConsumer(ItemPowerDataHolder consumer)
        {
            if (consumer == null ||
                consumer.ItemType != ItemType.Printer)
            {
                return true;
            }

            Printer printer = consumer.GetComponent<Printer>();

            if (printer == null)
            {
                return true;
            }

            for (int index = 0; index < nodes.Count; index++)
            {
                ItemPowerDataHolder battery = nodes[index];

                if (battery == null ||
                    !battery.isActiveAndEnabled ||
                    battery.ItemType != ItemType.BatteryCloset ||
                    Printer.FindFor(battery.gameObject) != printer)
                {
                    continue;
                }

                if (!battery.IsOn)
                {
                    return false;
                }
            }

            return true;
        }

        private static void PruneNulls()
        {
            nodes.RemoveAll(node => node == null);
            plugs.RemoveAll(plug => plug == null);
            sockets.RemoveAll(socket => socket == null);
        }
    }
}
