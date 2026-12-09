using UnityEngine;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// A free wall plug owned by a power item. While connected it is parented
    /// to the chosen outlet and adopts that outlet's local transform, exactly
    /// like an installed printer part adopts its PartLocation.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PowerPlug : MonoBehaviour
    {
        public ItemPowerDataHolder Owner;

        private PowerSocket connectedSocket;
        private PowerSocket returnSocket;

        private Transform homeLocation;
        private Transform fallbackHomeParent;
        private Vector3 fallbackHomePosition;
        private Quaternion fallbackHomeRotation;
        private bool hasFallbackHome;

        private Quaternion moveDefaultRotation;
        private bool hasMoveDefaultRotation;

        public PowerSocket ConnectedSocket => connectedSocket;
        public bool IsConnected => connectedSocket != null;

        /// <summary>
        /// Rotation used by the carried placement ghost when it is not snapped
        /// to an outlet. Taking a plugged plug starts from its authored home
        /// rotation instead of keeping the outlet's rotation.
        /// </summary>
        public Quaternion PlacementDefaultRotation
        {
            get
            {
                if (hasMoveDefaultRotation)
                {
                    return moveDefaultRotation;
                }

                if (homeLocation != null)
                {
                    return homeLocation.rotation;
                }

                return hasFallbackHome
                    ? fallbackHomeRotation
                    : transform.rotation;
            }
        }

        public void ConfigureRuntime(ItemPowerDataHolder owner)
        {
            Owner = owner;
            CaptureFallbackHome();
            PowerSystem.Register(this);
        }

        public bool TryConnectTo(PowerSocket socket, out string reason)
        {
            if (socket == null)
            {
                reason = "No outlet selected.";
                return false;
            }

            reason = socket.CanAccept(this, out _);

            if (!string.IsNullOrEmpty(reason))
            {
                return false;
            }

            if (connectedSocket != null && connectedSocket != socket)
            {
                connectedSocket.ClearConnectedPlug(this);
                connectedSocket = null;
            }

            return socket.Connect(this);
        }

        public bool TryDisconnect(out string reason)
        {
            reason = null;

            if (connectedSocket == null)
            {
                reason = "This plug is not connected.";
                return false;
            }

            ForceDisconnect();
            return true;
        }

        public void ForceDisconnect(
            bool returnHome = true,
            bool notify = true)
        {
            returnSocket = null;

            if (connectedSocket == null)
            {
                return;
            }

            PowerSocket socket = connectedSocket;
            connectedSocket = null;

            if (socket != null)
            {
                socket.ClearConnectedPlug(this);
            }

            if (returnHome)
            {
                ReturnToHome();
            }

            if (notify)
            {
                PowerSystem.NotifyChanged();
            }
        }

        public void SetHomeLocation(Transform location)
        {
            if (location != null)
            {
                homeLocation = location;
            }
        }

        /// <summary>
        /// Remembers the outlet this plug came from while the player carries
        /// it. The physical transform is detached but kept where it was so a
        /// cancelled placement can return it to the same outlet.
        /// </summary>
        public void BeginMove()
        {
            Quaternion homeRotation = homeLocation != null
                ? homeLocation.rotation
                : hasFallbackHome
                    ? fallbackHomeRotation
                    : transform.rotation;

            moveDefaultRotation = connectedSocket != null
                ? homeRotation
                : transform.rotation;
            hasMoveDefaultRotation = true;

            returnSocket = null;

            if (connectedSocket == null)
            {
                return;
            }

            returnSocket = connectedSocket;
            PowerSocket socket = connectedSocket;
            connectedSocket = null;
            socket.ClearConnectedPlug(this);

            transform.SetParent(null, true);
            PowerSystem.NotifyChanged();
        }

        public void CancelMove()
        {
            if (returnSocket == null)
            {
                return;
            }

            PowerSocket socket = returnSocket;
            returnSocket = null;

            if (socket == null || !socket.Connect(this))
            {
                ReturnToHome();
            }
        }

        public void CompleteMove()
        {
            returnSocket = null;
        }

        public void ReturnToHome()
        {
            if (homeLocation != null)
            {
                ItemPlacementUtility.ResetFreePart(gameObject, homeLocation);
                return;
            }

            ItemDataHolder itemData = Owner != null
                ? Owner.ItemData
                : GetComponentInParent<ItemDataHolder>(true);

            if (itemData != null &&
                itemData.TryGetFreePartLocation(gameObject, out Transform location) &&
                location != null)
            {
                homeLocation = location;
                ItemPlacementUtility.ResetFreePart(gameObject, location);
                return;
            }

            if (!hasFallbackHome)
            {
                return;
            }

            transform.SetParent(fallbackHomeParent, true);
            transform.SetPositionAndRotation(
                fallbackHomePosition,
                fallbackHomeRotation);
        }

        internal void ConnectTo(PowerSocket socket)
        {
            if (socket == null)
            {
                return;
            }

            connectedSocket = socket;

            ItemPlacementUtility.RemoveFromSurface(gameObject);
            gameObject.SetActive(true);

            transform.SetParent(socket.transform, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;
        }

        internal void DisconnectFrom(
            PowerSocket socket,
            bool returnHome,
            bool notify)
        {
            if (connectedSocket != socket)
            {
                return;
            }

            connectedSocket = null;

            if (returnHome)
            {
                ReturnToHome();
            }

            if (notify)
            {
                PowerSystem.NotifyChanged();
            }
        }

        private void CaptureFallbackHome()
        {
            if (hasFallbackHome || connectedSocket != null)
            {
                return;
            }

            fallbackHomeParent = transform.parent;
            fallbackHomePosition = transform.position;
            fallbackHomeRotation = transform.rotation;
            hasFallbackHome = true;
        }

        private void OnEnable()
        {
            CaptureFallbackHome();
            PowerSystem.Register(this);
        }

        private void OnTransformParentChanged()
        {
            // Free-part resets and item docking move the plug without going
            // through the connection flow. Never leave a stale outlet link.
            if (connectedSocket != null &&
                transform.parent != connectedSocket.transform)
            {
                ForceDisconnect(true, true);
            }
        }

        private void OnDisable()
        {
            PowerSystem.Unregister(this);
        }

        private void OnDestroy()
        {
            PowerSystem.Unregister(this);

            if (connectedSocket != null)
            {
                ForceDisconnect(true, true);
            }
        }
    }
}
