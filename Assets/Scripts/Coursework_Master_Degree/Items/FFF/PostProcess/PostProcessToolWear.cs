using Coursework_Master_Degree.Items.Wear;
using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.PostProcess
{
    /// <summary>
    /// Applies use-based wear to the held post-process tool from actual work.
    /// One completed use is one full cleanup of a print: every sanding point
    /// removed or every support cut. Partial work therefore consumes a
    /// proportional fraction of a use.
    /// </summary>
    internal sealed class PostProcessToolWear
    {
        private ItemWearState wear;
        private WearSample sample;

        public void Begin(
            ItemDataHolder tool,
            PrintedObjectDataHolder target)
        {
            wear = tool != null
                ? tool.GetComponentInChildren<ItemWearState>(true)
                : null;
            sample = new WearSample
            {
                MaterialHardness = target != null
                    ? target.MaterialHardness
                    : 0.75f,
                MaterialAbrasiveness = target != null
                    ? target.MaterialAbrasiveness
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
