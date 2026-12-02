using System;
using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Contracts;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Exposes support removal on a finalized print. The option is generated
    /// only while the printed object still owns at least one support column.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PrintedSupportInteractions :
        MonoBehaviour,
        IInteractable
    {
        private PrintedObjectDataHolder printedObject;

        public void Bind(PrintedObjectDataHolder owner)
        {
            printedObject = owner;
        }

        public IReadOnlyList<InteractionOption> GetInteractions()
        {
            if (printedObject == null ||
                !printedObject.IsFinalized ||
                printedObject.RemainingSupportCount <= 0)
            {
                return Array.Empty<InteractionOption>();
            }

            return new[]
            {
                new InteractionOption
                {
                    Info = "Remove supports",
                    OnExecute = () =>
                    {
                        if (printedObject == null ||
                            printedObject.RemainingSupportCount <= 0)
                        {
                            return;
                        }

                        GameStateManager.Instance.ChangeState(
                            new GameStatePostProcess(printedObject));
                    }
                }
            };
        }
    }
}
