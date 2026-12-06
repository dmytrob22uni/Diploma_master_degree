using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Contracts;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Three-option interaction list for a wall switch. The switch itself is
    /// never toggled through the list's own state; each option either opens a
    /// targeting state or performs the toggle and returns to free walk.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PowerSwitchInteractions : MonoBehaviour, IInteractable
    {
        private ItemPowerDataHolder power;

        public void Bind(ItemPowerDataHolder powerData)
        {
            power = powerData;
        }

        private void Awake()
        {
            if (power == null)
            {
                power = GetComponent<ItemPowerDataHolder>();
            }
        }

        public IReadOnlyList<InteractionOption> GetInteractions()
        {
            if (power == null || !power.IsPowerControllingItem())
            {
                return System.Array.Empty<InteractionOption>();
            }

            return new List<InteractionOption>
            {
                new InteractionOption
                {
                    Info = "Connect",
                    OnExecute = () => OpenConnectState(PowerConnectMode.Connect)
                },
                new InteractionOption
                {
                    Info = "Disconnect",
                    OnExecute = () => OpenConnectState(PowerConnectMode.Disconnect)
                },
                new InteractionOption
                {
                    Info = "Toggle",
                    OnExecute = Toggle
                }
            };
        }

        private void OpenConnectState(PowerConnectMode mode)
        {
            if (GameStateManager.Instance == null || power == null)
            {
                return;
            }

            GameStateManager.Instance.ChangeState(
                new GameStateSwitchConnect(power, mode));
        }

        private void Toggle()
        {
            if (power == null)
            {
                return;
            }

            power.ToggleOnState();

            if (GameStateManager.Instance != null &&
                GameStateManager.Instance.CurrentGameState is
                    GameStateInteractionsList)
            {
                GameStateManager.Instance.ChangeState(
                    new GameStateFreeWalk());
            }
        }
    }
}
