using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Items.Contracts;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Direct toggle interaction for the installed battery closet. The diode
    /// and tumbler are driven by <see cref="ItemPowerDataHolder"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PowerBatteryInteractions : MonoBehaviour, IInteractable,
        IRefreshableInteraction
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
            if (power == null || !power.IsBatteryItem())
            {
                return System.Array.Empty<InteractionOption>();
            }

            return new List<InteractionOption>
            {
                new InteractionOption
                {
                    Info = power.IsOn
                        ? "Turn off battery"
                        : "Turn on battery",
                    OnExecute = power.ToggleOnState
                }
            };
        }
    }
}
