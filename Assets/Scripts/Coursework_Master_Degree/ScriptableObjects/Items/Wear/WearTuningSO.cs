using UnityEngine;
using Coursework_Master_Degree.Items.Wear;

namespace Coursework_Master_Degree.ScriptableObjects.Items.Wear
{
    /// <summary>
    /// Single source of truth for printer/enclosure wear calibration.
    /// Part assets author <c>ExpectedLifetime</c> in reference prints; this
    /// asset defines the reference print, the global size/settings
    /// compression, and the optional category multipliers.
    /// </summary>
    [CreateAssetMenu(
        fileName = "wear_tuning_SO",
        menuName = "Game Items/Wear/Wear Tuning",
        order = 20)]
    public sealed class WearTuningSO : ScriptableObject
    {
        [Header("Reference print")]
        public WearReference Reference = new WearReference();

        [Header("Global multipliers")]
        [Min(0.0f)]
        [Tooltip(
            "One global playtest multiplier for every tuned printer part. " +
            "1 is the calibrated value. Spool filament consumption is not " +
            "scaled by this.")]
        public float MasterMultiplier = 1.0f;

        [Range(0.0f, 1.0f)]
        [Tooltip(
            "How strongly a bigger or longer job increases wear.\n" +
            "0 = every print consumes the same lifetime fraction.\n" +
            "1 = physical proportionality.\n" +
            "0.15 is the calibrated game-feel value.")]
        public float WearWorkInfluence = 0.15f;

        [Header("Category multipliers (advanced)")]
        [Tooltip("Time and time/temperature parts.")]
        [Min(0.0f)] public float ThermalMultiplier = 1.0f;

        [Tooltip("Filament/nozzle parts.")]
        [Min(0.0f)] public float AbrasionMultiplier = 1.0f;

        [Tooltip("Distance/belt/bearing parts.")]
        [Min(0.0f)] public float MotionMultiplier = 1.0f;

        [Tooltip("Fan and fume parts.")]
        [Min(0.0f)] public float AirflowMultiplier = 1.0f;

        [Tooltip("Completed-print use parts such as the bed and plate.")]
        [Min(0.0f)] public float UseMultiplier = 1.0f;

        [Header("Hard-stop condition loss")]
        [Tooltip(
            "Condition points lost by the nozzle on a hard stop when the " +
            "nozzle is cold (0 normalized temperature).")]
        [Min(0.0f)] public float HardStopNozzleBase = 3.0f;

        [Tooltip(
            "Additional nozzle condition points at full normalized " +
            "temperature.")]
        [Min(0.0f)] public float HardStopNozzleScale = 7.0f;

        [Tooltip(
            "Condition points lost by the heater on a hard stop when cold.")]
        [Min(0.0f)] public float HardStopHeaterBase = 1.5f;

        [Tooltip(
            "Additional heater condition points at full normalized " +
            "temperature.")]
        [Min(0.0f)] public float HardStopHeaterScale = 3.5f;

        [Tooltip(
            "Condition points lost by the bed/plate on a hard stop when the " +
            "bed is cold.")]
        [Min(0.0f)] public float HardStopBedBase = 0.5f;

        [Tooltip(
            "Additional bed/plate condition points at full normalized bed " +
            "temperature.")]
        [Min(0.0f)] public float HardStopBedScale = 1.5f;

        [Tooltip(
            "Separate multiplier for hard-stop damage. Kept at 1 so the " +
            "event remains conspicuous below a full print of normal wear.")]
        [Min(0.0f)] public float HardStopMultiplier = 1.0f;

        private static WearTuningSO runtimeDefault;

        /// <summary>
        /// Fallback used when a printer has no tuning asset assigned. It uses
        /// the built-in reference and neutral multipliers so the game still
        /// runs, but the calibration window warns about the missing asset.
        /// </summary>
        public static WearTuningSO Default
        {
            get
            {
                if (runtimeDefault == null)
                {
                    runtimeDefault = CreateInstance<WearTuningSO>();
                    runtimeDefault.name = "wear_tuning_runtime_default";
                    runtimeDefault.hideFlags = HideFlags.HideAndDontSave;
                }

                return runtimeDefault;
            }
        }

        public WearContext CreateContext(
            float printSeconds,
            float filamentMeters,
            float axisTravelMetersPerSecond)
        {
            float influence = Mathf.Clamp01(WearWorkInfluence);
            Reference ??= new WearReference();

            float hotSeconds = Mathf.Max(0.0f, printSeconds) +
                Mathf.Max(0.0f, Reference.HeatCoolSeconds);
            float timeRatio = hotSeconds /
                Mathf.Max(0.001f, Reference.HotSeconds);
            float filamentRatio = Mathf.Max(0.0f, filamentMeters) /
                Mathf.Max(0.001f, Reference.FilamentMeters);
            float printRatio = Mathf.Max(0.0f, printSeconds) /
                Mathf.Max(0.001f, Reference.PrintSeconds);
            float distanceRatio =
                (Mathf.Max(0.0f, printSeconds) *
                 Mathf.Max(0.0f, axisTravelMetersPerSecond)) /
                Mathf.Max(
                    0.001f,
                    Reference.PrintSeconds *
                    Reference.AxisTravelMetersPerSecond);

            return new WearContext(
                Reference,
                MasterMultiplier,
                ItemWearMathTool.WorkScale(timeRatio, influence),
                ItemWearMathTool.WorkScale(filamentRatio, influence),
                ItemWearMathTool.WorkScale(distanceRatio, influence),
                ItemWearMathTool.WorkScale(printRatio, influence),
                ItemWearMathTool.UseScale(filamentRatio, influence),
                ThermalMultiplier,
                AbrasionMultiplier,
                MotionMultiplier,
                AirflowMultiplier,
                UseMultiplier);
        }

        public WearContext CreateReferenceContext()
        {
            Reference ??= new WearReference();

            return CreateContext(
                Reference.PrintSeconds,
                Reference.FilamentMeters,
                Reference.AxisTravelMetersPerSecond);
        }

        private void OnValidate()
        {
            Reference ??= new WearReference();
            Reference.OnValidate();
            MasterMultiplier = Mathf.Max(0.0f, MasterMultiplier);
            WearWorkInfluence = Mathf.Clamp01(WearWorkInfluence);
            ThermalMultiplier = Mathf.Max(0.0f, ThermalMultiplier);
            AbrasionMultiplier = Mathf.Max(0.0f, AbrasionMultiplier);
            MotionMultiplier = Mathf.Max(0.0f, MotionMultiplier);
            AirflowMultiplier = Mathf.Max(0.0f, AirflowMultiplier);
            UseMultiplier = Mathf.Max(0.0f, UseMultiplier);
            HardStopNozzleBase = Mathf.Max(0.0f, HardStopNozzleBase);
            HardStopNozzleScale = Mathf.Max(0.0f, HardStopNozzleScale);
            HardStopHeaterBase = Mathf.Max(0.0f, HardStopHeaterBase);
            HardStopHeaterScale = Mathf.Max(0.0f, HardStopHeaterScale);
            HardStopBedBase = Mathf.Max(0.0f, HardStopBedBase);
            HardStopBedScale = Mathf.Max(0.0f, HardStopBedScale);
            HardStopMultiplier = Mathf.Max(0.0f, HardStopMultiplier);
        }
    }
}
