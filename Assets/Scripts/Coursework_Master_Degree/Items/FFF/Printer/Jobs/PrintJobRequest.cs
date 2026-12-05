using Coursework_Master_Degree.ScriptableObjects.Items.Types;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;

namespace Coursework_Master_Degree.Items.FFF.Jobs
{
    /// <summary>
    /// A validated print request. M2 stores it on the printer as a pending
    /// job; M3 consumes it when the printer FSM starts.
    /// </summary>
    public sealed class PrintJobRequest
    {
        public PrintJobRequest(
            Printer printer,
            ObjectToPrintMetaSO objectToPrint,
            PrintSettings settings,
            ItemType material,
            float layerHeightMillimeters,
            float estimatedSeconds,
            float estimatedFilamentMeters,
            float estimatedPreheatSeconds,
            float estimatedCoolingSeconds,
            float estimatedParkRealSeconds,
            float additionalSupportsPrintSeconds,
            float additionalSupportsFilamentMeters,
            float visualHeadSpeedMetersPerSecond,
            float qualityMin,
            float qualityMax,
            float qualityCap,
            bool supportsRequired,
            SpoolSlotId spoolSlotId,
            PrintPlacement placement = null)
        {
            Printer = printer;
            ObjectToPrint = objectToPrint;
            Settings = settings;
            Material = material;
            LayerHeightMillimeters = layerHeightMillimeters;
            EstimatedSeconds = estimatedSeconds;
            EstimatedFilamentMeters = estimatedFilamentMeters;
            EstimatedPreheatSeconds = estimatedPreheatSeconds;
            EstimatedCoolingSeconds = estimatedCoolingSeconds;
            EstimatedParkRealSeconds = estimatedParkRealSeconds;
            AdditionalSupportsPrintSeconds = additionalSupportsPrintSeconds;
            AdditionalSupportsFilamentMeters = additionalSupportsFilamentMeters;
            VisualHeadSpeedMetersPerSecond = visualHeadSpeedMetersPerSecond;
            QualityMin = qualityMin;
            QualityMax = qualityMax;
            QualityCap = qualityCap;
            SupportsRequired = supportsRequired;
            SpoolSlotId = spoolSlotId;
            Placement = placement;
        }

        public Printer Printer { get; }

        public ObjectToPrintMetaSO ObjectToPrint { get; }

        public PrintSettings Settings { get; }

        public ItemType Material { get; }

        public float LayerHeightMillimeters { get; }

        public float EstimatedSeconds { get; }

        public float EstimatedFilamentMeters { get; }

        /// <summary>
        /// Simulated preheat phase captured when the job was validated. Kept
        /// on the request so the console can keep showing the queued/running
        /// job breakdown after the draft placement has been consumed.
        /// </summary>
        public float EstimatedPreheatSeconds { get; }

        /// <summary>
        /// Simulated cooling phase captured when the job was validated.
        /// </summary>
        public float EstimatedCoolingSeconds { get; }

        /// <summary>
        /// Real-time park move. It deliberately stays outside the SIM SPEED
        /// clock, like <see cref="Printer.EstimateParkRealSeconds"/>.
        /// </summary>
        public float EstimatedParkRealSeconds { get; }

        /// <summary>
        /// Print-phase time added by Auto supports versus the same cell with
        /// Supports.None. Already included in <see cref="EstimatedSeconds"/>.
        /// </summary>
        public float AdditionalSupportsPrintSeconds { get; }

        /// <summary>
        /// Filament added by Auto supports versus the same cell with
        /// Supports.None. Already included in
        /// <see cref="EstimatedFilamentMeters"/>.
        /// </summary>
        public float AdditionalSupportsFilamentMeters { get; }

        /// <summary>
        /// Baked average print-space head speed for the visual path.
        /// </summary>
        public float VisualHeadSpeedMetersPerSecond { get; }

        /// <summary>Base raw quality without the enclosure contribution.</summary>
        public float QualityMin { get; }

        /// <summary>Base raw quality without the enclosure contribution.</summary>
        public float QualityMax { get; }

        /// <summary>Raw cap (75, or 55 when required supports are missing).</summary>
        public float QualityCap { get; }

        /// <summary>
        /// Whether this object needs supports. A job that skips them cannot
        /// earn the support-cutting quality contribution later.
        /// </summary>
        public bool SupportsRequired { get; }

        public SpoolSlotId SpoolSlotId { get; }

        public PrintPlacement Placement { get; }

        public InfillPattern Infill => Settings.Infill;

        public SupportsMode Supports => Settings.Supports;

        public LayerHeightPreset LayerHeight => Settings.Layer;

        public PrintSpeedPreset Speed => Settings.Speed;
    }
}
