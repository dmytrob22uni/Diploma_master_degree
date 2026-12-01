using System.Collections.Generic;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;

namespace Coursework_Master_Degree.Items.FFF.Jobs
{
    /// <summary>
    /// Result of validating a candidate job. Hard failures go to Errors and
    /// block Start print; Warnings are informational.
    /// </summary>
    public sealed class PrintJobValidationResult
    {
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();

        /// <summary>True when a baked estimate exists for the selected material.</summary>
        public bool HasEstimate;

        public ItemType Material;

        public float LayerHeightMillimeters;

        public float EstimatedSeconds;
        public float EstimatedFilamentMeters;

        /// <summary>
        /// Baked average print-space head speed, or the printer's nominal
        /// fallback when the profile has no toolpath data.
        /// </summary>
        public float VisualHeadSpeedMetersPerSecond;

        /// <summary>Display estimate with the printer's current enclosure state.</summary>
        public float EstimatedQualityMin;
        public float EstimatedQualityMax;

        /// <summary>Base range without the enclosure contribution.</summary>
        public float QualityMinBase;
        public float QualityMaxBase;

        /// <summary>Raw cap (90, or 55 when required supports are missing).</summary>
        public float QualityCap = PrintQualityEstimator.MaximumRawQuality;

        public bool IsValid => Errors.Count == 0;
    }
}
