using UnityEngine;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// One physical outlet on a wall socket or extension cord. Power is not
    /// simulated electrically: the outlet simply reports the owning item's
    /// on/off power state and remembers which plug is inserted into it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PowerSocket : MonoBehaviour
    {
        public ItemPowerDataHolder Owner;

        [Min(0)]
        public int Index;

        [Tooltip("Name shown by plug targeting. Built from the owner when empty.")]
        public string DisplayName;

        private PowerPlug connectedPlug;

        public PowerPlug ConnectedPlug => connectedPlug;
        public bool IsConnected => connectedPlug != null;

        public bool IsAvailable =>
            isActiveAndEnabled &&
            Owner != null &&
            Owner.isActiveAndEnabled;

        /// <summary>
        /// Whether this outlet currently carries power. Wall sockets are
        /// sources; extension-cord outlets inherit the cord's state.
        /// </summary>
        public bool IsPowered =>
            IsAvailable && Owner != null && Owner.IsPowered;

        public void Configure(
            ItemPowerDataHolder owner,
            int index,
            string displayName = null)
        {
            Owner = owner;
            Index = index;
            DisplayName = !string.IsNullOrWhiteSpace(displayName)
                ? displayName
                : BuildDisplayName(owner, index);

            if (isActiveAndEnabled)
            {
                PowerSystem.Register(this);
            }
        }

        public string ResolveDisplayName()
        {
            if (!string.IsNullOrWhiteSpace(DisplayName))
            {
                return DisplayName;
            }

            return BuildDisplayName(Owner, Index);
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
                reason = "This outlet is not available.";
                return reason;
            }

            if (Owner == null)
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

            if (plug.Owner == null)
            {
                reason = "This plug does not belong to a power item.";
                return reason;
            }

            if (plug.Owner == Owner)
            {
                reason = "A device cannot be plugged into itself.";
                return reason;
            }

            if (PowerSystem.WouldCreatePowerLoop(plug.Owner, Owner))
            {
                reason = "This connection would create a power loop.";
                return reason;
            }

            return null;
        }

        public bool Connect(PowerPlug plug)
        {
            if (CanAccept(plug, out _) != null)
            {
                return false;
            }

            connectedPlug = plug;
            plug.ConnectTo(this);
            PowerSystem.NotifyChanged();
            return true;
        }

        public bool Disconnect(bool returnPlugHome = true, bool notify = true)
        {
            if (connectedPlug == null)
            {
                return false;
            }

            PowerPlug plug = connectedPlug;
            connectedPlug = null;

            if (plug != null)
            {
                plug.DisconnectFrom(this, returnPlugHome, false);
            }

            if (notify)
            {
                PowerSystem.NotifyChanged();
            }

            return true;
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
            PowerSystem.Unregister(this);
        }

        private void OnDestroy()
        {
            PowerSystem.Unregister(this);

            if (connectedPlug != null)
            {
                Disconnect(true, true);
            }
        }

        private static string BuildDisplayName(
            ItemPowerDataHolder owner,
            int index)
        {
            string ownerName = owner != null
                ? owner.DisplayName
                : "Power outlet";

            return index > 0
                ? $"{ownerName} socket {index + 1}"
                : $"{ownerName} socket";
        }
    }
}
