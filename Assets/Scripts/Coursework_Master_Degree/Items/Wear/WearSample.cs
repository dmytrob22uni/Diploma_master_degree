using UnityEngine;
using Coursework_Master_Degree.ScriptableObjects.Items.Wear;

namespace Coursework_Master_Degree.Items.Wear
{
    /// <summary>
    /// One batch of runtime wear input. It is a struct so the printer can
    /// build it once per batch without allocating a delta object per part.
    ///
    /// Time-based classes read <see cref="DeltaTime"/>; filament, distance,
    /// fan/fumes and use-based classes read their own fields. Fields that are
    /// irrelevant to a class are simply ignored.
    /// </summary>
    public struct WearSample
    {
        /// <summary>
        /// All active job seconds since the previous batch: preheating,
        /// printing, paused-hot and cooling. Used by thermal time wear.
        /// </summary>
        public float DeltaTime;

        /// <summary>Active extrusion seconds since the previous batch.</summary>
        public float PrintingSeconds;

        /// <summary>Filament consumed since the previous batch.</summary>
        public float FilamentMeters;

        /// <summary>Axis distance travelled since the previous batch.</summary>
        public float AxisKilometers;

        public float NozzleTemperature;
        public float BedTemperature;
        public float ChamberTemperature;

        public float MaterialHardness;
        public float MaterialAbrasiveness;

        public float FanRPM;
        public float FumesDensity;

        /// <summary>
        /// One completed use. Zero while printing; one when a finished print
        /// or tool use is applied.
        /// </summary>
        public float CompletedUses;

        /// <summary>
        /// Total length of the consumable spool. Only the spool filament logic
        /// reads this.
        /// </summary>
        public float SpoolLengthMeters;

        /// <summary>
        /// True for targets found under a PrinterEnclosure. The explicit flag
        /// avoids relying on GetComponentInParent during wear.
        /// </summary>
        public bool IsEnclosurePart;

        public float TemperatureFor(WearTemperatureSource source)
        {
            switch (source)
            {
                case WearTemperatureSource.Nozzle:
                    return NozzleTemperature;
                case WearTemperatureSource.Bed:
                    return BedTemperature;
                case WearTemperatureSource.Chamber:
                    return ChamberTemperature;
                default:
                    return IsEnclosurePart
                        ? ChamberTemperature
                        : BedTemperature;
            }
        }
    }
}
