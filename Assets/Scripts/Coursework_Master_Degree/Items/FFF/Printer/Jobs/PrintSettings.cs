using System;
using UnityEngine;

namespace Coursework_Master_Degree.Items.FFF.Jobs
{
    /// <summary>
    /// Player-facing print thickness. The actual millimetres are authored per
    /// printer in the generated <c>PrinterPrintProfileSO</c> and are never
    /// shown as numbers in the console.
    /// </summary>
    public enum LayerHeightPreset
    {
        Draft = 0,
        Normal = 1,
        Fine = 2
    }

    /// <summary>
    /// Player-facing print profile speed. The three presets map to complete
    /// PrusaSlicer print profiles during the offline bake; the runtime uses
    /// their baked duration and a separate visual head speed. This is not the
    /// console SIM SPEED time multiplier.
    /// </summary>
    public enum PrintSpeedPreset
    {
        Slow = 0,
        Normal = 1,
        Fast = 2
    }

    /// <summary>
    /// One console selection. Material and scale are separate lookup inputs:
    /// material comes from the installed spool and scale from placement.
    /// </summary>
    [Serializable]
    public struct PrintSettings
    {
        public LayerHeightPreset Layer;
        public PrintSpeedPreset Speed;
        public InfillPattern Infill;
        public SupportsMode Supports;

        public static PrintSettings Default => new PrintSettings
        {
            Layer = LayerHeightPreset.Normal,
            Speed = PrintSpeedPreset.Normal,
            Infill = InfillPattern.Grid,
            Supports = SupportsMode.None
        };

        /// <summary>
        /// Canonical 0..53 index. Enum numeric values are part of the baked
        /// data contract and must not be reordered without re-baking.
        /// </summary>
        public int Index =>
            ((int)Layer * 3 + (int)Speed) * 6 +
            (int)Infill * 2 +
            (int)Supports;
    }

    public static class LayerHeightSettings
    {
        public static int QualityDelta(LayerHeightPreset preset)
        {
            switch (preset)
            {
                case LayerHeightPreset.Draft:
                    return -10;
                case LayerHeightPreset.Fine:
                    return 4;
                default:
                    return 0;
            }
        }

        public static string Label(LayerHeightPreset preset)
        {
            switch (preset)
            {
                case LayerHeightPreset.Draft:
                    return "Draft";
                case LayerHeightPreset.Fine:
                    return "Fine";
                default:
                    return "Normal";
            }
        }
    }

    public static class PrintSpeedSettings
    {
        public static int QualityDelta(PrintSpeedPreset preset)
        {
            switch (preset)
            {
                case PrintSpeedPreset.Slow:
                    return 4;
                case PrintSpeedPreset.Fast:
                    return -10;
                default:
                    return 0;
            }
        }

        public static string Label(PrintSpeedPreset preset)
        {
            switch (preset)
            {
                case PrintSpeedPreset.Slow:
                    return "Slow";
                case PrintSpeedPreset.Fast:
                    return "Fast";
                default:
                    return "Normal";
            }
        }
    }
}
