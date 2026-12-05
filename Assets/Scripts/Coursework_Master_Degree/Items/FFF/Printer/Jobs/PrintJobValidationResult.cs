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

        /// <summary>
        /// Whether the object profile says this print needs supports. Used by
        /// the quality model to avoid awarding support-cutting gain when the
        /// required supports were never printed.
        /// </summary>
        public bool SupportsRequired;

        public float LayerHeightMillimeters;

        /// <summary>
        /// Baked object print phase only, in simulated seconds. This is the
        /// selected Supports cell, so Auto support moves are already included.
        /// </summary>
        public float EstimatedSeconds;
        public float EstimatedFilamentMeters;

        /// <summary>
        /// Simulated preheat/cooling phases around the baked print. These are
        /// not part of the baked estimate, but they are part of the job the
        /// player actually waits for.
        /// </summary>
        public float EstimatedPreheatSeconds;
        public float EstimatedCoolingSeconds;

        /// <summary>
        /// Final real-time park move. It deliberately stays outside the
        /// SIM SPEED clock.
        /// </summary>
        public float EstimatedParkRealSeconds;

        /// <summary>
        /// Total real time from Start print to Finished, including preheat,
        /// print, cooling and the park move at the printer's current SIM SPEED.
        /// </summary>
        public float EstimatedRealSeconds;

        /// <summary>
        /// Print-phase time added by the selected Auto supports compared with
        /// the same cell using Supports.None. Already included in
        /// <see cref="EstimatedSeconds"/>; this is informational only.
        /// </summary>
        public float AdditionalSupportsPrintSeconds;

        /// <summary>
        /// Filament added by the selected Auto supports compared with the
        /// same cell using Supports.None. Already included in
        /// <see cref="EstimatedFilamentMeters"/>.
        /// </summary>
        public float AdditionalSupportsFilamentMeters;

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

        /// <summary>Raw cap (75, or 55 when required supports are missing).</summary>
        public float QualityCap = PrintQualityEstimator.MaximumRawQuality;

        public bool IsValid => Errors.Count == 0;
    }
}
