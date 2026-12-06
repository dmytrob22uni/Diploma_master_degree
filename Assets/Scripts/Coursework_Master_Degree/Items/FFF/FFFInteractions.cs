using UnityEngine;
using System.Collections.Generic;
using Coursework_Master_Degree.Items.Part;
using Coursework_Master_Degree.Items.Contracts;
using Coursework_Master_Degree.Items.Power;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;

namespace Coursework_Master_Degree.Items.FFF
{
    public class FFFInteractions : MonoBehaviour, IInteractable
    {
        public IReadOnlyList<InteractionOption> GetInteractions()
        {
            PartsAssembly partsAssembly = GetComponent<PartsAssembly>();
            ItemDataHolder itemDataHolder = GetComponent<ItemDataHolder>();

            // A printer installed in an enclosure is controlled through the
            // enclosure interaction list, not its own internal assembly.
            PartsAssembly enclosure =
                PartsAssembly.FindEnclosingPrinterEnclosure(itemDataHolder);

            if (enclosure != null)
            {
                partsAssembly = enclosure;
                itemDataHolder = enclosure.GetComponent<ItemDataHolder>();
            }

            Printer printer = Printer.FindFor(partsAssembly.gameObject);

            if (printer != null && !printer.CanOpenInteractions)
            {
                return System.Array.Empty<InteractionOption>();
            }

            var options = new List<InteractionOption>
            {
                new() {
                    Info = "Parts wear",
                    OnExecute =
                    () =>
                    {
                        GameStateManager.Instance.ChangeState(
                            new GameStatePartsWear(
                                partsAssembly,
                                itemDataHolder));
                    }
                },
                new() {
                    Info = "Parts integrity",
                    OnExecute =
                        () => {
                            GameStateManager.Instance.ChangeState(
                                new GameStatePartsIntegrity(
                                    partsAssembly,
                                    itemDataHolder));
                        }
                },
                new()
                {
                    Info = "Parts remove",
                    OnExecute =
                    () =>
                    {
                        GameStateManager.Instance.ChangeState(
                            new GameStatePartsRemove(
                                partsAssembly,
                                itemDataHolder));
                    }
                }
            };

            ItemPowerDataHolder battery = FindBatteryCloset(partsAssembly);

            if (battery != null)
            {
                options.Add(new InteractionOption
                {
                    Info = battery.IsOn
                        ? "Battery power: on"
                        : "Battery power: off",
                    OnExecute = () =>
                    {
                        battery.ToggleOnState();
                        GameStateManager.Instance.ChangeState(
                            new GameStateFreeWalk());
                    }
                });
            }

            return options;
        }

        private static ItemPowerDataHolder FindBatteryCloset(
            PartsAssembly partsAssembly)
        {
            if (partsAssembly == null)
            {
                return null;
            }

            ItemPowerDataHolder[] holders =
                partsAssembly.GetComponentsInChildren<ItemPowerDataHolder>(true);

            for (int index = 0; index < holders.Length; index++)
            {
                if (holders[index] != null && holders[index].IsBatteryItem())
                {
                    return holders[index];
                }
            }

            return null;
        }
    }
}
