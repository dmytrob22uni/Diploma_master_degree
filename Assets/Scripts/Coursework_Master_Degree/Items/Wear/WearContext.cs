using UnityEngine;

namespace Coursework_Master_Degree.Items.Wear
{
    /// <summary>
    /// Per-job wear evaluation state. Built once when a job starts from the
    /// global <c>WearTuningSO</c> and the job's estimated seconds/filament.
    ///
    /// The driver scales compress the job against the reference print:
    /// <c>scale = (jobAmount / referenceAmount)^(influence - 1)</c>.
    /// A logic multiplies each batch by that scale and sums the batches, so
    /// the final wear is <c>(jobAmount / referenceAmount)^influence</c>.
    /// Influence 0 therefore consumes one lifetime per print, and influence 1
    /// is physical proportionality.
    /// </summary>
    public sealed class WearContext
    {
        public WearReference Reference { get; }

        public float MasterMultiplier { get; }

        public float TimeScale { get; }
        public float FilamentScale { get; }
        public float DistanceScale { get; }
        public float AirflowScale { get; }
        public float UseScale { get; }

        public float ThermalMultiplier { get; }
        public float AbrasionMultiplier { get; }
        public float MotionMultiplier { get; }
        public float AirflowMultiplier { get; }
        public float UseMultiplier { get; }

        public static WearContext Unscaled { get; } = new WearContext(
            new WearReference(),
            1.0f,
            1.0f,
            1.0f,
            1.0f,
            1.0f,
            1.0f,
            1.0f,
            1.0f,
            1.0f,
            1.0f,
            1.0f);

        public WearContext(
            WearReference reference,
            float masterMultiplier,
            float timeScale,
            float filamentScale,
            float distanceScale,
            float airflowScale,
            float useScale,
            float thermalMultiplier,
            float abrasionMultiplier,
            float motionMultiplier,
            float airflowMultiplier,
            float useMultiplier)
        {
            Reference = reference ?? new WearReference();
            MasterMultiplier = Mathf.Max(0.0f, masterMultiplier);
            TimeScale = Mathf.Max(0.0f, timeScale);
            FilamentScale = Mathf.Max(0.0f, filamentScale);
            DistanceScale = Mathf.Max(0.0f, distanceScale);
            AirflowScale = Mathf.Max(0.0f, airflowScale);
            UseScale = Mathf.Max(0.0f, useScale);
            ThermalMultiplier = Mathf.Max(0.0f, thermalMultiplier);
            AbrasionMultiplier = Mathf.Max(0.0f, abrasionMultiplier);
            MotionMultiplier = Mathf.Max(0.0f, motionMultiplier);
            AirflowMultiplier = Mathf.Max(0.0f, airflowMultiplier);
            UseMultiplier = Mathf.Max(0.0f, useMultiplier);
        }

        public float GroupMultiplier(WearGroup group)
        {
            switch (group)
            {
                case WearGroup.Thermal:
                    return ThermalMultiplier;
                case WearGroup.Abrasion:
                    return AbrasionMultiplier;
                case WearGroup.Motion:
                    return MotionMultiplier;
                case WearGroup.Airflow:
                    return AirflowMultiplier;
                case WearGroup.Use:
                    return UseMultiplier;
                default:
                    return 1.0f;
            }
        }

        public float TemperatureFor(
            ScriptableObjects.Items.Wear.WearTemperatureSource source,
            bool isEnclosurePart)
        {
            return Reference.TemperatureFor(source, isEnclosurePart);
        }
    }
}
