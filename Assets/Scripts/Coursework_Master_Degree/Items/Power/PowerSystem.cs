using System;
using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Items.Computing;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.Part;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Small runtime power graph shared by power items, printers and PCs.
    /// Wall sockets and switched-on battery closets are sources; consumer
    /// plugs draw from powered sockets; the battery output plug feeds its
    /// adapter socket. All state is resolved from live scene objects, so
    /// moving, installing or removing an item cannot leave stale power.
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

        public static void Initialize()
        {
            initialized = true;
            EnsureSceneRuntimeComponents();
            Recompute();
        }

        public static void NotifyChanged()
        {
            if (!initialized || isRecomputing)
            {
                return;
            }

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

        /// <summary>
        /// Ensures runtime power components exist on already loaded scene
        /// objects. Newly bought items call <see cref="PrepareItem"/>.
        /// </summary>
        public static void EnsureSceneRuntimeComponents()
        {
            ItemDataHolder[] items = UnityEngine.Object.FindObjectsByType<
                ItemDataHolder>(FindObjectsInactive.Exclude);

            for (int index = 0; index < items.Length; index++)
            {
                EnsurePowerComponents(items[index]);
            }

            ItemFreePartDataHolder[] freeParts =
                UnityEngine.Object.FindObjectsByType<ItemFreePartDataHolder>(
                    FindObjectsInactive.Exclude);

            for (int index = 0; index < freeParts.Length; index++)
            {
                EnsurePlug(freeParts[index]);
            }
        }

        /// <summary>
        /// Adds power components to an item which was just instantiated,
        /// including inactive roots used during the placement flow.
        /// </summary>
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

            ItemFreePartDataHolder[] freeParts =
                item.GetComponentsInChildren<ItemFreePartDataHolder>(true);

            for (int index = 0; index < freeParts.Length; index++)
            {
                EnsurePlug(freeParts[index]);
            }

            Recompute();
        }

        private static void EnsurePowerComponents(ItemDataHolder item)
        {
            if (item == null)
            {
                return;
            }

            ItemPowerDataHolder holder = null;
            item.TryGetComponent(out holder);

            if (holder == null && ShouldOwnPower(item))
            {
                holder = item.gameObject.AddComponent<ItemPowerDataHolder>();
            }

            if (holder != null)
            {
                holder.ConfigureRuntime();
            }

            if (IsBatteryAdapter(item))
            {
                EnsureAdapterSocket(item);
            }
        }

        private static bool ShouldOwnPower(ItemDataHolder item)
        {
            if (item == null)
            {
                return false;
            }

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
                    "battery_closet",
                    StringComparison.OrdinalIgnoreCase) >= 0 &&
                id.IndexOf(
                    "adapter",
                    StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static bool IsBatteryAdapter(ItemDataHolder item)
        {
            if (item == null || item.ItemMetaData == null)
            {
                return false;
            }

            string id = item.ItemMetaData.Id ?? string.Empty;
            return id.IndexOf(
                "battery_closet_adapter",
                StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool HasFreePart(ItemDataHolder item, string token)
        {
            ItemFreePartDataHolder[] parts =
                item.GetComponentsInChildren<ItemFreePartDataHolder>(true);

            for (int index = 0; index < parts.Length; index++)
            {
                ItemFreePartDataHolder part = parts[index];

                if (part == null || string.IsNullOrEmpty(part.Name))
                {
                    continue;
                }

                if (part.Name.IndexOf(
                        token,
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static void EnsurePlug(ItemFreePartDataHolder freePart)
        {
            if (freePart == null ||
                string.IsNullOrEmpty(freePart.Name) ||
                freePart.Name.IndexOf(
                    "plug",
                    StringComparison.OrdinalIgnoreCase) < 0)
            {
                return;
            }

            PowerPlug plug = freePart.GetComponent<PowerPlug>();

            if (plug == null)
            {
                plug = freePart.gameObject.AddComponent<PowerPlug>();
            }

            bool isBattery = freePart.Name.IndexOf(
                "battery",
                StringComparison.OrdinalIgnoreCase) >= 0;

            plug.Kind = isBattery
                ? PowerPlugKind.BatteryPlug
                : PowerPlugKind.WallPlug;
            plug.Flow = isBattery
                ? PowerPlugFlow.FeedSocket
                : PowerPlugFlow.DrawFromSocket;
            plug.DisplayName = freePart.Name;

            ItemPowerDataHolder owner = isBattery
                ? FindBatteryCloset(freePart.transform)
                : freePart.GetComponentInParent<ItemPowerDataHolder>();

            if (!isBattery && owner == null)
            {
                Printer printer = Printer.FindFor(freePart.gameObject);
                owner = printer != null
                    ? printer.GetComponent<ItemPowerDataHolder>()
                    : null;
            }

            plug.Owner = owner;
            plug.SourceAnchor = isBattery && plug.Owner != null
                ? plug.Owner.transform
                : freePart.transform.parent;
            plug.ConfigureRuntime();
        }

        private static void EnsureAdapterSocket(ItemDataHolder adapter)
        {
            if (adapter == null)
            {
                return;
            }

            PowerSocket socket = adapter.GetComponent<PowerSocket>();

            if (socket == null)
            {
                socket = adapter.gameObject.AddComponent<PowerSocket>();
            }

            socket.Configure(
                null,
                adapter.transform,
                PowerSocketKind.BatteryAdapter);
        }

        public static ItemPowerDataHolder FindBatteryCloset(Transform root)
        {
            if (root == null)
            {
                return null;
            }

            ItemPowerDataHolder[] holders =
                root.GetComponentsInChildren<ItemPowerDataHolder>(true);

            for (int index = 0; index < holders.Length; index++)
            {
                if (holders[index] != null && holders[index].IsBatteryItem())
                {
                    return holders[index];
                }
            }

            Transform parent = root.parent;

            while (parent != null)
            {
                holders = parent.GetComponentsInChildren<ItemPowerDataHolder>(true);

                for (int index = 0; index < holders.Length; index++)
                {
                    if (holders[index] != null && holders[index].IsBatteryItem())
                    {
                        return holders[index];
                    }
                }

                parent = parent.parent;
            }

            return null;
        }

        public static ItemPowerDataHolder FindBatteryCloset(Printer printer)
        {
            if (printer == null)
            {
                return null;
            }

            ItemPowerDataHolder battery =
                FindBatteryCloset(printer.transform);

            if (battery != null)
            {
                return battery;
            }

            PrinterEnclosure enclosure = printer.DockedEnclosure;

            return enclosure != null
                ? FindBatteryCloset(enclosure.transform)
                : null;
        }

        public static void Recompute()
        {
            if (isRecomputing)
            {
                return;
            }

            isRecomputing = true;

            try
            {
                PruneNulls();

                for (int index = 0; index < nodes.Count; index++)
                {
                    nodes[index].SetPowered(false);
                }

                for (int index = 0; index < nodes.Count; index++)
                {
                    ItemPowerDataHolder node = nodes[index];

                    if (node == null || !node.isActiveAndEnabled)
                    {
                        continue;
                    }

                    if (node.ItemType == ItemType.WallSocket)
                    {
                        node.SetPowered(true);
                    }
                    else if (node.IsBatteryItem() && node.IsOn)
                    {
                        node.SetPowered(true);
                    }
                }

                int passLimit = Mathf.Max(4, nodes.Count + plugs.Count + 4);

                for (int pass = 0; pass < passLimit; pass++)
                {
                    bool changed = false;

                    for (int index = 0; index < sockets.Count; index++)
                    {
                        PowerSocket socket = sockets[index];

                        if (socket == null ||
                            !socket.IsAvailable ||
                            socket.ConnectedPlug == null)
                        {
                            continue;
                        }

                        PowerPlug plug = socket.ConnectedPlug;

                        if (plug == null || !plug.isActiveAndEnabled)
                        {
                            continue;
                        }

                        ItemPowerDataHolder owner = socket.ResolveOwner();

                        if (owner == null)
                        {
                            continue;
                        }

                        if (plug.Flow == PowerPlugFlow.DrawFromSocket)
                        {
                            changed |= plug.Owner != null &&
                                plug.Owner.SetPowered(owner.HasPower);
                        }
                        else if (plug.Owner != null &&
                            plug.Owner.isActiveAndEnabled)
                        {
                            changed |= owner.SetPowered(plug.Owner.HasPower);
                        }
                    }

                    if (!changed)
                    {
                        break;
                    }
                }

                // Lamps are controlled by their wall switch instead of a plug.
                for (int index = 0; index < nodes.Count; index++)
                {
                    ItemPowerDataHolder lamp = nodes[index];

                    if (lamp == null || !lamp.IsEmittingItem())
                    {
                        continue;
                    }

                    ItemPowerDataHolder wallSwitch = lamp.ControllingSwitch;
                    bool isOn = wallSwitch != null && wallSwitch.IsOn;
                    lamp.SetPowered(isOn);
                }

                // The battery diode depends on the connection graph rather
                // than only on IsPowered, so refresh it after every rebuild.
                for (int index = 0; index < nodes.Count; index++)
                {
                    ItemPowerDataHolder node = nodes[index];

                    if (node != null && node.IsBatteryItem())
                    {
                        node.MarkVisualDirty();
                    }
                }
            }
            finally
            {
                isRecomputing = false;
            }
        }

        public static bool IsBatteryPoweringPrinter(ItemPowerDataHolder battery)
        {
            if (battery == null ||
                !battery.IsBatteryItem() ||
                !battery.IsOn ||
                !battery.isActiveAndEnabled)
            {
                return false;
            }

            for (int index = 0; index < plugs.Count; index++)
            {
                PowerPlug plug = plugs[index];

                if (plug == null || plug.Owner != battery)
                {
                    continue;
                }

                PowerSocket socket = plug.ConnectedSocket;

                if (socket == null)
                {
                    continue;
                }

                ItemPowerDataHolder owner = socket.ResolveOwner();

                if (owner != null && owner.GetComponent<Printer>() != null)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool WouldCreatePowerLoop(
            ItemPowerDataHolder source,
            ItemPowerDataHolder sink)
        {
            if (source == null || sink == null)
            {
                return false;
            }

            if (source == sink)
            {
                return true;
            }

            HashSet<ItemPowerDataHolder> visited =
                new HashSet<ItemPowerDataHolder>();
            Queue<ItemPowerDataHolder> queue =
                new Queue<ItemPowerDataHolder>();

            queue.Enqueue(sink);
            visited.Add(sink);

            while (queue.Count > 0)
            {
                ItemPowerDataHolder node = queue.Dequeue();

                if (node == source)
                {
                    return true;
                }

                foreach (ItemPowerDataHolder neighbour in GetNeighbours(node))
                {
                    if (neighbour != null && visited.Add(neighbour))
                    {
                        queue.Enqueue(neighbour);
                    }
                }
            }

            return false;
        }

        private static IEnumerable<ItemPowerDataHolder> GetNeighbours(
            ItemPowerDataHolder node)
        {
            if (node == null)
            {
                yield break;
            }

            for (int index = 0; index < sockets.Count; index++)
            {
                PowerSocket socket = sockets[index];

                if (socket == null)
                {
                    continue;
                }

                ItemPowerDataHolder owner = socket.ResolveOwner();

                if (owner == node &&
                    socket.ConnectedPlug != null &&
                    socket.ConnectedPlug.Owner != null)
                {
                    yield return socket.ConnectedPlug.Owner;
                }
            }

            for (int index = 0; index < plugs.Count; index++)
            {
                PowerPlug plug = plugs[index];

                if (plug == null ||
                    plug.Owner != node ||
                    plug.ConnectedSocket == null)
                {
                    continue;
                }

                ItemPowerDataHolder owner =
                    plug.ConnectedSocket.ResolveOwner();

                if (owner != null)
                {
                    yield return owner;
                }
            }
        }

        public static string GetDisconnectBlockReason(PowerPlug plug)
        {
            if (plug == null || !plug.IsConnected)
            {
                return null;
            }

            ItemPowerDataHolder owner = plug.Owner;

            if (owner == null)
            {
                return null;
            }

            if (plug.Kind == PowerPlugKind.BatteryPlug)
            {
                if (owner.IsOn)
                {
                    return "Turn off the battery closet before disconnecting its plug.";
                }

                return null;
            }

            Printer printer = owner.GetComponent<Printer>();

            if (printer != null)
            {
                ItemPowerDataHolder battery = FindBatteryCloset(printer);

                if (battery != null && battery.IsOn)
                {
                    return "Turn off the battery closet before unplugging the printer.";
                }

                if (printer.IsPrintActive || printer.HasPendingJob)
                {
                    return "Stop the printer before unplugging it.";
                }
            }

            Device device = owner.GetComponent<Device>();

            if (device != null)
            {
                ItemComputingDataHolder computing =
                    owner.GetComponent<ItemComputingDataHolder>();

                if (device.IsDisplayOn ||
                    (computing != null && computing.IsTurnedOn))
                {
                    return "Turn off the device before unplugging it.";
                }
            }

            if (owner.IsPowerDeliveringItem() &&
                HasActiveDownstreamDevice(owner))
            {
                return "Turn off the devices connected to this outlet before unplugging it.";
            }

            return null;
        }

        public static string GetPartRemovalBlockReason(PartLocation location)
        {
            if (location == null || !location.IsOccupied)
            {
                return null;
            }

            GameObject installedPart = location.InstalledPart;

            if (installedPart == null)
            {
                return null;
            }

            ItemPowerDataHolder holder =
                installedPart.GetComponent<ItemPowerDataHolder>();

            if (holder == null)
            {
                holder = installedPart.GetComponentInParent<ItemPowerDataHolder>();
            }

            if (holder != null && holder.IsBatteryItem() && holder.IsOn)
            {
                return "Turn off the battery closet before removing it.";
            }

            PowerSocket adapterSocket =
                installedPart.GetComponent<PowerSocket>();

            if (adapterSocket != null &&
                adapterSocket.Kind == PowerSocketKind.BatteryAdapter)
            {
                if (adapterSocket.IsConnected)
                {
                    return "Disconnect the battery closet plug before removing the adapter.";
                }

                Printer printer =
                    Printer.FindFor(installedPart);

                ItemPowerDataHolder battery = FindBatteryCloset(printer);

                if (battery != null && battery.IsOn)
                {
                    return "Turn off the battery closet before removing the adapter.";
                }
            }

            PowerPlug plug = installedPart.GetComponent<PowerPlug>();

            if (plug != null)
            {
                return GetDisconnectBlockReason(plug);
            }

            return null;
        }

        public static string GetTakeBlockReason(GameObject item)
        {
            if (item == null)
            {
                return null;
            }

            PowerPlug plug = item.GetComponent<PowerPlug>();

            if (plug != null)
            {
                return GetDisconnectBlockReason(plug);
            }

            ItemPowerDataHolder holder =
                item.GetComponent<ItemPowerDataHolder>();

            if (holder != null)
            {
                if (holder.IsPowerControllingItem() && holder.IsOn)
                {
                    return "Turn off the wall switch before moving it.";
                }

                if (holder.IsBatteryItem() && holder.IsOn)
                {
                    return "Turn off the battery closet before moving it.";
                }

                if (holder.IsPowerDeliveringItem() &&
                    HasActiveDownstreamDevice(holder))
                {
                    return "Turn off the devices connected to this outlet before moving it.";
                }
            }

            Printer printerOnItem = item.GetComponent<Printer>();

            if (printerOnItem != null)
            {
                ItemPowerDataHolder battery =
                    FindBatteryCloset(printerOnItem);

                if (battery != null && battery.IsOn)
                {
                    return "Turn off the battery closet before moving the printer.";
                }
            }

            PowerSocket socket = item.GetComponent<PowerSocket>();

            if (socket != null && socket.IsConnected)
            {
                return "Disconnect the plug before moving this outlet.";
            }

            PowerPlug[] itemPlugs = item.GetComponentsInChildren<PowerPlug>(true);

            for (int index = 0; index < itemPlugs.Length; index++)
            {
                string reason = GetDisconnectBlockReason(itemPlugs[index]);

                if (!string.IsNullOrEmpty(reason))
                {
                    return reason;
                }
            }

            Printer printer = item.GetComponent<Printer>();

            if (printer != null && printer.IsPrintActive)
            {
                return "Stop the printer before moving it.";
            }

            return null;
        }

        /// <summary>
        /// Checks whether an item may be picked up and, when safe, releases
        /// its physical connections so the carried plugs cannot stay linked to
        /// an outlet they are no longer touching.
        /// </summary>
        public static string PrepareItemForMove(GameObject item)
        {
            string reason = GetTakeBlockReason(item);

            if (!string.IsNullOrEmpty(reason))
            {
                return reason;
            }

            ReleaseItemConnections(item);
            return null;
        }

        public static void ReleaseItemConnections(GameObject item)
        {
            if (item == null)
            {
                return;
            }

            bool changed = false;

            ItemPowerDataHolder holder =
                item.GetComponent<ItemPowerDataHolder>();

            if (holder != null && holder.IsBatteryItem())
            {
                for (int index = 0; index < plugs.Count; index++)
                {
                    PowerPlug plug = plugs[index];

                    if (plug != null &&
                        plug.Owner == holder &&
                        plug.IsConnected)
                    {
                        plug.ForceDisconnect(false);
                        changed = true;
                    }
                }
            }

            PowerPlug[] itemPlugs = item.GetComponentsInChildren<PowerPlug>(true);

            for (int index = 0; index < itemPlugs.Length; index++)
            {
                PowerPlug plug = itemPlugs[index];

                if (plug != null && plug.IsConnected)
                {
                    plug.ForceDisconnect(false);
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
                    socket.ForceDisconnect(false);
                    changed = true;
                }
            }

            if (holder != null &&
                holder.IsPowerControllingItem() &&
                holder.ConnectedLamps.Count > 0)
            {
                holder.DisconnectAllLamps();
                changed = true;
            }

            if (changed)
            {
                NotifyChanged();
            }
        }

        public static void HandleNodeDisabled(ItemPowerDataHolder node)
        {
            if (node == null)
            {
                return;
            }

            ReleaseItemConnections(node.gameObject);
            NotifyChanged();
        }

        private static bool HasActiveDownstreamDevice(ItemPowerDataHolder owner)
        {
            HashSet<ItemPowerDataHolder> visited =
                new HashSet<ItemPowerDataHolder>();
            Queue<ItemPowerDataHolder> queue =
                new Queue<ItemPowerDataHolder>();

            queue.Enqueue(owner);
            visited.Add(owner);

            while (queue.Count > 0)
            {
                ItemPowerDataHolder node = queue.Dequeue();

                if (node != owner && IsNodeActive(node))
                {
                    return true;
                }

                for (int index = 0; index < sockets.Count; index++)
                {
                    PowerSocket socket = sockets[index];

                    if (socket == null ||
                        socket.ResolveOwner() != node ||
                        socket.ConnectedPlug == null ||
                        socket.ConnectedPlug.Owner == null)
                    {
                        continue;
                    }

                    ItemPowerDataHolder next = socket.ConnectedPlug.Owner;

                    if (visited.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            return false;
        }

        private static bool IsNodeActive(ItemPowerDataHolder node)
        {
            if (node == null)
            {
                return false;
            }

            if (node.IsBatteryItem() || node.IsPowerControllingItem())
            {
                return node.IsOn;
            }

            if (node.IsEmittingItem())
            {
                return node.HasPower;
            }

            Printer printer = node.GetComponent<Printer>();

            if (printer != null)
            {
                return printer.IsPrintActive || printer.HasPendingJob;
            }

            Device device = node.GetComponent<Device>();

            if (device != null)
            {
                ItemComputingDataHolder computing =
                    node.GetComponent<ItemComputingDataHolder>();

                return device.IsDisplayOn ||
                    (computing != null && computing.IsTurnedOn);
            }

            return false;
        }

        private static void PruneNulls()
        {
            nodes.RemoveAll(node => node == null);
            plugs.RemoveAll(plug => plug == null);
            sockets.RemoveAll(socket => socket == null);
        }
    }
}
