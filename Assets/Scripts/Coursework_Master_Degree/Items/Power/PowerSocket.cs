using UnityEngine;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.Part;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// A physical outlet. Outlet sockets live on wall sockets and extension
    /// cords; battery adapter sockets live on the printer adapter. Owner and
    /// availability are resolved lazily because an adapter is installed and
    /// removed through the normal parts flow.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PowerSocket : MonoBehaviour
    {
        public ItemPowerDataHolder Owner;
        public Transform Anchor;
        public PowerSocketKind Kind = PowerSocketKind.Outlet;

        private PowerPlug connectedPlug;

        public PowerPlug ConnectedPlug => connectedPlug;
        public bool IsConnected => connectedPlug != null;

        public bool IsAvailable
        {
            get
            {
                if (!isActiveAndEnabled)
                {
                    return false;
                }

                ItemPowerDataHolder owner = ResolveOwner();

                if (owner == null || !owner.isActiveAndEnabled)
                {
                    return false;
                }

                if (Kind != PowerSocketKind.BatteryAdapter)
                {
                    return true;
                }

                ItemDataHolder adapterItem = GetComponent<ItemDataHolder>();

                return adapterItem != null &&
                    adapterItem.IsInstalled &&
                    Printer.FindFor(gameObject) != null;
            }
        }

        public void Configure(
            ItemPowerDataHolder owner,
            Transform anchor,
            PowerSocketKind kind)
        {
            Owner = owner;
            Anchor = anchor != null ? anchor : transform;
            Kind = kind;

            if (isActiveAndEnabled)
            {
                PowerSystem.Register(this);
            }
        }

        public ItemPowerDataHolder ResolveOwner()
        {
            if (Owner != null)
            {
                return Owner;
            }

            if (Kind == PowerSocketKind.BatteryAdapter)
            {
                Printer printer = Printer.FindFor(gameObject);
                Owner = printer != null
                    ? printer.GetComponent<ItemPowerDataHolder>()
                    : null;
            }

            return Owner;
        }

        public bool TryGetAnchor(out Transform anchor)
        {
            anchor = Anchor != null ? Anchor : transform;
            return anchor != null;
        }

        public string CanAccept(PowerPlug plug, out string reason)
        {
            reason = null;

            if (plug == null)
            {
                reason = "No plug selected.";
                return reason;
            }

            if (!IsAvailable)
            {
                reason = Kind == PowerSocketKind.BatteryAdapter
                    ? "Install the battery closet adapter in the printer first."
                    : "This outlet is not available.";
                return reason;
            }

            ItemPowerDataHolder owner = ResolveOwner();

            if (owner == null)
            {
                reason = "This outlet has no power owner.";
                return reason;
            }

            if (connectedPlug == plug)
            {
                reason = "This plug is already connected here.";
                return reason;
            }

            if (connectedPlug != null)
            {
                reason = "This outlet is already in use.";
                return reason;
            }

            if (Kind == PowerSocketKind.BatteryAdapter)
            {
                if (plug.Kind != PowerPlugKind.BatteryPlug)
                {
                    reason = "Only the battery closet plug fits this adapter.";
                    return reason;
                }

                Printer printer = Printer.FindFor(gameObject);
                Printer batteryPrinter = plug.Owner != null
                    ? Printer.FindFor(plug.Owner.gameObject)
                    : null;

                if (printer == null)
                {
                    reason = "The adapter is not installed in a printer.";
                    return reason;
                }

                if (batteryPrinter == null)
                {
                    reason = "Install the battery closet in the printer first.";
                    return reason;
                }

                if (printer != batteryPrinter)
                {
                    reason = "This battery closet belongs to another printer.";
                    return reason;
                }
            }
            else if (plug.Kind != PowerPlugKind.WallPlug)
            {
                reason = "The battery closet plug only fits the printer adapter.";
                return reason;
            }

            if (plug.Owner == owner)
            {
                reason = "A device cannot be plugged into itself.";
                return reason;
            }

            if (PowerSystem.WouldCreatePowerLoop(plug.Owner, owner))
            {
                reason = "This connection would create a power loop.";
                return reason;
            }

            return null;
        }

        public bool Connect(PowerPlug plug)
        {
            if (plug == null || CanAccept(plug, out _) != null)
            {
                return false;
            }

            connectedPlug = plug;
            plug.ConnectTo(this);
            PowerSystem.NotifyChanged();
            return true;
        }

        public bool Disconnect(bool notify = true)
        {
            if (connectedPlug == null)
            {
                return false;
            }

            PowerPlug plug = connectedPlug;
            connectedPlug = null;
            plug.DisconnectFrom(this, false);

            if (notify)
            {
                PowerSystem.NotifyChanged();
            }

            return true;
        }

        public bool ForceDisconnect(bool notify = true)
        {
            return Disconnect(notify);
        }

        internal void ClearConnectedPlug(PowerPlug plug)
        {
            if (connectedPlug == plug)
            {
                connectedPlug = null;
            }
        }

        private void OnEnable()
        {
            PowerSystem.Register(this);
        }

        private void OnDisable()
        {
            if (Owner != null)
            {
                Owner.UnregisterSocket(this);
            }

            PowerSystem.Unregister(this);

            if (connectedPlug != null)
            {
                PowerPlug plug = connectedPlug;
                connectedPlug = null;
                plug.DisconnectFrom(this, false);
                PowerSystem.NotifyChanged();
            }
        }
    }
}
