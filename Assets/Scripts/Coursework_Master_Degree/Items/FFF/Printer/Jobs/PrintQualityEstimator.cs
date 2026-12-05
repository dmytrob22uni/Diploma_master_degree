using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.Jobs
{
    /// <summary>
    /// Raw-quality projection before post-processing. The full defect model
    /// arrives in M5; these deltas only reflect settings and hardware wear.
    ///
    /// The projection deliberately excludes the enclosure contribution. A job
    /// stores the base range and the printer applies +5 / -9 exactly once when
    /// the print finishes, using the job's one-way enclosure outcome.
    ///
    /// An ideal raw print (enclosure, calibrated, no pauses, best layer/speed
    /// permutation, supports handled correctly) tops out at 75. The combined
    /// post-processing headroom is 30 points: adhesive spray 10, support
    /// cutting 10 and sanding 10. The 5-point mistake allowance is preserved,
    /// so a raw 70 print prepared and finished perfectly still reaches 100.
    /// </summary>
    public static class PrintQualityEstimator
    {
        // Tuned so the best raw permutation + enclosure lands on 75, while
        // normal/normal starts in the high 60s before post-processing.
        private const float BaseQuality = 64.0f;
        private const float Variance = 5.0f;

        /// <summary>
        /// Raw prints cap at 75 even with an enclosure. Post-processing can
        /// improve the final object beyond this raw ceiling, up to 100.
        /// </summary>
        public const float MinimumRawQuality = 20.0f;
        public const float MaximumRawQuality = 75.0f;
        public const float EnclosureQualityBonus = 5.0f;
        public const float NoEnclosurePenalty = 9.0f;
        public const float MaximumPauseQualityPenalty = 20.0f;

        /// <summary>Final quality ceiling after post-processing.</summary>
        public const float MaximumPostProcessQuality = 100.0f;

        /// <summary>
        /// Maximum quality contribution of a completed fresh adhesive coat.
        /// The coat also makes the print require the separator blade.
        /// </summary>
        public const float MaximumAdhesiveQualityGain = 10.0f;

        /// <summary>Maximum quality recovered by full support removal.</summary>
        public const float MaximumSupportCuttingQualityGain = 10.0f;

        /// <summary>Maximum quality recovered by fully sanding the print.</summary>
        public const float MaximumSandingQualityGain = 10.0f;

        /// <summary>Total post-processing headroom kept below final 100.</summary>
        public const float MaximumPostProcessQualityGain =
            MaximumAdhesiveQualityGain +
            MaximumSupportCuttingQualityGain +
            MaximumSandingQualityGain;

        public static void Calculate(
            bool supportsRequired,
            LayerHeightPreset layerHeight,
            PrintSpeedPreset speed,
            SupportsMode supports,
            float hardwarePenalty,
            out float minimum,
            out float maximum,
            out float cap)
        {
            float score = BaseQuality +
                LayerHeightSettings.QualityDelta(layerHeight) +
                PrintSpeedSettings.QualityDelta(speed) -
                Mathf.Max(0.0f, hardwarePenalty);

            if (supports == SupportsMode.Auto)
            {
                score -= SupportsSettings.RawQualityMark;
            }

            bool missingRequiredSupports =
                supportsRequired && supports == SupportsMode.None;

            if (missingRequiredSupports)
            {
                score -= SupportsSettings.MissingRequiredPenalty;
            }

            cap = missingRequiredSupports
                ? SupportsSettings.MissingRequiredQualityCap
                : MaximumRawQuality;

            // Unclamped so the enclosure contribution can be applied once at
            // finalization before the same raw cap.
            minimum = score;
            maximum = score + Variance;
        }

        public static float ApplyEnclosure(
            float value,
            float cap,
            bool hasEnclosure)
        {
            float contribution = hasEnclosure
                ? EnclosureQualityBonus
                : -NoEnclosurePenalty;

            return Mathf.Clamp(
                value + contribution,
                MinimumRawQuality,
                cap);
        }
    }
}
