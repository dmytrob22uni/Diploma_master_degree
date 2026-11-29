using UnityEngine;

namespace Coursework_Master_Degree.Items.Wear
{
    /// <summary>
    /// Shared evaluation thresholds and quality math. Keeping these in one
    /// place stops the job validator, hover UI and sell rules from drifting
    /// apart while the wear rates are tuned.
    /// </summary>
    public static class WearCondition
    {
        public const float WornOutPercent = 0.0f;
        public const float LowPercent = 20.0f;
        public const float CriticalPartPercent = 40.0f;
        public const float SellItemPercent = 70.0f;
        public const float SellPartPercent = 20.0f;
        public const float MaxQualityPenalty = 20.0f;

        public static float QualityPenalty(float conditionPercent)
        {
            return (1.0f - Mathf.Clamp(conditionPercent, 0.0f, 100.0f) /
                100.0f) * MaxQualityPenalty;
        }

        public static bool IsLow(float conditionPercent)
        {
            return conditionPercent <= LowPercent;
        }

        public static bool IsCriticalPart(float conditionPercent)
        {
            return conditionPercent <= CriticalPartPercent;
        }

        public static bool IsWornOut(float conditionPercent)
        {
            return conditionPercent <= WornOutPercent;
        }
    }
}
