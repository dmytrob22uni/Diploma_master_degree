using System;
using UnityEngine;
using Coursework_Master_Degree.ScriptableObjects.Items.Wear;

namespace Coursework_Master_Degree.Items.Wear
{
    /// <summary>
    /// The canonical print used as the wear baseline. Every part lifetime is
    /// authored in these reference prints, so changing the reference changes
    /// the meaning of every lifetime at once.
    ///
    /// Defaults match the accepted calibration: a scale-2 Stanford bunny on
    /// the Prusa MK4S, PLA, Fine layer, Slow speed, Gyroid infill and Auto
    /// supports.
    /// </summary>
    [Serializable]
    public sealed class WearReference
    {
        [Header("Reference job")]
        [Min(0.001f)]
        [Tooltip("Active printing time of the reference job in seconds.")]
        public float PrintSeconds = 109554.0f;

        [Min(0.0f)]
        [Tooltip(
            "Estimated heat-up plus cool-down time added to thermal wear. " +
            "Kept as a constant so the runtime job estimate does not need " +
            "the temperature model.")]
        public float HeatCoolSeconds = 470.0f;

        [Min(0.001f)]
        [Tooltip("Filament consumed by the reference job in metres.")]
        public float FilamentMeters = 155.70627f;

        [Min(0.0f)]
        [Tooltip("Axis travel speed assumed by distance wear.")]
        public float AxisTravelMetersPerSecond = 0.15f;

        [Header("Reference material and machine")]
        [Min(0.0f)]
        public float NozzleTemperature = 215.0f;

        [Min(0.0f)]
        public float BedTemperature = 60.0f;

        [Min(0.0f)]
        public float ChamberTemperature = 25.0f;

        [Range(0.0f, 1.0f)]
        public float MaterialHardness = 0.75f;

        [Range(0.0f, 1.0f)]
        public float MaterialAbrasiveness = 0.15f;

        [Min(0.0f)]
        public float FanRPM = 3000.0f;

        [Min(0.0f)]
        public float FumesDensity = 1.0f;

        [Tooltip(
            "Whether the reference job is printed with a closed enclosure. " +
            "Used by EnclosureAware temperature sources.")]
        public bool UseEnclosure = true;

        public float HotSeconds => Mathf.Max(0.0f, PrintSeconds) +
            Mathf.Max(0.0f, HeatCoolSeconds);

        public float AxisKilometers =>
            Mathf.Max(0.0f, PrintSeconds) *
            Mathf.Max(0.0f, AxisTravelMetersPerSecond) / 1000.0f;

        public float TemperatureFor(
            WearTemperatureSource source,
            bool isEnclosurePart)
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
                    return isEnclosurePart
                        ? ChamberTemperature
                        : BedTemperature;
            }
        }

        public void OnValidate()
        {
            PrintSeconds = Mathf.Max(0.001f, PrintSeconds);
            HeatCoolSeconds = Mathf.Max(0.0f, HeatCoolSeconds);
            FilamentMeters = Mathf.Max(0.001f, FilamentMeters);
            AxisTravelMetersPerSecond = Mathf.Max(
                0.0f,
                AxisTravelMetersPerSecond);
            NozzleTemperature = Mathf.Max(0.0f, NozzleTemperature);
            BedTemperature = Mathf.Max(0.0f, BedTemperature);
            ChamberTemperature = Mathf.Max(0.0f, ChamberTemperature);
            MaterialHardness = Mathf.Clamp01(MaterialHardness);
            MaterialAbrasiveness = Mathf.Clamp01(MaterialAbrasiveness);
            FanRPM = Mathf.Max(0.0f, FanRPM);
            FumesDensity = Mathf.Max(0.0f, FumesDensity);
        }
    }
}
