using System;
using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Items.Contracts;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// A wall-mounted switch which controls any number of connected lamps.
    /// Lamps are connected through the SwitchConnect state and can only be
    /// owned by one switch at a time.
    /// </summary>
    [DisallowMultipleComponent]
    public class WallSwitch : MonoBehaviour, IInteractable
    {
        [Header("References")]
        public ItemDataHolder ItemData;
        public ItemPowerDataHolder Power;

        [Header("Tumbler")]
        [Tooltip("Optional local rotation applied to the tumbler in the off state.")]
        public Vector3 TumblerOffEuler;

        [Tooltip("Optional local rotation applied to the tumbler in the on state.")]
        public Vector3 TumblerOnEuler = new Vector3(30.0f, 0.0f, 0.0f);

        /// <summary>Raised when the on/off state changes.</summary>
        public event Action<WallSwitch> StateChanged;

        /// <summary>Raised when a lamp is connected or disconnected.</summary>
        public event Action<WallSwitch> ConnectionsChanged;

        private readonly List<LightFixture> connectedLamps =
            new List<LightFixture>();
        private readonly List<InteractionOption> interactions =
            new List<InteractionOption>();

        private bool isOnFallback;
        private InteractionOption toggleOption;
        private InteractionOption connectOption;
        private InteractionOption disconnectOption;

        public bool IsOn => Power != null ? Power.IsOn : isOnFallback;

        public IReadOnlyList<LightFixture> ConnectedLamps
        {
            get
            {
                PruneMissingLamps();
                return connectedLamps;
            }
        }

        public bool HasConnections
        {
            get
            {
                PruneMissingLamps();
                return connectedLamps.Count > 0;
            }
        }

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

        private void Awake()
        {
            AutoAssign();
            EnsureInteractions();
            ApplyTumblerRotation();
        }

        private void OnEnable()
        {
            ApplyTumblerRotation();
            RefreshConnectedLamps();
        }

        private void OnDestroy()
        {
            DisconnectAllForRemoval();
        }

        public IReadOnlyList<InteractionOption> GetInteractions()
        {
            EnsureInteractions();
            return interactions;
        }

        public void Toggle()
        {
            if (Power != null)
            {
                Power.ToggleOnState();
            }
            else
            {
                isOnFallback = !isOnFallback;
            }

            ApplyTumblerRotation();
            RefreshConnectedLamps();
            StateChanged?.Invoke(this);
        }

        public void SetOn(bool isOn)
        {
            if (Power != null)
            {
                Power.IsOn = isOn;
            }
            else
            {
                isOnFallback = isOn;
            }

            ApplyTumblerRotation();
            RefreshConnectedLamps();
            StateChanged?.Invoke(this);
        }

        public bool TryConnectLamp(LightFixture lamp, out string error)
        {
            PruneMissingLamps();

            if (lamp == null)
            {
                error = "No lamp selected.";
                return false;
            }

            if (lamp.BoundSwitch == this)
            {
                error = "This lamp is already connected to this switch.";
                return false;
            }

            if (lamp.BoundSwitch != null)
            {
                error = "This lamp is already controlled by another switch.";
                return false;
            }

            if (!lamp.TryBindToSwitch(this))
            {
                error = "This lamp cannot be connected right now.";
                return false;
            }

            if (!connectedLamps.Contains(lamp))
            {
                connectedLamps.Add(lamp);
            }

            lamp.RefreshPowerState();
            ConnectionsChanged?.Invoke(this);
            error = null;
            return true;
        }

        public bool TryDisconnectLamp(LightFixture lamp)
        {
            if (lamp == null || !connectedLamps.Remove(lamp))
            {
                return false;
            }

            lamp.UnbindFromSwitch(this);
            ConnectionsChanged?.Invoke(this);
            return true;
        }

        /// <summary>
        /// Drops every lamp connection before the switch is destroyed or sold.
        /// Lamps become unbound and switch off.
        /// </summary>
        public void DisconnectAllForRemoval()
        {
            if (connectedLamps.Count == 0)
            {
                return;
            }

            List<LightFixture> lamps =
                new List<LightFixture>(connectedLamps);
            connectedLamps.Clear();

            foreach (LightFixture lamp in lamps)
            {
                if (lamp == null)
                {
                    continue;
                }

                lamp.UnbindFromSwitch(this);
            }

            ConnectionsChanged?.Invoke(this);
        }

        /// <summary>
        /// Removes a destroyed lamp from this switch's connection list.
        /// </summary>
        public void ForgetLamp(LightFixture lamp)
        {
            if (lamp == null || !connectedLamps.Remove(lamp))
            {
                return;
            }

            ConnectionsChanged?.Invoke(this);
        }

        private void RefreshConnectedLamps()
        {
            PruneMissingLamps();

            foreach (LightFixture lamp in connectedLamps)
            {
                lamp?.RefreshPowerState();
            }
        }

        private void PruneMissingLamps()
        {
            for (int index = connectedLamps.Count - 1;
                index >= 0;
                index--)
            {
                if (connectedLamps[index] == null)
                {
                    connectedLamps.RemoveAt(index);
                }
            }
        }

        private void ApplyTumblerRotation()
        {
            ItemPartToRotations tumbler = Power != null
                ? Power.TumblerToRotations
                : null;

            if (tumbler == null || tumbler.ItemPart == null)
            {
                return;
            }

            Vector3 euler = IsOn ? TumblerOnEuler : TumblerOffEuler;
            tumbler.ItemPart.transform.localRotation = Quaternion.Euler(euler);
        }

        private void EnsureInteractions()
        {
            if (toggleOption != null)
            {
                return;
            }

            toggleOption = new InteractionOption
            {
                Info = "Toggle",
                OnExecute = RequestToggle
            };

            connectOption = new InteractionOption
            {
                Info = "Connect",
                OnExecute = RequestConnect
            };

            disconnectOption = new InteractionOption
            {
                Info = "Disconnect",
                OnExecute = RequestDisconnect
            };

            interactions.Add(toggleOption);
            interactions.Add(connectOption);
            interactions.Add(disconnectOption);
        }

        private void RequestToggle()
        {
            Toggle();

            GameStateManager manager = GameStateManager.Instance;

            if (manager != null &&
                manager.CurrentGameState is GameStateInteractionsList)
            {
                manager.ChangeState(new GameStateFreeWalk());
            }
        }

        private void RequestConnect()
        {
            RequestSwitchConnectMode(SwitchConnectMode.Connect);
        }

        private void RequestDisconnect()
        {
            RequestSwitchConnectMode(SwitchConnectMode.Disconnect);
        }

        private void RequestSwitchConnectMode(SwitchConnectMode mode)
        {
            GameStateManager manager = GameStateManager.Instance;

            if (manager == null)
            {
                return;
            }

            manager.ChangeState(
                new GameStateSwitchConnect(
                    this,
                    mode,
                    manager.CurrentGameState));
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

            if (Power != null &&
                Power.TumblerToRotations != null &&
                Power.TumblerToRotations.ItemPart != null)
            {
                TumblerOffEuler = Power.TumblerToRotations.RotationState1;
                TumblerOnEuler = Power.TumblerToRotations.RotationState2;
            }
        }
    }
}
