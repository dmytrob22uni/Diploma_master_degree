using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.Items.FFF.Apply
{
    /// <summary>
    /// Applies use-based wear from actual plate work. One full treatment is a
    /// single use; partial coats, wipes and separator points consume the same
    /// fraction of the tool lifetime.
    /// </summary>
    internal sealed class ItemApplyToolWear
    {
        private ItemWearState wear;
        private WearSample sample;

        public bool IsWornOut => wear != null && wear.IsWornOut;

        public void Begin(
            ItemDataHolder tool,
            PrintedObjectDataHolder printedObject)
        {
            wear = tool != null
                ? tool.GetComponentInChildren<ItemWearState>(true)
                : null;
            sample = new WearSample
            {
                MaterialHardness = printedObject != null
                    ? printedObject.MaterialHardness
                    : 0.75f,
                MaterialAbrasiveness = printedObject != null
                    ? printedObject.MaterialAbrasiveness
                    : 0.15f,
            };
        }

        public void ApplyWork(float completedUseFraction)
        {
            if (wear == null ||
                wear.IsWornOut ||
                completedUseFraction <= 0.0f)
            {
                return;
            }

            sample.CompletedUses = completedUseFraction;
            wear.ApplyWear(sample, WearContext.Unscaled);
        }

        public void End()
        {
            wear = null;
            sample = default;
        }
    }
}
