using UnityEngine;

namespace Coursework_Master_Degree.Items.Wear
{
    /// <summary>
    /// Shared response math. All response values are relative to the
    /// reference print: at the reference temperature/material/RPM the ratio
    /// is exactly 1.0, so a reference temperature on a logic no longer bakes
    /// an absolute multiplier into its authored rate.
    /// </summary>
    public static class ItemWearMathTool
    {
        public static float TemperatureResponse(
            float temperature,
            float referenceTemperature,
            float temperatureRange,
            float temperatureEffect)
        {
            float range = Mathf.Max(1.0f, temperatureRange);
            float normalized = Mathf.Max(
                0.0f,
                temperature - referenceTemperature) / range;

            return 1.0f + normalized * Mathf.Max(0.0f, temperatureEffect);
        }

        public static float TemperatureRatio(
            float temperature,
            float referenceTemperatureValue,
            float responseReferenceTemperature,
            float temperatureRange,
            float temperatureEffect)
        {
            float actual = TemperatureResponse(
                temperature,
                responseReferenceTemperature,
                temperatureRange,
                temperatureEffect);
            float reference = TemperatureResponse(
                referenceTemperatureValue,
                responseReferenceTemperature,
                temperatureRange,
                temperatureEffect);

            return SafeRatio(actual, reference);
        }

        public static float AbrasivenessRatio(
            float abrasiveness,
            float referenceAbrasiveness,
            float effect)
        {
            float actual = 1.0f +
                Mathf.Clamp01(abrasiveness) * Mathf.Max(0.0f, effect);
            float reference = 1.0f +
                Mathf.Clamp01(referenceAbrasiveness) * Mathf.Max(0.0f, effect);

            return SafeRatio(actual, reference);
        }

        public static float HardnessRatio(
            float hardness,
            float referenceHardness,
            float effect)
        {
            float actual = 1.0f +
                Mathf.Clamp01(hardness) * Mathf.Max(0.0f, effect);
            float reference = 1.0f +
                Mathf.Clamp01(referenceHardness) * Mathf.Max(0.0f, effect);

            return SafeRatio(actual, reference);
        }

        public static float RpmRatio(
            float rpm,
            float referenceRpmValue,
            float ratedRpm,
            float effect)
        {
            float rated = Mathf.Max(1.0f, ratedRpm);
            float actual = 1.0f +
                Mathf.Max(0.0f, rpm) / rated * Mathf.Max(0.0f, effect);
            float reference = 1.0f +
                Mathf.Max(0.0f, referenceRpmValue) / rated *
                Mathf.Max(0.0f, effect);

            return SafeRatio(actual, reference);
        }

        public static float FumesRatio(
            float fumesDensity,
            float referenceFumesDensity,
            float effect)
        {
            float actual = 1.0f +
                Mathf.Clamp01(fumesDensity) * Mathf.Max(0.0f, effect);
            float reference = 1.0f +
                Mathf.Clamp01(referenceFumesDensity) * Mathf.Max(0.0f, effect);

            return SafeRatio(actual, reference);
        }

        public static float WorkScale(float jobRatio, float influence)
        {
            float ratio = Mathf.Max(0.0001f, jobRatio);
            return Mathf.Pow(ratio, Mathf.Clamp01(influence) - 1.0f);
        }

        public static float UseScale(float jobRatio, float influence)
        {
            float ratio = Mathf.Max(0.0001f, jobRatio);
            return Mathf.Pow(ratio, Mathf.Clamp01(influence));
        }

        private static float SafeRatio(float actual, float reference)
        {
            return reference > 0.0001f
                ? actual / reference
                : 1.0f;
        }
    }
}
