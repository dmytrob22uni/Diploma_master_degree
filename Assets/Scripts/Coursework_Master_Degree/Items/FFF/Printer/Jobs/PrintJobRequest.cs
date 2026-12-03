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
            float visualHeadSpeedMetersPerSecond,
            float qualityMin,
            float qualityMax,
            float qualityCap,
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
            VisualHeadSpeedMetersPerSecond = visualHeadSpeedMetersPerSecond;
            QualityMin = qualityMin;
            QualityMax = qualityMax;
            QualityCap = qualityCap;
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
        /// Baked average print-space head speed for the visual path.
        /// </summary>
        public float VisualHeadSpeedMetersPerSecond { get; }

        /// <summary>Base raw quality without the enclosure contribution.</summary>
        public float QualityMin { get; }

        /// <summary>Base raw quality without the enclosure contribution.</summary>
        public float QualityMax { get; }

        /// <summary>Raw cap (85, or 55 when required supports are missing).</summary>
        public float QualityCap { get; }

        public SpoolSlotId SpoolSlotId { get; }

        public PrintPlacement Placement { get; }

        public InfillPattern Infill => Settings.Infill;

        public SupportsMode Supports => Settings.Supports;

        public LayerHeightPreset LayerHeight => Settings.Layer;

        public PrintSpeedPreset Speed => Settings.Speed;
    }
}
