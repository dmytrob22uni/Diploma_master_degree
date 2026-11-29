using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.Items.FFF.Spool;
using Coursework_Master_Degree.Items.Part;
using Coursework_Master_Degree.Items.Wear;
using Coursework_Master_Degree.ScriptableObjects.Items.Wear;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Applies simulated wear to every installed printer/enclosure part.
    /// The integrator is deliberately generic: it builds one
    /// <see cref="WearSample"/> per batch and lets each part's authored wear
    /// logic decide which fields it uses. Adding a new wear mechanism no
    /// longer requires editing this class.
    /// </summary>
    public sealed class PrinterWearIntegrator
    {
        private struct Target
        {
            public ItemWearState Wear;
            public bool IsEnclosurePart;
        }

        private readonly List<Target> targets = new List<Target>();

        public void Refresh(Printer printer)
        {
            targets.Clear();

            if (printer == null)
            {
                return;
            }

            AddTargets(
                printer.Assembly != null
                    ? printer.Assembly.gameObject
                    : null,
                false);

            if (printer.Environment != null &&
                printer.Environment.Enclosure != null &&
                (printer.Assembly == null ||
                 printer.Environment.Enclosure.gameObject !=
                 printer.Assembly.gameObject))
            {
                AddTargets(
                    printer.Environment.Enclosure.gameObject,
                    true);
            }
        }

        private void AddTargets(GameObject root, bool isEnclosurePart)
        {
            if (root == null)
            {
                return;
            }

            ItemWearState[] found =
                root.GetComponentsInChildren<ItemWearState>(true);

            for (int i = 0; i < found.Length; i++)
            {
                ItemWearState wear = found[i];

                if (wear == null ||
                    wear.GetComponentInParent<ItemFFFSpoolDataHolder>(true) != null ||
                    Contains(wear))
                {
                    continue;
                }

                targets.Add(new Target
                {
                    Wear = wear,
                    IsEnclosurePart = isEnclosurePart,
                });
            }
        }

        private bool Contains(ItemWearState wear)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Wear == wear)
                {
                    return true;
                }
            }

            return false;
        }

        public void ApplyPrintWear(
            Printer printer,
            in WearSample sample,
            WearContext context)
        {
            if (printer == null)
            {
                return;
            }

            WearContext activeContext = context ?? WearContext.Unscaled;

            for (int i = 0; i < targets.Count; i++)
            {
                Target target = targets[i];

                if (target.Wear == null || target.Wear.IsWornOut)
                {
                    continue;
                }

                WearSample targetSample = sample;
                targetSample.IsEnclosurePart = target.IsEnclosurePart;
                target.Wear.ApplyWear(targetSample, activeContext);
            }
        }

        public void ApplyCompletedPrintUse(
            Printer printer,
            in WearSample sample,
            WearContext context)
        {
            ApplyPrintWear(printer, sample, context);
        }

        public void ApplyHardStopPenalty(
            Printer printer,
            WearTuningSO tuning)
        {
            if (printer == null)
            {
                return;
            }

            WearTuningSO activeTuning = tuning ?? WearTuningSO.Default;
            PrinterTemperatureState temperature = printer.Temperature;
            float multiplier = Mathf.Max(
                0.0f,
                activeTuning.MasterMultiplier) *
                Mathf.Max(0.0f, activeTuning.HardStopMultiplier);

            ApplyConditionLoss(
                printer.NozzleWearLocation,
                (activeTuning.HardStopNozzleBase +
                 activeTuning.HardStopNozzleScale *
                 temperature.NormalizedNozzleTemperature) *
                multiplier);

            ApplyConditionLoss(
                printer.HeaterWearLocation,
                (activeTuning.HardStopHeaterBase +
                 activeTuning.HardStopHeaterScale *
                 temperature.NormalizedNozzleTemperature) *
                multiplier);

            float bedLoss = (activeTuning.HardStopBedBase +
                activeTuning.HardStopBedScale *
                temperature.NormalizedBedTemperature) *
                multiplier;

            ApplyConditionLoss(printer.PrintBedWearLocation, bedLoss);
            ApplyConditionLoss(printer.PrintPlateLocation, bedLoss);
        }

        private static void ApplyConditionLoss(
            PartLocation location,
            float amount)
        {
            if (location == null ||
                location.InstalledPart == null ||
                amount <= 0.0f)
            {
                return;
            }

            ItemWearState[] states =
                location.InstalledPart.GetComponentsInChildren<ItemWearState>(
                    true);

            for (int i = 0; i < states.Length; i++)
            {
                states[i]?.ApplyConditionLoss(amount);
            }
        }
    }
}
