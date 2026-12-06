using System;
using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Contracts;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// A free plug which can be carried and inserted into an outlet. The plug
    /// keeps its authored parent so free-part reset and cable visuals keep
    /// working; while connected it follows the socket anchor in LateUpdate.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PowerPlug : MonoBehaviour, IInteractable,
        IRefreshableInteraction
    {
        public ItemPowerDataHolder Owner;
        public PowerPlugKind Kind = PowerPlugKind.WallPlug;
        public PowerPlugFlow Flow = PowerPlugFlow.DrawFromSocket;
        public Transform SourceAnchor;
        public Transform PlugTip;

        [Tooltip("Optional override. Generated from the free-part name when empty.")]
        public string DisplayName;

        private PowerSocket connectedSocket;
        private PowerCableVisual cable;
        public PowerSocket ConnectedSocket => connectedSocket;
        public bool IsConnected => connectedSocket != null;

        public string Name
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(DisplayName))
                {
                    return DisplayName;
                }

                ItemFreePartDataHolder freePart =
                    GetComponent<ItemFreePartDataHolder>();

                if (freePart != null && !string.IsNullOrWhiteSpace(freePart.Name))
                {
                    return freePart.Name;
                }

                return Kind == PowerPlugKind.BatteryPlug
                    ? "Battery closet plug"
                    : "Power plug";
            }
        }

        public void ConfigureRuntime()
        {
            if (Owner == null)
            {
                Owner = ResolveOwner();
            }

            if (SourceAnchor == null)
            {
                SourceAnchor = ResolveSourceAnchor();
            }

            if (PlugTip == null)
            {
                PlugTip = FindPlugTip();
            }

            EnsureCable();
            PowerSystem.Register(this);
        }

        public IReadOnlyList<InteractionOption> GetInteractions()
        {
            List<InteractionOption> options = new List<InteractionOption>();

            if (IsConnected)
            {
                string blockReason = PowerSystem.GetDisconnectBlockReason(this);

                if (!string.IsNullOrEmpty(blockReason))
                {
                    options.Add(new InteractionOption
                    {
                        Info = blockReason,
                        OnExecute = null
                    });

                    return options;
                }

                options.Add(new InteractionOption
                {
                    Info = "Disconnect",
                    OnExecute = () => OpenConnectState(PowerConnectMode.Disconnect)
                });
            }
            else
            {
                options.Add(new InteractionOption
                {
                    Info = "Connect",
                    OnExecute = () => OpenConnectState(PowerConnectMode.Connect)
                });
            }

            return options;
        }

        private void OpenConnectState(PowerConnectMode mode)
        {
            if (GameStateManager.Instance == null)
            {
                return;
            }

            GameStateManager.Instance.ChangeState(
                new GameStatePlugConnect(this, mode));
        }

        public string TryConnectTo(PowerSocket socket)
        {
            if (socket == null)
            {
                return "No outlet selected.";
            }

            string reason = socket.CanAccept(this, out _);

            if (reason != null)
            {
                return reason;
            }

            if (connectedSocket != null && connectedSocket != socket)
            {
                connectedSocket.ClearConnectedPlug(this);
                connectedSocket = null;
            }

            socket.Connect(this);
            return null;
        }

        public bool TryDisconnect(out string reason)
        {
            reason = PowerSystem.GetDisconnectBlockReason(this);

            if (!string.IsNullOrEmpty(reason))
            {
                return false;
            }

            ForceDisconnect();
            return true;
        }

        public void ForceDisconnect(bool notify = true)
        {
            if (connectedSocket == null)
            {
                return;
            }

            PowerSocket socket = connectedSocket;
            connectedSocket = null;
            socket.ClearConnectedPlug(this);
            ReturnToHomeAnchor();

            if (notify)
            {
                PowerSystem.NotifyChanged();
            }
        }

        private void ReturnToHomeAnchor()
        {
            Transform home = transform.parent;

            if (home == null)
            {
                return;
            }

            transform.SetPositionAndRotation(home.position, home.rotation);
        }

        internal void ConnectTo(PowerSocket socket)
        {
            connectedSocket = socket;
            ItemPlacementUtility.RemoveFromSurface(gameObject);
            AlignTo(socket);
            EnsureCable();
        }

        internal void DisconnectFrom(PowerSocket socket, bool notify)
        {
            if (connectedSocket != socket)
            {
                return;
            }

            connectedSocket = null;

            if (notify)
            {
                PowerSystem.NotifyChanged();
            }
        }

        private void LateUpdate()
        {
            if (connectedSocket == null)
            {
                return;
            }

            if (!connectedSocket.IsAvailable)
            {
                ForceDisconnect();
                return;
            }

            AlignTo(connectedSocket);
        }

        private void AlignTo(PowerSocket socket)
        {
            if (socket == null || !socket.TryGetAnchor(out Transform anchor))
            {
                return;
            }

            Transform tip = PlugTip != null ? PlugTip : transform;
            Quaternion socketRotation = anchor.rotation *
                Quaternion.Inverse(tip.rotation) *
                transform.rotation;

            transform.rotation = socketRotation;
            transform.position += anchor.position - tip.position;
        }

        private ItemPowerDataHolder ResolveOwner()
        {
            ItemPowerDataHolder parent =
                GetComponentInParent<ItemPowerDataHolder>();

            if (Kind != PowerPlugKind.BatteryPlug)
            {
                if (parent != null)
                {
                    return parent;
                }

                Printer printer = Printer.FindFor(gameObject);
                return printer != null
                    ? printer.GetComponent<ItemPowerDataHolder>()
                    : null;
            }

            ItemDataHolder root = parent != null ? parent.ItemData : null;

            if (root == null)
            {
                root = GetComponentInParent<ItemDataHolder>();
            }

            if (root != null)
            {
                ItemPowerDataHolder[] holders =
                    root.GetComponentsInChildren<ItemPowerDataHolder>(true);

                for (int index = 0; index < holders.Length; index++)
                {
                    if (holders[index] != null && holders[index].IsBatteryItem())
                    {
                        return holders[index];
                    }
                }
            }

            return parent;
        }

        private Transform ResolveSourceAnchor()
        {
            if (Owner != null && Kind == PowerPlugKind.BatteryPlug)
            {
                return Owner.transform;
            }

            if (transform.parent != null)
            {
                return transform.parent;
            }

            return Owner != null ? Owner.transform : null;
        }

        private Transform FindPlugTip()
        {
            Transform[] children = GetComponentsInChildren<Transform>(true);

            for (int index = 0; index < children.Length; index++)
            {
                Transform child = children[index];

                if (child == transform)
                {
                    continue;
                }

                if (child.name.IndexOf(
                        "plug",
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return child;
                }
            }

            return transform;
        }

        private void EnsureCable()
        {
            if (cable == null)
            {
                cable = GetComponent<PowerCableVisual>();

                if (cable == null)
                {
                    cable = gameObject.AddComponent<PowerCableVisual>();
                }
            }

            cable.Configure(SourceAnchor, PlugTip != null ? PlugTip : transform);
        }

        private void OnEnable()
        {
            ConfigureRuntime();
            PowerSystem.Register(this);
        }

        private void OnTransformParentChanged()
        {
            if (Kind == PowerPlugKind.BatteryPlug || !isActiveAndEnabled)
            {
                return;
            }

            SourceAnchor = ResolveSourceAnchor();

            if (cable != null)
            {
                cable.Configure(
                    SourceAnchor,
                    PlugTip != null ? PlugTip : transform);
            }
        }

        private void OnDisable()
        {
            PowerSystem.Unregister(this);

            if (connectedSocket != null)
            {
                PowerSocket socket = connectedSocket;
                connectedSocket = null;
                socket.ClearConnectedPlug(this);
                PowerSystem.NotifyChanged();
            }
        }
    }
}
